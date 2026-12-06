using Microsoft.AspNetCore.OutputCaching;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);
var node = RequireSetting("Lab:Node");
var database = new ProductStore(RequireSetting("Database:Server"), RequireSetting("MSSQL_SA_PASSWORD"));
builder.Services.AddSingleton(database);
builder.Services.AddSingleton(new ProductStats(node));

builder.Services.AddStackExchangeRedisOutputCache(options =>
{
    options.Configuration = RequireSetting("Redis:Configuration");
    options.InstanceName = RequireSetting("Redis:InstanceName");
});
builder.Services.AddOutputCache(options => options.AddPolicy("product", policy => policy
    .Expire(TimeSpan.FromMinutes(5))
    .SetVaryByQuery("view")
    .AddPolicy<ProductTagPolicy>()));

var app = builder.Build();
using (var startup = new CancellationTokenSource(TimeSpan.FromSeconds(90)))
{
    await database.InitializeAsync(startup.Token);
}

app.UseRouting();
app.Use(async (context, next) =>
{
    if (context.GetEndpoint()?.Metadata.GetMetadata<ObserveProductGet>() is not null)
    {
        context.RequestServices.GetRequiredService<ProductStats>().RecordReceived();
    }

    await next(context);
});
app.UseOutputCache();

app.MapGet("/healthz", () => Results.Ok(new { status = "ready" }));
app.MapGet("/lab/stats", (HttpContext context, ProductStats stats) =>
{
    context.Response.Headers.CacheControl = "no-store";
    return Results.Ok(stats.Read());
});

app.MapGet("/products/{id:int}", async (int id, string? view, HttpContext context, ProductStore store,
    ProductStats stats, CancellationToken cancellationToken) =>
{
    stats.RecordEndpointRun();
    context.Response.Headers.CacheControl = "no-store";
    view ??= "summary";
    if (view is not ("summary" or "detail"))
    {
        return Results.BadRequest(new { error = "Use view=summary or view=detail." });
    }

    stats.RecordSourceRead();
    var product = await store.ReadAsync(id, cancellationToken);
    if (product is null)
    {
        return Results.NotFound();
    }

    context.Response.Headers["X-Generated-By"] = node;
    context.Response.Headers["X-Generation-Id"] = Guid.NewGuid().ToString("N");
    return view == "summary"
        ? Results.Ok(new { product.Id, product.Name, product.Version })
        : Results.Ok(product);
})
    .WithMetadata(new ObserveProductGet())
    .CacheOutput("product");

app.MapPatch("/products/{id:int}", async (int id, RenameProduct request, ProductStore store,
    IOutputCacheStore outputCacheStore, CancellationToken cancellationToken) =>
{
    var name = request.Name?.Trim();
    if (string.IsNullOrEmpty(name) || name.Length > 80)
    {
        return Results.BadRequest(new { error = "Name must contain 1–80 characters." });
    }

    var product = await store.RenameAsync(id, name, cancellationToken);
    if (product is null)
    {
        return Results.NotFound();
    }

    // SQL has committed. Retry only the idempotent tag eviction, independently of the client.
    if (!await EvictResponseAsync(outputCacheStore, ProductTagPolicy.Tag(id), app.Logger))
    {
        return Results.Json(new { error = "Product committed; cache eviction failed.", product.Id, product.Version },
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    return Results.Ok(product);
});

app.Run();

string RequireSetting(string key)
    => builder.Configuration[key] is { Length: > 0 } value
        ? value
        : throw new InvalidOperationException($"The {key} setting is required.");

static async Task<bool> EvictResponseAsync(IOutputCacheStore store, string tag, ILogger logger)
{
    for (var attempt = 1; attempt <= 3; attempt++)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try
        {
            await store.EvictByTagAsync(tag, deadline.Token);
            return true;
        }
        catch (Exception exception) when (exception is RedisException or TimeoutException or OperationCanceledException)
        {
            logger.LogWarning("Output Cache eviction attempt {Attempt} failed for {Tag}.", attempt, tag);
            if (attempt < 3)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(150 * attempt));
            }
        }
    }

    return false;
}

internal sealed record RenameProduct(string? Name);

internal sealed class ObserveProductGet;
