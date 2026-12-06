using Microsoft.Extensions.Caching.Memory;

internal sealed class ProductCatalog(IMemoryCache cache)
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(2);

    // The teaching data is fixed. Each state protects the source and cache of one product.
    private readonly Dictionary<int, ProductState> products = new()
    {
        [1] = new(new ProductSnapshot(1, "Mechanical Keyboard", 1)),
        [2] = new(new ProductSnapshot(2, "Wireless Mouse", 1)),
        [3] = new(new ProductSnapshot(3, "USB-C Hub", 1)),
        [4] = new(new ProductSnapshot(4, "Monitor Arm", 1))
    };

    public ProductLookup? Get(int id)
    {
        if (!products.TryGetValue(id, out var state))
        {
            return null;
        }

        string key = CacheKey(id);
        lock (state.Gate)
        {
            if (cache.TryGetValue(key, out ProductSnapshot? cached) && cached is not null)
            {
                return new ProductLookup(cached, "hit", state.SourceReads);
            }

            ProductSnapshot fresh = state.Snapshot;
            state.SourceReads++;
            cache.Set(key, fresh, Lifetime);
            return new ProductLookup(fresh, "miss", state.SourceReads);
        }
    }

    public ProductSnapshot? Rename(int id, string name)
    {
        if (!products.TryGetValue(id, out var state))
        {
            return null;
        }

        lock (state.Gate)
        {
            state.Snapshot = state.Snapshot with { Name = name, Version = state.Snapshot.Version + 1 };
            cache.Remove(CacheKey(id));
            return state.Snapshot;
        }
    }

    private static string CacheKey(int id) => $"product:v1:{id}";

    private sealed class ProductState(ProductSnapshot snapshot)
    {
        public object Gate { get; } = new();
        public ProductSnapshot Snapshot { get; set; } = snapshot;
        public int SourceReads { get; set; }
    }
}

internal sealed record ProductSnapshot(int Id, string Name, int Version);
internal sealed record ProductLookup(ProductSnapshot Product, string Cache, int SourceReads);
