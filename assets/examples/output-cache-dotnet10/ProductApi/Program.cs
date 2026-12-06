using Microsoft.AspNetCore.OutputCaching;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<ProductCatalog>();
builder.Services.AddOutputCache(options => options.AddPolicy("product", policy => policy
    .Expire(TimeSpan.FromSeconds(60))
    .SetVaryByQuery("view")
    .AddPolicy<ProductTagPolicy>()));

var app = builder.Build();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRouting();
app.Use(async (context, next) =>
{
    // Observe arrivals before the Output Cache can short-circuit the endpoint.
    if (HttpMethods.IsGet(context.Request.Method) &&
        context.GetEndpoint()?.Metadata.GetMetadata<ObserveProductGet>() is not null &&
        int.TryParse(context.Request.RouteValues["id"]?.ToString(), out var id))
    {
        context.RequestServices.GetRequiredService<ProductCatalog>().RecordArrival(id);
    }

    await next(context);
});
app.UseOutputCache();

app.MapGet("/healthz", () => new { status = "ready" });
app.MapGet("/products/{id:int}", (int id, HttpContext context, ProductCatalog catalog) =>
        ReadProduct(id, context, catalog, browserCache: false))
    .WithMetadata(new ObserveProductGet())
    .CacheOutput("product");
app.MapGet("/browser/products/{id:int}", (int id, HttpContext context, ProductCatalog catalog) =>
        ReadProduct(id, context, catalog, browserCache: true))
    .WithMetadata(new ObserveProductGet());

app.MapGet("/lab/stats/{id:int}", (int id, HttpContext context, ProductCatalog catalog) =>
{
    context.Response.Headers.CacheControl = "no-store";
    return catalog.GetStats(id) is { } stats ? Results.Ok(stats) : Results.NotFound();
});

app.MapPatch("/products/{id:int}", async (
    int id, RenameProduct request, ProductCatalog catalog, IOutputCacheStore outputCacheStore) =>
{
    var name = request.Name?.Trim();
    if (string.IsNullOrEmpty(name) || name.Length > 80)
    {
        return Results.BadRequest(new { error = "Name must have 1–80 characters." });
    }

    var product = catalog.Rename(id, name);
    if (product is null)
    {
        return Results.NotFound();
    }

    // Finish invalidation even if the caller disconnects after the write.
    await outputCacheStore.EvictByTagAsync(ProductTagPolicy.Tag(id), CancellationToken.None);
    return Results.Ok(product);
});

app.Run();

static IResult ReadProduct(int id, HttpContext context, ProductCatalog catalog, bool browserCache)
{
    context.Response.Headers.CacheControl = "no-store";
    var view = context.Request.Query.TryGetValue("view", out var views) ? views.ToString() : "summary";
    if (view is not ("summary" or "detail"))
    {
        return Results.BadRequest(new { error = "Use view=summary or view=detail." });
    }

    var read = catalog.Read(id);
    if (read is null)
    {
        return Results.NotFound();
    }

    var (product, execution) = read.Value;
    if (browserCache)
    {
        context.Response.Headers.CacheControl = "private, max-age=60";
    }

    context.Response.Headers["X-Endpoint-Execution"] = execution.ToString(System.Globalization.CultureInfo.InvariantCulture);
    return view == "detail"
        ? Results.Ok(product)
        : Results.Ok(new { product.Id, product.Name, product.Version });
}

sealed record RenameProduct(string? Name);

sealed class ObserveProductGet;
