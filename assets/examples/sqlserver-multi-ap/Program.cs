using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using SqlServerMultiAp;

if (args is ["--healthcheck"])
{
    using var probe = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
    try
    {
        using var response = await probe.GetAsync("http://127.0.0.1:8080/readyz");
        return response.IsSuccessStatusCode ? 0 : 1;
    }
    catch (Exception error) when (error is HttpRequestException or TaskCanceledException)
    {
        return 1;
    }
}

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

string connectionString = LoginDatabase.CreateConnectionString(
    builder.Configuration["Database:Server"] ?? "sqlserver,1433",
    builder.Configuration["MSSQL_SA_PASSWORD"]
        ?? throw new InvalidOperationException("Set MSSQL_SA_PASSWORD before starting the demo."));
var database = new LoginDatabase(connectionString);
builder.Services.AddDbContext<LoginKeyContext>(options =>
    options.UseSqlServer(connectionString, sql => sql.CommandTimeout(5)));
string applicationName = $"sqlserver-multi-ap:{builder.Environment.EnvironmentName.ToLowerInvariant()}";
builder.Services.AddDataProtection()
    .SetApplicationName(applicationName)
    .PersistKeysToDbContext<LoginKeyContext>();
builder.Services.AddSingleton<ITicketStore>(services => new SqlServerTicketStore(
    database, services.GetRequiredService<IDataProtectionProvider>(), TimeProvider.System));

const string scheme = CookieAuthenticationDefaults.AuthenticationScheme;
builder.Services.AddAuthentication(scheme).AddCookie(scheme, options =>
{
    options.Cookie.Name = "SqlServerMultiAp.Auth";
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
if (instance == "A")
{
    using var startup = new CancellationTokenSource(TimeSpan.FromSeconds(45));
    await database.InitializeAsync(startup.Token);
}

byte[] expectedPasswordHash = SHA256.HashData(Encoding.UTF8.GetBytes(password));

app.Use(async (context, next) =>
{
    context.Response.Headers["X-Demo-Instance"] = instance;
    context.Response.Headers.CacheControl = "no-store";
    try
    {
        await next(context);
    }
    catch (Exception error) when (!context.Response.HasStarted && LoginDatabase.IsSqlFailure(error))
    {
        app.Logger.LogWarning("SQL Server is unavailable for the requested operation.");
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
    }
});

app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/healthz", () => TypedResults.Ok(new { status = "healthy", instance }));
app.MapGet("/readyz", async (CancellationToken token) =>
    await database.IsReadyAsync(token)
        ? Results.Ok(new { status = "ready", instance })
        : Results.StatusCode(StatusCodes.Status503ServiceUnavailable));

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
return 0;

// A browser must preflight a cross-origin request that adds this header; no CORS is enabled.
static bool HasMutationHeader(HttpRequest request) => request.Headers["X-Demo-Request"] == "1";

internal sealed record LoginInput(string? Username, string? Password);
