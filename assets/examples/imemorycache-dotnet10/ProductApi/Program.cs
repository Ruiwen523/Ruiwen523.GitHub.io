using Microsoft.Extensions.Caching.Memory;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<ProductCatalog>();

var app = builder.Build();
app.MapGet("/healthz", () => Results.Ok(new { status = "ready" }));

app.MapGet("/products/{id:int}", (int id, ProductCatalog catalog) =>
    catalog.Get(id) is { } result
        ? Results.Ok(result)
        : Results.NotFound(new { code = "product_not_found" }));

app.MapPatch("/products/{id:int}", (int id, RenameProduct request, ProductCatalog catalog) =>
{
    if (request.Name?.Trim() is not { Length: > 0 and <= 80 } name)
    {
        return Results.BadRequest(new { code = "invalid_product_name" });
    }

    return catalog.Rename(id, name) is { } product
        ? Results.Ok(product)
        : Results.NotFound(new { code = "product_not_found" });
});

app.Run();

internal sealed record RenameProduct(string? Name);
