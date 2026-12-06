using Microsoft.Extensions.Caching.Hybrid;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);
string node = builder.Configuration["Lab:Node"] ?? "A";
if (node is not ("A" or "B"))
{
    throw new InvalidOperationException("Set Lab__Node to A or B.");
}

string password = builder.Configuration["MSSQL_SA_PASSWORD"]
    ?? throw new InvalidOperationException("Set MSSQL_SA_PASSWORD before starting the product API.");
string connectionString = ProductStore.CreateConnectionString(
    builder.Configuration["Database:Server"] ?? "127.0.0.1,11434", password);
builder.Services.AddSingleton(new ProductStore(connectionString));
builder.Services.AddStackExchangeRedisCache(options =>
{
    options.InstanceName = "hybridcache-lab:";
    options.ConfigurationOptions = ConfigurationOptions.Parse(
        builder.Configuration["Redis:Endpoint"] ?? "127.0.0.1:16381");
    options.ConfigurationOptions.AbortOnConnectFail = false;
    options.ConfigurationOptions.ConnectTimeout = 2000;
    options.ConfigurationOptions.AsyncTimeout = 2000;
});
builder.Services.AddHybridCache();
builder.Services.AddSingleton<ProductCache>();

var app = builder.Build();
if (builder.Configuration.GetValue("Database:Initialize", node == "A"))
{
    using var startup = new CancellationTokenSource(TimeSpan.FromSeconds(45));
    await app.Services.GetRequiredService<ProductStore>().InitializeAsync(startup.Token);
}

app.MapGet("/healthz", async (ProductStore store, CancellationToken token) =>
    await store.IsReadyAsync(token)
        ? Results.Ok(new { status = "ready", node })
        : Results.Json(new { status = "unavailable" }, statusCode: 503));

app.MapGet("/products/{id:int}", async (int id, ProductCache products, CancellationToken token) =>
    ReadResult(await products.ReadHybridAsync(id, token), id, "hybrid", products));
app.MapGet("/products/{id:int}/fresh", async (int id, ProductCache products, CancellationToken token) =>
    ReadResult(await products.ReadSourceAsync(id, token), id, "fresh", products));
app.MapGet("/products/{id:int}/sliding", async (int id, ProductCache products, CancellationToken token) =>
    ReadResult(await products.ReadSlidingAsync(id, token), id, "sliding", products));

app.MapPatch("/products/{id:int}", async (
    int id, RenameProduct request, ProductStore store, ProductCache products, CancellationToken token) =>
{
    if (request.Name?.Trim() is not { Length: > 0 and <= 80 } name)
    {
        return Results.BadRequest(new { code = "invalid_product_name" });
    }

    ProductSnapshot? committed = await store.RenameAsync(id, name, token);
    if (committed is null)
    {
        return Results.NotFound(new { code = "product_not_found" });
    }

    // Complete invalidation even if the original caller disconnects after the SQL commit.
    using var invalidation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
    try
    {
        await products.InvalidateAsync(id, invalidation.Token);
        return Results.Ok(committed);
    }
    catch (Exception error) when (error is RedisException or OperationCanceledException or TimeoutException)
    {
        app.Logger.LogWarning("Product {ProductId} was saved, but cache invalidation could not be confirmed.", id);
        return Results.Json(new { code = "cache_invalidation_unconfirmed", product = committed }, statusCode: 503);
    }
});

app.Run();

IResult ReadResult(ProductSnapshot? product, int id, string readMode, ProductCache products) =>
    product is null
        ? Results.NotFound(new { code = "product_not_found" })
        : Results.Ok(new { product, node, sourceReads = products.SourceReads(id), readMode });

internal sealed record RenameProduct(string? Name);
