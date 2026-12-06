using System.Globalization;
using Microsoft.AspNetCore.OutputCaching;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);
var node = RequireSetting("Lab:Node");
var redisConfiguration = RequireSetting("Redis:Configuration");
var database = new ProductStore(RequireSetting("Database:Server"), RequireSetting("MSSQL_SA_PASSWORD"));

builder.Services.AddSingleton(database);
builder.Services.AddSingleton(new LabDiagnostics(node));
builder.Services.AddSingleton<LabSqlGate>();
builder.Services.AddSingleton<SqlGateway>();
builder.Services.AddSingleton<IConnectionMultiplexer>(_ =>
    ConnectionMultiplexer.Connect(RedisCacheHealth.CreateOptions(redisConfiguration)));
builder.Services.AddSingleton<RedisCacheHealth>();
builder.Services.AddStackExchangeRedisOutputCache(options =>
{
    options.ConfigurationOptions = RedisCacheHealth.CreateOptions(redisConfiguration);
    options.InstanceName = RequireSetting("Redis:InstanceName");
});
builder.Services.AddOutputCache(options => options.AddPolicy("product", policy => policy
    .Expire(TimeSpan.FromMinutes(5))
    .SetVaryByQuery("view")
    .AddPolicy<ProductTagPolicy>()
    .VaryByValue(context => new("product-version",
        context.Features.Get<ProductRequest>()!.Version.ToString(CultureInfo.InvariantCulture)))));

var app = builder.Build();
var sql = app.Services.GetRequiredService<SqlGateway>();
var redis = app.Services.GetRequiredService<RedisCacheHealth>();
var diagnostics = app.Services.GetRequiredService<LabDiagnostics>();
var gate = app.Services.GetRequiredService<LabSqlGate>();

using (var startup = new CancellationTokenSource(TimeSpan.FromSeconds(90)))
{
    await database.InitializeAsync(startup.Token);
    await redis.SeedAsync(await database.ReadVersionsAsync(startup.Token), startup.Token);
}

app.UseRouting();
app.Use(async (context, next) =>
{
    context.Response.Headers.CacheControl = "no-store";
    if (context.GetEndpoint()?.Metadata.GetMetadata<ObserveProductGet>() is null ||
        !int.TryParse(context.Request.RouteValues["id"]?.ToString(), out var id))
    {
        await next(context);
        return;
    }

    var view = context.Request.Query.TryGetValue("view", out var values) ? values.ToString() : "summary";
    if (view is not ("summary" or "detail"))
    {
        await Results.BadRequest(new { error = "Use view=summary or view=detail." }).ExecuteAsync(context);
        return;
    }

    var cancellationToken = context.RequestAborted;
    VersionProbe probe;
    try
    {
        probe = await redis.CheckVersionAsync(id, cancellationToken);
    }
    catch (SqlUnavailableException)
    {
        await Reject(context).ExecuteAsync(context);
        return;
    }

    if (!probe.Available)
    {
        // Return the degraded result here so it never reaches Output Cache.
        await (await ReadDegradedAsync(context, id, view, cancellationToken)).ExecuteAsync(context);
        return;
    }

    if (probe.Version is null)
    {
        await Results.NotFound().ExecuteAsync(context);
        return;
    }

    context.Features.Set(new ProductRequest(view, probe.Version.Value));
    await next(context);
});
app.UseOutputCache();

app.MapGet("/healthz", () => Results.Ok(new { status = "ready" }));
app.MapGet("/lab/stats", () => Results.Ok(diagnostics.Read(redis.State)));
if (builder.Configuration.GetValue<bool>("Lab:EnableGates"))
{
    app.MapPost("/lab/sql-gate/arm", () => Results.Ok(gate.Arm()));
    app.MapPost("/lab/sql-gate/release", () => Results.Ok(gate.Release()));
    app.MapGet("/lab/sql-gate", () => Results.Ok(gate.Read()));
}

app.MapGet("/products/{id:int}", async (int id, HttpContext context, CancellationToken cancellationToken) =>
{
    diagnostics.RecordEndpointRun();
    var request = context.Features.Get<ProductRequest>()!;
    try
    {
        var product = sql.ReadLocal(id, request.Version) ?? await sql.ReadAsync(id, cancellationToken);
        if (product is null)
        {
            return Results.NotFound();
        }

        if (product.Version != request.Version)
        {
            // A newer SQL snapshot must not enter the previously selected response key.
            return Reject(context);
        }

        context.Response.Headers["X-Cache-Path"] = "normal";
        context.Response.Headers["X-Generation-Id"] = Guid.NewGuid().ToString("N");
        context.Response.Headers["X-Generated-By"] = node;
        return ProductResult(product, request.View);
    }
    catch (SqlUnavailableException)
    {
        return Reject(context);
    }
}).WithMetadata(new ObserveProductGet()).CacheOutput("product");

app.MapPatch("/products/{id:int}", async (int id, RenameProduct request, IOutputCacheStore outputCache,
    HttpContext context, CancellationToken cancellationToken) =>
{
    var name = request.Name?.Trim();
    if (string.IsNullOrEmpty(name) || name.Length > 80)
    {
        return Results.BadRequest(new { error = "Name must contain 1–80 characters." });
    }

    ProductSnapshot? product;
    try
    {
        product = await sql.RenameAsync(id, name, cancellationToken);
    }
    catch (SqlUnavailableException)
    {
        return Reject(context);
    }

    if (product is null)
    {
        return Results.NotFound();
    }

    sql.DiscardOlderLocal(id, product.Version);
    var synced = await redis.ApplyUpdateAsync(id, product.Version, outputCache);
    return Results.Json(new
    {
        product.Id,
        product.Name,
        product.Version,
        cacheSync = synced ? "synced" : "pending"
    }, statusCode: synced ? StatusCodes.Status200OK : StatusCodes.Status202Accepted);
});

app.Run();

string RequireSetting(string key)
    => builder.Configuration[key] is { Length: > 0 } value
        ? value
        : throw new InvalidOperationException($"The {key} setting is required.");

async Task<IResult> ReadDegradedAsync(HttpContext context, int id, string view, CancellationToken cancellationToken)
{
    var stale = sql.ReadLocal(id);
    if (stale is not null)
    {
        diagnostics.RecordStaleHit();
        context.Response.Headers["X-Cache-Path"] = "stale";
        return ProductResult(stale, view);
    }

    try
    {
        var product = await sql.ReadAsync(id, cancellationToken);
        if (product is null)
        {
            return Results.NotFound();
        }

        diagnostics.RecordFallbackRead();
        context.Response.Headers["X-Cache-Path"] = "sql-fallback";
        return ProductResult(product, view);
    }
    catch (SqlUnavailableException)
    {
        return Reject(context);
    }
}

IResult Reject(HttpContext context)
{
    diagnostics.RecordRejected();
    context.Response.Headers["X-Cache-Path"] = "rejected";
    context.Response.Headers.RetryAfter = "1";
    return Results.Json(new { error = "Temporarily unavailable. Retry the query later." },
        statusCode: StatusCodes.Status503ServiceUnavailable);
}

static IResult ProductResult(ProductSnapshot product, string view) => view == "detail"
    ? Results.Ok(product)
    : Results.Ok(new { product.Id, product.Name, product.Version });

internal sealed record ProductRequest(string View, int Version);
internal sealed record RenameProduct(string? Name);
internal sealed class ObserveProductGet;
