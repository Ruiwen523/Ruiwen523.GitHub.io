using System.Collections.Concurrent;

internal sealed class CacheObservations
{
    private static readonly CacheStatistics Empty = new(0, 0, null, null);
    private readonly ConcurrentDictionary<int, CacheStatistics> products = new();

    public CacheStatistics Get(int id) => products.GetValueOrDefault(id, Empty);

    public void Record(int id, ProductLookup lookup, int httpStatus) =>
        products.AddOrUpdate(id,
            new CacheStatistics(1, lookup.SourceReads, lookup.Cache, httpStatus),
            (_, current) => new CacheStatistics(current.GetRequests + 1,
                Math.Max(current.SourceReads, lookup.SourceReads), lookup.Cache, httpStatus));
}

internal sealed record CacheStatistics(int GetRequests, int SourceReads, string? LastBackendCache, int? LastHttpStatus);
