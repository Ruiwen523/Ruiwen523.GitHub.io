using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Hybrid;

internal sealed class ProductCache(ProductStore store, HybridCache hybrid, IDistributedCache distributed)
{
    private static readonly HybridCacheEntryOptions NormalLifetime = new()
    {
        Expiration = TimeSpan.FromSeconds(60),
        LocalCacheExpiration = TimeSpan.FromSeconds(8)
    };

    private static readonly HybridCacheEntryOptions AbsoluteDemoLifetime = new()
    {
        Expiration = TimeSpan.FromSeconds(8),
        LocalCacheExpiration = TimeSpan.FromSeconds(2)
    };

    private static readonly DistributedCacheEntryOptions SlidingDemoLifetime = new()
    {
        SlidingExpiration = TimeSpan.FromSeconds(5),
        AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(1)
    };

    private readonly ConcurrentDictionary<int, int> reads = new();

    public ValueTask<ProductSnapshot?> ReadHybridAsync(int id, CancellationToken token) =>
        hybrid.GetOrCreateAsync(HybridKey(id), ct => ReadSourceAsync(id, ct),
            id == 2 ? AbsoluteDemoLifetime : NormalLifetime, cancellationToken: token);

    public async ValueTask<ProductSnapshot?> ReadSlidingAsync(int id, CancellationToken token)
    {
        string key = SlidingKey(id);
        byte[]? payload = await distributed.GetAsync(key, token);
        if (payload is not null)
        {
            return JsonSerializer.Deserialize<ProductSnapshot>(payload, JsonSerializerOptions.Web);
        }

        ProductSnapshot? product = await ReadSourceAsync(id, token);
        if (product is not null)
        {
            await distributed.SetAsync(key, JsonSerializer.SerializeToUtf8Bytes(product, JsonSerializerOptions.Web),
                SlidingDemoLifetime, token);
        }

        return product;
    }

    public async ValueTask<ProductSnapshot?> ReadSourceAsync(int id, CancellationToken token)
    {
        ProductSnapshot? product = await store.ReadAsync(id, token);
        if (product is not null)
        {
            reads.AddOrUpdate(id, 1, static (_, count) => count + 1);
        }

        return product;
    }

    public int SourceReads(int id) => reads.GetValueOrDefault(id);

    public async Task InvalidateAsync(int id, CancellationToken token)
    {
        await Task.WhenAll(hybrid.RemoveAsync(HybridKey(id), token).AsTask(), distributed.RemoveAsync(SlidingKey(id), token));
    }

    private static string HybridKey(int id) => $"product:v1:{id}";
    private static string SlidingKey(int id) => $"product-sliding:v1:{id}";
}
