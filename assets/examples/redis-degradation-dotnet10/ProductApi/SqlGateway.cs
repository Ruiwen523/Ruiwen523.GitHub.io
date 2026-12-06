using System.Collections.Concurrent;
using System.Threading.RateLimiting;
using Microsoft.Data.SqlClient;

internal sealed class SqlGateway(ProductStore store, LabDiagnostics diagnostics, LabSqlGate gate) : IDisposable
{
    private const long RetainForMilliseconds = 180_000;
    private readonly ConcurrentDictionary<int, Lazy<Task<ProductSnapshot?>>> _inFlight = new();
    private readonly ConcurrentDictionary<int, LocalSnapshot> _localSnapshots = new();
    private readonly ConcurrencyLimiter _limiter = new(new ConcurrencyLimiterOptions
    {
        PermitLimit = 2,
        QueueLimit = 0,
        QueueProcessingOrder = QueueProcessingOrder.OldestFirst
    });

    public ProductSnapshot? ReadLocal(int id, int? version = null)
    {
        if (!_localSnapshots.TryGetValue(id, out var entry) ||
            Environment.TickCount64 - entry.ReadAt >= RetainForMilliseconds ||
            (version is not null && version != entry.Version))
        {
            return null;
        }

        return entry.Product;
    }

    public void DiscardOlderLocal(int id, int version)
    {
        var floor = new LocalSnapshot(version, null, Environment.TickCount64);
        _localSnapshots.AddOrUpdate(id, floor, (_, entry) => entry.Version < version ? floor : entry);
    }

    public Task<ProductSnapshot?> ReadAsync(int id, CancellationToken cancellationToken)
    {
        // A canceled client stops waiting, but other requests can still use this in-flight read.
        var read = _inFlight.GetOrAdd(id, key => new Lazy<Task<ProductSnapshot?>>(() => ReadFullAsync(key)));
        return read.Value.WaitAsync(cancellationToken);
    }

    public Task<int?> ReadVersionAsync(int id, CancellationToken cancellationToken)
        => WithPermitAsync(token => store.ReadVersionAsync(id, token), cancellationToken);

    public Task<IReadOnlyList<(int Id, int Version)>> ReadVersionsAsync(CancellationToken cancellationToken)
        => WithPermitAsync(store.ReadVersionsAsync, cancellationToken);

    public Task<ProductSnapshot?> RenameAsync(int id, string name, CancellationToken cancellationToken)
        => WithPermitAsync(token => store.RenameAsync(id, name, token), cancellationToken);

    public void Dispose() => _limiter.Dispose();

    private async Task<ProductSnapshot?> ReadFullAsync(int id)
    {
        try
        {
            var product = await WithPermitAsync(token =>
            {
                diagnostics.RecordSourceRead();
                return store.ReadAsync(id, token);
            }, CancellationToken.None, gateFullRead: true);

            if (product is not null)
            {
                var snapshot = new LocalSnapshot(product.Version, product, Environment.TickCount64);
                _localSnapshots.AddOrUpdate(id, snapshot, (_, existing) =>
                    existing.Version > snapshot.Version ? existing : snapshot);
            }

            return product;
        }
        finally
        {
            _inFlight.TryRemove(id, out _);
        }
    }

    private async Task<T> WithPermitAsync<T>(
        Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken, bool gateFullRead = false)
    {
        using var lease = _limiter.AttemptAcquire();
        if (!lease.IsAcquired)
        {
            throw new SqlUnavailableException();
        }

        diagnostics.EnterSql();
        try
        {
            if (gateFullRead)
            {
                await gate.WaitAsync();
            }

            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(3));
            return await operation(deadline.Token);
        }
        catch (SqlException)
        {
            throw new SqlUnavailableException();
        }
        catch (TimeoutException)
        {
            throw new SqlUnavailableException();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new SqlUnavailableException();
        }
        finally
        {
            diagnostics.ExitSql();
        }
    }

    private sealed record LocalSnapshot(int Version, ProductSnapshot? Product, long ReadAt);
}

internal sealed class SqlUnavailableException : Exception;
