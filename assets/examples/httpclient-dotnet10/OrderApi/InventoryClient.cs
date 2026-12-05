using System.Net;
using System.Text.Json;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace OrderApi;

internal sealed class InventoryClient(HttpClient client)
{
    private static readonly TimeSpan OperationBudget = TimeSpan.FromSeconds(6);

    public Task<InventoryResult> GetStockAsync(string sku, Guid runId, CancellationToken requestAborted) =>
        SendAsync<StockReply>(HttpMethod.Get, $"inventory/stock/{Uri.EscapeDataString(sku)}",
            content: null, runId, requestAborted);

    public Task<InventoryResult> ReserveAsync(ReservationInput input, Guid runId, CancellationToken requestAborted) =>
        SendAsync<JsonElement>(HttpMethod.Post, "inventory/reservations", JsonContent.Create(input), runId, requestAborted);

    private async Task<InventoryResult> SendAsync<T>(
        HttpMethod method, string path, HttpContent? content, Guid runId, CancellationToken requestAborted)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(requestAborted);
        budget.CancelAfter(OperationBudget);
        using var request = new HttpRequestMessage(method, path) { Content = content };
        request.Headers.Add("X-Lab-Run", runId.ToString("D"));

        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, budget.Token);
            if (!response.IsSuccessStatusCode)
            {
                return response.StatusCode switch
                {
                    HttpStatusCode.NotFound => Failure(StatusCodes.Status404NotFound, "stock_not_found"),
                    HttpStatusCode.ServiceUnavailable => Failure(StatusCodes.Status503ServiceUnavailable, "upstream_unavailable"),
                    _ => Failure(StatusCodes.Status502BadGateway, "bad_upstream_response")
                };
            }

            if (response.StatusCode == HttpStatusCode.NoContent)
            {
                return new InventoryResult(StatusCodes.Status204NoContent, null);
            }

            var body = await response.Content.ReadFromJsonAsync<T>(cancellationToken: budget.Token);
            return body is null
                ? Failure(StatusCodes.Status502BadGateway, "bad_upstream_response")
                : new InventoryResult((int)response.StatusCode, body);
        }
        catch (BrokenCircuitException) when (!requestAborted.IsCancellationRequested)
        {
            return Failure(StatusCodes.Status503ServiceUnavailable, "circuit_open");
        }
        catch (TimeoutRejectedException) when (!requestAborted.IsCancellationRequested)
        {
            return Failure(StatusCodes.Status504GatewayTimeout, "upstream_timeout");
        }
        catch (OperationCanceledException) when (!requestAborted.IsCancellationRequested && budget.IsCancellationRequested)
        {
            return Failure(StatusCodes.Status504GatewayTimeout, "upstream_timeout");
        }
        catch (Exception error) when (!requestAborted.IsCancellationRequested
            && error is HttpRequestException or JsonException or IOException)
        {
            return Failure(StatusCodes.Status502BadGateway, "bad_upstream_response");
        }
    }

    private static InventoryResult Failure(int httpStatus, string code) => new(httpStatus, new { code });
}

internal sealed record InventoryResult(int StatusCode, object? Body);
internal sealed record StockReply(string Sku, bool Available, int Quantity);
internal sealed record ReservationInput(string? Sku, int Quantity);
