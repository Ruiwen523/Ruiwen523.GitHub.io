using Microsoft.Data.SqlClient;
using OrderLab;

if (args is ["--healthcheck"])
{
    using var probe = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
    try
    {
        using var response = await probe.GetAsync("http://127.0.0.1:8080/healthz");
        return response.IsSuccessStatusCode ? 0 : 1;
    }
    catch (Exception error) when (error is HttpRequestException or TaskCanceledException)
    {
        return 1;
    }
}

var builder = WebApplication.CreateBuilder(args);
string server = builder.Configuration["Database:Server"] ?? "sqlserver,1433";
string password = builder.Configuration["Database:Password"]
    ?? throw new InvalidOperationException("Set Database__Password using the Compose environment.");
var store = new OrderStore(OrderStore.CreateConnectionString(server, password));
builder.Services.AddSingleton(store);

var app = builder.Build();
using (var startup = new CancellationTokenSource(TimeSpan.FromSeconds(45)))
{
    await store.InitializeAsync(startup.Token);
}

app.MapGet("/healthz", async (OrderStore db, CancellationToken token) =>
{
    try
    {
        if (await db.IsReadyAsync(token))
        {
            return Results.Ok(new { status = "healthy" });
        }
    }
    catch (SqlException)
    {
        // Keep the readiness response free of connection and credential details.
    }

    return Results.Json(new { status = "unavailable" }, statusCode: StatusCodes.Status503ServiceUnavailable);
});

app.MapPost("/orders", async (OrderRequest request, OrderStore db, CancellationToken token) =>
{
    if (request.Scenario is not ("normal" or "duplicate" or "transient" or "permanent"))
    {
        return Results.BadRequest(new { code = "invalid_scenario" });
    }

    var order = await db.CreateAsync(request.Scenario, token);
    return Results.Created($"/orders/{order.OrderId:D}", new { order.OrderId, order.EventId });
});

app.MapGet("/orders/{orderId:guid}", async (Guid orderId, OrderStore db, CancellationToken token) =>
    await db.GetAsync(orderId, token) is { } status
        ? Results.Ok(status)
        : Results.NotFound(new { code = "order_not_found" }));

await app.RunAsync();
return 0;

internal sealed record OrderRequest(string? Scenario);
