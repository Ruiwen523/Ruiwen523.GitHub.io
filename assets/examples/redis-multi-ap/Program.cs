using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using RedisMultiAp;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

string instance = builder.Configuration["INSTANCE_ID"] switch
{
    "A" => "A",
    "B" => "B",
    _ => throw new InvalidOperationException("Set INSTANCE_ID to A or B.")
};
string password = builder.Configuration["DEMO_PASSWORD"]
    ?? throw new InvalidOperationException("Set DEMO_PASSWORD for the local demonstration.");
if (string.IsNullOrWhiteSpace(password))
{
    throw new InvalidOperationException("DEMO_PASSWORD must not be blank.");
}

int ttlSeconds = builder.Configuration.GetValue("SESSION_TTL_SECONDS", 300);
if (ttlSeconds is < 1 or > 3600)
{
    throw new InvalidOperationException("SESSION_TTL_SECONDS must be between 1 and 3600.");
}

var redisOptions = ConfigurationOptions.Parse(builder.Configuration.GetConnectionString("Redis")
    ?? throw new InvalidOperationException("Set ConnectionStrings__Redis."));
redisOptions.AbortOnConnectFail = false;
redisOptions.BacklogPolicy = BacklogPolicy.FailFast;
redisOptions.ConnectTimeout = 1500;
redisOptions.ConnectRetry = 1;
redisOptions.AsyncTimeout = 1500;
redisOptions.SyncTimeout = 1500;

using var redis = await ConnectionMultiplexer.ConnectAsync(redisOptions);
string keyNamespace = $"redis-multi-ap:{builder.Environment.EnvironmentName.ToLowerInvariant()}";
builder.Services.AddDataProtection()
    .SetApplicationName(keyNamespace)
    .PersistKeysToStackExchangeRedis(redis, $"{keyNamespace}:dp-keys");
builder.Services.AddSingleton<ITicketStore>(services => new RedisTicketStore(
    redis.GetDatabase(), services.GetRequiredService<IDataProtectionProvider>(),
    TimeProvider.System, $"{keyNamespace}:account-ticket:"));

const string scheme = CookieAuthenticationDefaults.AuthenticationScheme;
builder.Services.AddAuthentication(scheme).AddCookie(scheme, options =>
{
    options.Cookie.Name = "RedisMultiAp.Auth";
    options.Cookie.Path = "/";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
    options.ExpireTimeSpan = TimeSpan.FromSeconds(ttlSeconds);
    options.SlidingExpiration = false;
    options.LoginPath = PathString.Empty;
    options.LogoutPath = PathString.Empty;
    options.Events.OnRedirectToLogin = context =>
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = context =>
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    };
});
builder.Services.AddOptions<CookieAuthenticationOptions>(scheme)
    .Configure<ITicketStore>((options, store) => options.SessionStore = store);
builder.Services.AddAuthorization();

var app = builder.Build();
byte[] expectedPasswordHash = SHA256.HashData(Encoding.UTF8.GetBytes(password));

app.Use(async (context, next) =>
{
    context.Response.Headers["X-Demo-Instance"] = instance;
    context.Response.Headers.CacheControl = "no-store";
    try
    {
        await next(context);
    }
    catch (Exception error) when (!context.Response.HasStarted && IsRedisFailure(error))
    {
        app.Logger.LogWarning("Redis is unavailable for the requested operation.");
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
    }
});

app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/healthz", () => TypedResults.Ok(new { status = "healthy", instance }));
app.MapGet("/readyz", async () =>
{
    await redis.GetDatabase().PingAsync();
    return TypedResults.Ok(new { status = "ready", instance });
});

app.MapPost("/login", async (LoginInput input, HttpContext context) =>
{
    if (!HasMutationHeader(context.Request))
    {
        return Results.BadRequest(new { error = "X-Demo-Request: 1 is required." });
    }

    byte[] submittedHash = SHA256.HashData(Encoding.UTF8.GetBytes(input.Password ?? string.Empty));
    bool passwordMatches = CryptographicOperations.FixedTimeEquals(expectedPasswordHash, submittedHash);
    if (!passwordMatches || !string.Equals(input.Username, "demo", StringComparison.Ordinal))
    {
        return Results.Unauthorized();
    }

    if (context.User.Identity?.IsAuthenticated == true)
    {
        return Results.Conflict(new { error = "Log out before creating another login." });
    }

    var identity = new ClaimsIdentity(
        [new Claim(ClaimTypes.NameIdentifier, "demo-account"), new Claim(ClaimTypes.Name, "demo")], scheme);
    await context.SignInAsync(scheme, new ClaimsPrincipal(identity), new AuthenticationProperties
    {
        AllowRefresh = false
    });
    return Results.NoContent();
});

app.MapGet("/me", (ClaimsPrincipal user) => TypedResults.Ok(new { username = user.Identity!.Name, instance }))
    .RequireAuthorization();

app.MapPost("/logout", async (HttpContext context) =>
{
    if (!HasMutationHeader(context.Request))
    {
        return Results.BadRequest(new { error = "X-Demo-Request: 1 is required." });
    }

    await context.SignOutAsync(scheme);
    return Results.NoContent();
}).RequireAuthorization();

await app.RunAsync();

// A browser must preflight a cross-origin request that adds this header; no CORS is enabled.
static bool HasMutationHeader(HttpRequest request) => request.Headers["X-Demo-Request"] == "1";

static bool IsRedisFailure(Exception error) => error is RedisException
    or CryptographicException { InnerException: RedisException };

internal sealed record LoginInput(string? Username, string? Password);
