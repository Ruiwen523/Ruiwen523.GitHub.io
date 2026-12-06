using Microsoft.Data.SqlClient;
using ReplayLab;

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
    ?? throw new InvalidOperationException("Set Database__Password through Compose.");
var store = new OrderStore(OrderStore.CreateConnectionString(server, password));
builder.Services.AddSingleton(store);

var app = builder.Build();
if (builder.Configuration.GetValue("Database:Initialize", true))
{
    using var startup = new CancellationTokenSource(TimeSpan.FromSeconds(45));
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
        // Do not expose SQL connection details in the readiness response.
    }

    return Results.Json(new { status = "unavailable" }, statusCode: 503);
});

app.MapPost("/orders", async (OrderRequest request, HttpRequest http, OrderStore db, CancellationToken token) =>
{
    var keys = http.Headers["Idempotency-Key"];
    string key = keys.ToString();
    if (keys.Count != 1 || key.Length is < 1 or > 80
        || key.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))
    {
        return Results.BadRequest(new { code = "invalid_idempotency_key" });
    }

    if (request.Scenario is not ("normal" or "missing-template" or "publisher-gap" or "consumer-gap"))
    {
        return Results.BadRequest(new { code = "invalid_scenario" });
    }

    var result = await db.CreateAsync(key, request.Scenario, token);
    if (!result.PayloadMatches)
    {
        return Results.Conflict(new { code = "idempotency_payload_mismatch" });
    }

    var body = new { result.OrderId, result.EventId };
    return result.Created ? Results.Created($"/orders/{result.OrderId:D}", body) : Results.Ok(body);
});

app.MapGet("/orders/{orderId:guid}", async (Guid orderId, OrderStore db, CancellationToken token) =>
    await db.GetAsync(orderId, token) is { } state
        ? Results.Ok(state)
        : Results.NotFound(new { code = "order_not_found" }));

app.MapPost("/ops/orders/{orderId:guid}/repair", async (Guid orderId, OrderStore db, CancellationToken token) =>
    await db.RepairAsync(orderId, token)
        ? Results.NoContent()
        : Results.NotFound(new { code = "order_not_found" }));

app.MapPost("/ops/dead-letters/{eventId:guid}/replays", async (
    Guid eventId, ReplayRequest request, OrderStore db, CancellationToken token) =>
{
    if (request.ReplayId == Guid.Empty)
    {
        return Results.BadRequest(new { code = "invalid_replay_id" });
    }

    var result = await db.ReplayAsync(eventId, request.ReplayId, token);
    return result.Outcome switch
    {
        "Created" or "Existing" => Results.Accepted(value: new { result.ReplayId, created = result.Outcome == "Created" }),
        "Unrepaired" => Results.Conflict(new { code = "template_missing" }),
        "Conflict" => Results.Conflict(new { code = "replay_id_conflict" }),
        _ => Results.NotFound(new { code = "dead_letter_not_found" })
    };
});

await app.RunAsync();
return 0;

internal sealed record OrderRequest(string? Scenario);
internal sealed record ReplayRequest(Guid ReplayId);
