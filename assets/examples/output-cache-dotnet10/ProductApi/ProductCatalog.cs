using Microsoft.Extensions.Caching.Memory;

sealed class ProductCatalog(IMemoryCache cache)
{
    private readonly Dictionary<int, ProductState> _products = new()
    {
        [1] = new(new(1, "Mechanical Keyboard", 1, "A compact mechanical keyboard.")),
        [2] = new(new(2, "Wireless Mouse", 1, "An ergonomic wireless mouse.")),
        [3] = new(new(3, "USB-C Hub", 1, "A four-port USB-C expansion hub.")),
        [4] = new(new(4, "Monitor Arm", 1, "An adjustable monitor arm."))
    };

    public void RecordArrival(int id)
    {
        if (_products.TryGetValue(id, out var state))
        {
            lock (state.Gate)
            {
                state.Received++;
            }
        }
    }

    public (Product Product, long Execution)? Read(int id)
    {
        if (!_products.TryGetValue(id, out var state))
        {
            return null;
        }

        lock (state.Gate)
        {
            var product = cache.GetOrCreate(DataKey(id), entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(120);
                state.SourceReads++;
                return state.Current;
            })!;

            return (product, ++state.EndpointRuns);
        }
    }

    public Product? Rename(int id, string name)
    {
        if (!_products.TryGetValue(id, out var state))
        {
            return null;
        }

        lock (state.Gate)
        {
            state.Current = state.Current with { Name = name, Version = state.Current.Version + 1 };
            cache.Remove(DataKey(id));
            return state.Current;
        }
    }

    public ProductStats? GetStats(int id)
    {
        if (!_products.TryGetValue(id, out var state))
        {
            return null;
        }

        lock (state.Gate)
        {
            return new(state.Received, state.EndpointRuns, state.SourceReads);
        }
    }

    private static string DataKey(int id) => $"product-data:{id}";

    private sealed class ProductState(Product product)
    {
        public object Gate { get; } = new();
        public Product Current { get; set; } = product;
        public long Received { get; set; }
        public long EndpointRuns { get; set; }
        public long SourceReads { get; set; }
    }
}

sealed record Product(int Id, string Name, int Version, string Description);

sealed record ProductStats(long Received, long EndpointRuns, long SourceReads);
