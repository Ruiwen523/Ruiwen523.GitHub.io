using System.Globalization;
using Microsoft.AspNetCore.OutputCaching;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);
var node = RequireSetting("Lab:Node");
var mode = builder.Configuration["Lab:Mode"] ?? "protected";
if (mode is not ("baseline" or "protected"))
{
    throw new InvalidOperationException("Lab:Mode must be baseline or protected.");
}

var useProtection = mode == "protected";
var database = new ProductStore(RequireSetting("Database:Server"), RequireSetting("MSSQL_SA_PASSWORD"));
var redisConfiguration = RequireSetting("Redis:Configuration");
var stats = new LabStats(node, mode);
var gates = new LabGates();

if (useProtection)
{
    builder.Services.AddSingleton<IConnectionMultiplexer>(_ =>
    {
        var options = ConfigurationOptions.Parse(redisConfiguration);
        options.AbortOnConnectFail = false;
        options.AsyncTimeout = 2500;
        return ConnectionMultiplexer.Connect(options);
    });
    builder.Services.AddSingleton<SharedProductCache>();
}

builder.Services.AddStackExchangeRedisOutputCache(options =>
{
    options.Configuration = redisConfiguration;
    options.InstanceName = RequireSetting("Redis:InstanceName");
});
builder.Services.AddOutputCache(options => options.AddPolicy("product", policy =>
{
    policy.Expire(TimeSpan.FromMinutes(5))
        .SetVaryByQuery("view")
        .AddPolicy<ProductTagPolicy>();

    if (useProtection)
    {
        // The outer middleware pins this version before Output Cache attempts lookup.
        policy.VaryByValue(context => new("product-version",
            context.Features.Get<ProductRequestVersion>()!.Version.ToString(CultureInfo.InvariantCulture)));
    }
}));

var app = builder.Build();
var snapshots = useProtection ? app.Services.GetRequiredService<SharedProductCache>() : null;
using (var startup = new CancellationTokenSource(TimeSpan.FromSeconds(90)))
{
    await database.InitializeAsync(startup.Token);
    if (snapshots is not null)
    {
        foreach (var (id, version) in await database.ReadVersionsAsync(startup.Token))
        {
            await snapshots.PublishVersionAsync(id, version, startup.Token);
        }
    }
}

app.UseRouting();
app.Use(async (context, next) =>
{
    if (context.GetEndpoint()?.Metadata.GetMetadata<ObserveProductGet>() is null)
    {
        await next(context);
        return;
    }

    stats.RecordReceived();
    if (snapshots is not null && int.TryParse(context.Request.RouteValues["id"]?.ToString(), out var id))
    {
        context.Response.Headers.CacheControl = "no-store";
        var cancellationToken = context.RequestAborted;
        try
        {
            var version = await snapshots.ReadVersionAsync(id, cancellationToken);
            if (version is null)
            {
                stats.RecordVersionRead();
                var authoritative = await database.ReadVersionAsync(id, cancellationToken);
                if (authoritative is null)
                {
                    context.Response.StatusCode = StatusCodes.Status404NotFound;
                    return;
                }

                version = await snapshots.PublishVersionAsync(id, authoritative.Value, cancellationToken);
            }

            context.Features.Set(new ProductRequestVersion(version.Value));
        }
        catch (Exception error) when (IsCacheFailure(error))
        {
            await CacheUnavailable().ExecuteAsync(context);
            return;
        }
    }

    await next(context);
    // Output Cache has finished response publication when its middleware returns.
    LabGates.MarkResponseCompleted(context);
});
app.UseOutputCache();

app.MapGet("/healthz", () => Results.Ok(new { status = "ready" }));
app.MapGet("/lab/stats", (HttpContext context) =>
{
    context.Response.Headers.CacheControl = "no-store";
    return Results.Ok(stats.Read());
});

if (builder.Configuration.GetValue<bool>("Lab:EnableGates"))
{
    var gateRoutes = app.MapGroup("/lab/gate");
    gateRoutes.MapPost("/{point}/{id:int}/arm", (string point, int id) => LabGates.IsKnown(point)
        ? Results.Ok(gates.Arm(point, id))
        : Results.BadRequest());
    gateRoutes.MapPost("/{point}/{id:int}/release", (string point, int id) =>
    {
        if (!LabGates.IsKnown(point))
        {
            return Results.BadRequest();
        }

        var released = gates.Release(point, id);
        return released is null ? Results.NotFound() : Results.Ok(released);
    });
    gateRoutes.MapGet("/{point}/{id:int}", (string point, int id, HttpContext context) =>
    {
        context.Response.Headers.CacheControl = "no-store";
        return LabGates.IsKnown(point) ? Results.Ok(gates.Read(point, id)) : Results.BadRequest();
    });
}

