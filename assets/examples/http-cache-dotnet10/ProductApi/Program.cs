using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Net.Http.Headers;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<ProductCatalog>();
builder.Services.AddSingleton<CacheObservations>();

var app = builder.Build();
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = context => context.Context.Response.Headers.CacheControl =
        context.Context.Request.Path.StartsWithSegments("/assets")
            ? "public, max-age=31536000, immutable"
            : "no-cache"
});

app.MapGet("/healthz", (HttpResponse response) =>
{
    response.Headers.CacheControl = "no-store";
    return Results.Ok(new { status = "ready" });
});

app.MapGet("/products/{id:int}", (int id, string? policy, HttpContext http, ProductCatalog catalog, CacheObservations observations) =>
{
    string? cacheControl = policy switch
    {
        "max-age" => "private, max-age=60",
        null or "no-cache" => "private, no-cache",
        "no-store" => "no-store",
        _ => null
    };
    http.Response.Headers.CacheControl = "no-store";
    if (cacheControl is null)
    {
        return Results.BadRequest(new { code = "unknown_cache_policy" });
    }

    if (catalog.Get(id) is not { } result)
    {
        return Results.NotFound(new { code = "product_not_found" });
    }

    // Keep diagnostics separate from the product representation whose bytes define the ETag.
    byte[] body = JsonSerializer.SerializeToUtf8Bytes(result.Product, JsonSerializerOptions.Web);
    http.Response.Headers.CacheControl = cacheControl;
    if (policy != "no-store")
    {
        var etag = new EntityTagHeaderValue($"\"{Convert.ToHexStringLower(SHA256.HashData(body))}\"");
        http.Response.GetTypedHeaders().ETag = etag;
        var candidates = http.Request.GetTypedHeaders().IfNoneMatch;
        if (candidates.Any(candidate => candidate.Equals(EntityTagHeaderValue.Any)
                || candidate.Compare(etag, useStrongComparison: false)))
        {
            observations.Record(id, result, StatusCodes.Status304NotModified);
            return Results.StatusCode(StatusCodes.Status304NotModified);
        }
    }

    observations.Record(id, result, StatusCodes.Status200OK);
    return Results.Bytes(body, "application/json; charset=utf-8");
});

app.MapPatch("/products/{id:int}", (int id, RenameProduct request, HttpResponse response, ProductCatalog catalog) =>
{
    response.Headers.CacheControl = "no-store";
    if (request.Name?.Trim() is not { Length: > 0 and <= 80 } name)
    {
        return Results.BadRequest(new { code = "invalid_product_name" });
    }

    return catalog.Rename(id, name) is { } product
        ? Results.Ok(product)
        : Results.NotFound(new { code = "product_not_found" });
});

app.MapGet("/lab/stats/{id:int}", (int id, HttpResponse response, CacheObservations observations) =>
{
    response.Headers.CacheControl = "no-store";
    return Results.Ok(observations.Get(id));
});

app.Run();

internal sealed record RenameProduct(string? Name);
