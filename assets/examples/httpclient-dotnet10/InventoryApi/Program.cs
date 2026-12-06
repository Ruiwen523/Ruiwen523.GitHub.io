using System.Collections.Concurrent;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();
var runs = new ConcurrentDictionary<Guid, RunCounters>();

app.MapGet("/healthz", () => TypedResults.Ok(new { status = "healthy", service = "inventory-api" }));

app.MapGet("/inventory/stock/{sku}", async (string sku, HttpRequest request, CancellationToken requestAborted) =>
{
    if (!TryReadRunId(request, out Guid runId))
    {
        return Results.BadRequest(new { code = "invalid_lab_run" });
    }

    var counters = runs.GetOrAdd(runId, static _ => new RunCounters());
    int attempt = counters.StartAttempt();
    switch (sku)
    {
        case "missing":
            return Results.NotFound(new { code = "stock_not_found" });
        case "down":
        case "recover" when attempt == 1:
            return Results.Json(new { code = "upstream_unavailable" }, statusCode: 503);
        case "slow":
        case "cancel":
            // Delay before sending headers so each resilience attempt covers the wait.
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(10), requestAborted);
            }
            catch (OperationCanceledException) when (requestAborted.IsCancellationRequested)
            {
                counters.RecordAbort();
                throw;
            }
            break;
        case "available":
        case "recover":
            break;
        default:
            return Results.NotFound(new { code = "stock_not_found" });
    }

    return Results.Ok(new { sku, available = true, quantity = 8 });
});

app.MapPost("/inventory/reservations", (ReservationInput input, HttpRequest request) =>
{
    if (!TryReadRunId(request, out Guid runId))
    {
        return Results.BadRequest(new { code = "invalid_lab_run" });
    }

    if (input.Sku != "available" || input.Quantity != 1)
    {
        return Results.BadRequest(new { code = "invalid_reservation" });
    }

    var counters = runs.GetOrAdd(runId, static _ => new RunCounters());
    counters.StartAttempt();
    // Record a demonstration side effect before sending the failure response.
    counters.RecordReservation();
    return Results.Json(new { code = "response_failed_after_write" }, statusCode: 503);
});

app.MapGet("/lab/attempts/{runId:guid}", (Guid runId) =>
{
    runs.TryGetValue(runId, out var counters);
    return Results.Ok(new
    {
        attempts = counters?.Attempts ?? 0,
        aborted = counters?.Aborted ?? 0,
        reservations = counters?.Reservations ?? 0
    });
});

app.Run();

static bool TryReadRunId(HttpRequest request, out Guid runId) =>
    Guid.TryParseExact(request.Headers["X-Lab-Run"], "D", out runId);

internal sealed record ReservationInput(string? Sku, int Quantity);

internal sealed class RunCounters
{
    private int attempts;
    private int aborted;
    private int reservations;

    public int Attempts => Volatile.Read(ref attempts);
    public int Aborted => Volatile.Read(ref aborted);
    public int Reservations => Volatile.Read(ref reservations);
    public int StartAttempt() => Interlocked.Increment(ref attempts);
    public void RecordAbort() => Interlocked.Increment(ref aborted);
    public void RecordReservation() => Interlocked.Increment(ref reservations);
}
