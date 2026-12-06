using Microsoft.Extensions.Caching.Memory;

internal sealed class ProductCatalog(IMemoryCache cache)
{
    // The seeded set is fixed. Each entry is the gate for that product's source and cache operations.
    private readonly Dictionary<int, ProductState> products = new()
    {
        [1] = new(new ProductSnapshot(1, "Mechanical Keyboard", 1), TimeSpan.FromSeconds(8), null),
        [2] = new(new ProductSnapshot(2, "Wireless Mouse", 1), null, TimeSpan.FromSeconds(5)),
        [3] = new(new ProductSnapshot(3, "USB-C Hub", 1), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(5)),
        [4] = new(new ProductSnapshot(4, "Monitor Arm", 1), TimeSpan.FromSeconds(60), null)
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
            cache.Set(key, fresh, state.CreateEntryOptions());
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

    private sealed class ProductState(ProductSnapshot snapshot, TimeSpan? absolute, TimeSpan? sliding)
    {
        public object Gate { get; } = new();
        public ProductSnapshot Snapshot { get; set; } = snapshot;
        public int SourceReads { get; set; }

        public MemoryCacheEntryOptions CreateEntryOptions() => new()
        {
            AbsoluteExpirationRelativeToNow = absolute,
            SlidingExpiration = sliding
        };
    }
}

internal sealed record ProductSnapshot(int Id, string Name, int Version);
internal sealed record ProductLookup(ProductSnapshot Product, string Cache, int SourceReads);
