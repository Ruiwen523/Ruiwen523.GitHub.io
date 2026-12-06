using Microsoft.Extensions.Http.Resilience;
using OrderApi;
using Polly;

var builder = WebApplication.CreateBuilder(args);
string baseAddressSetting = builder.Configuration["Inventory:BaseAddress"] ?? "http://127.0.0.1:5092/";
if (!Uri.TryCreate(baseAddressSetting, UriKind.Absolute, out var inventoryBaseAddress)
    || inventoryBaseAddress.Scheme is not ("http" or "https")
    || !inventoryBaseAddress.AbsolutePath.EndsWith('/')
    || !string.IsNullOrEmpty(inventoryBaseAddress.Query)
    || !string.IsNullOrEmpty(inventoryBaseAddress.Fragment)
    || !string.IsNullOrEmpty(inventoryBaseAddress.UserInfo))
{
    throw new InvalidOperationException("Set Inventory:BaseAddress to an absolute HTTP(S) base URL ending in '/'.");
}

builder.Services.AddHttpClient<InventoryClient>(client =>
{
    client.BaseAddress = inventoryBaseAddress;
    // The resilience pipeline and the linked operation token own the time budgets.
    client.Timeout = Timeout.InfiniteTimeSpan;
})
.AddStandardResilienceHandler(options =>
{
    options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(2);
    options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(5);
    options.Retry.MaxRetryAttempts = 1;
    options.Retry.BackoffType = DelayBackoffType.Constant;
    options.Retry.Delay = TimeSpan.FromMilliseconds(100);
    options.Retry.UseJitter = false;
    options.Retry.DisableForUnsafeHttpMethods();
    options.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(6);
    options.CircuitBreaker.BreakDuration = TimeSpan.FromSeconds(6);
    options.CircuitBreaker.MinimumThroughput = 4;
    options.CircuitBreaker.FailureRatio = 1.0;
});

var app = builder.Build();
app.MapGet("/healthz", () => TypedResults.Ok(new { status = "healthy", service = "order-api" }));

app.MapGet("/orders/stock/{sku}", async (
    string sku, HttpRequest request, InventoryClient inventory, CancellationToken requestAborted) =>
{
    if (!TryReadRunId(request, out Guid runId))
    {
        return Results.BadRequest(new { code = "invalid_lab_run" });
    }

    return ToHttpResult(await inventory.GetStockAsync(sku, runId, requestAborted));
});

app.MapPost("/orders/reservations", async (
    ReservationInput input, HttpRequest request, InventoryClient inventory, CancellationToken requestAborted) =>
{
    if (!TryReadRunId(request, out Guid runId))
    {
        return Results.BadRequest(new { code = "invalid_lab_run" });
    }

    if (input.Sku != "available" || input.Quantity != 1)
    {
        return Results.BadRequest(new { code = "invalid_reservation" });
    }

    return ToHttpResult(await inventory.ReserveAsync(input, runId, requestAborted));
});

app.Run();

static bool TryReadRunId(HttpRequest request, out Guid runId) =>
    Guid.TryParseExact(request.Headers["X-Lab-Run"], "D", out runId);

static IResult ToHttpResult(InventoryResult result) =>
    result.StatusCode == StatusCodes.Status204NoContent
        ? Results.NoContent()
        : Results.Json(result.Body, statusCode: result.StatusCode);