app.MapGet("/products/{id:int}", async (int id, string? view, HttpContext context, CancellationToken cancellationToken) =>
{
    stats.RecordEndpointRun();
    context.Response.Headers.CacheControl = "no-store";
    view ??= "summary";
    if (view is not ("summary" or "detail"))
    {
        return Results.BadRequest(new { error = "Use view=summary or view=detail." });
    }

    try
    {
        ProductSnapshot? product;
        if (snapshots is null)
        {
            product = await ReadSource(cancellationToken);
        }
        else
        {
            var version = context.Features.Get<ProductRequestVersion>()!.Version;
            product = await snapshots.ReadOrLoadAsync(id, version, ReadSource, stats.RecordLeaseWait, cancellationToken);
        }

        if (product is null)
        {
            return Results.NotFound();
        }

        await gates.PauseAsync(LabGates.AfterSnapshot, id, context, cancellationToken);
        context.Response.Headers["X-Generated-By"] = node;
        context.Response.Headers["X-Generation-Id"] = Guid.NewGuid().ToString("N");
        return view == "summary"
            ? Results.Ok(new { product.Id, product.Name, product.Version })
            : Results.Ok(product);
    }
    catch (Exception error) when (IsCacheFailure(error) || error is CacheGenerationChangedException)
    {
        return CacheUnavailable();
    }

    async Task<ProductSnapshot?> ReadSource(CancellationToken token)
    {
        await gates.PauseAsync(LabGates.BeforeSource, id, context, token);
        stats.RecordSourceRead();
        return await database.ReadAsync(id, token);
    }
})
    .WithMetadata(new ObserveProductGet())
    .CacheOutput("product");

app.MapPatch("/products/{id:int}", async (int id, RenameProduct request, IOutputCacheStore outputCacheStore,
    HttpContext context, CancellationToken cancellationToken) =>
{
    context.Response.Headers.CacheControl = "no-store";
    var name = request.Name?.Trim();
    if (string.IsNullOrEmpty(name) || name.Length > 80)
    {
        return Results.BadRequest(new { error = "Name must contain 1–80 characters." });
    }

    var product = await database.RenameAsync(id, name, cancellationToken);
    if (product is null)
    {
        return Results.NotFound();
    }

    // Retry only post-commit cache operations. The SQL version increment has already committed.
    if (!await UpdateCachesAsync(snapshots, outputCacheStore, product, app.Logger))
    {
        return Results.Json(new { error = "Product committed; cache invalidation incomplete.", product.Id, product.Version },
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    return Results.Ok(product);
});

app.Run();

string RequireSetting(string key)
    => builder.Configuration[key] is { Length: > 0 } value
        ? value
        : throw new InvalidOperationException($"The {key} setting is required.");

static bool IsCacheFailure(Exception error) => error is RedisException or TimeoutException;

static IResult CacheUnavailable() => Results.Json(new { error = "Cache coordination unavailable. Retry the query." },
    statusCode: StatusCodes.Status503ServiceUnavailable);

static async Task<bool> UpdateCachesAsync(
    SharedProductCache? snapshots, IOutputCacheStore outputStore, ProductSnapshot product, ILogger logger)
{
    var tag = ProductTagPolicy.Tag(product.Id);
    for (var attempt = 1; attempt <= 3; attempt++)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try
        {
            if (snapshots is not null)
            {
                await snapshots.PublishVersionAsync(product.Id, product.Version, deadline.Token);
            }

            await outputStore.EvictByTagAsync(tag, deadline.Token);
            return true;
        }
        catch (Exception error) when (IsCacheFailure(error) || error is OperationCanceledException)
        {
            logger.LogWarning("Post-commit cache update attempt {Attempt} failed for {Tag}.", attempt, tag);
            if (attempt < 3)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(150 * attempt));
            }
        }
    }

    return false;
}

internal sealed record ProductRequestVersion(int Version);
internal sealed record RenameProduct(string? Name);
internal sealed class ObserveProductGet;
