using System.Diagnostics;
using System.Text.Json;
using StackExchange.Redis;

internal sealed class SharedProductCache(IConnectionMultiplexer connection, ILogger<SharedProductCache> logger)
{
    private static readonly TimeSpan LeaseLifetime = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan SnapshotLifetime = TimeSpan.FromMinutes(2);

    private const string AdvanceVersionScript = """
        local current = tonumber(redis.call('GET', KEYS[1]))
        local proposed = tonumber(ARGV[1])
        if not current or current < proposed then
            redis.call('SET', KEYS[1], ARGV[1])
            return proposed
        end
        return current
        """;

    private const string PublishSnapshotScript = """
        if redis.call('GET', KEYS[1]) == ARGV[1] and redis.call('GET', KEYS[2]) == ARGV[2] then
            return redis.call('PSETEX', KEYS[3], ARGV[4], ARGV[3])
        end
        return 0
        """;

    private const string ReleaseLeaseScript = """
        if redis.call('GET', KEYS[1]) == ARGV[1] then
            return redis.call('DEL', KEYS[1])
        end
        return 0
        """;

    private readonly IDatabase _redis = connection.GetDatabase();

    public async Task<int?> ReadVersionAsync(int id, CancellationToken cancellationToken)
    {
        var value = await _redis.StringGetAsync(VersionKey(id)).WaitAsync(cancellationToken);
        return value.TryParse(out int version) && version > 0 ? version : null;
    }

    public async Task<int> PublishVersionAsync(int id, int version, CancellationToken cancellationToken)
    {
        var current = await _redis.ScriptEvaluateAsync(AdvanceVersionScript, [VersionKey(id)], [version])
            .WaitAsync(cancellationToken);
        return (int)current;
    }

    public async Task<ProductSnapshot> ReadOrLoadAsync(
        int id,
        int version,
        Func<CancellationToken, Task<ProductSnapshot?>> readSource,
        Action recordLeaseWait,
        CancellationToken cancellationToken)
    {
        var snapshotKey = SnapshotKey(id, version);
        var leaseKey = LeaseKey(id, version);
        var token = Guid.NewGuid().ToString("N");
        var timer = Stopwatch.StartNew();
        var hasWaited = false;

        while (timer.Elapsed < WaitLimit)
        {
            var shared = await ReadSnapshotAsync(snapshotKey, cancellationToken);
            if (shared is not null)
            {
                return shared;
            }

            if (await _redis.StringSetAsync(leaseKey, token, LeaseLifetime, when: When.NotExists)
                .WaitAsync(cancellationToken))
            {
                try
                {
                    shared = await ReadSnapshotAsync(snapshotKey, cancellationToken);
                    if (shared is not null)
                    {
                        return shared;
                    }

                    var loaded = await readSource(cancellationToken);
                    if (loaded is null || loaded.Version != version)
                    {
                        if (loaded is not null && loaded.Version > version)
                        {
                            await PublishVersionAsync(id, loaded.Version, cancellationToken);
                        }

                        throw new CacheGenerationChangedException();
                    }

                    // Both the current generation and the lease owner must still match.
                    await _redis.ScriptEvaluateAsync(PublishSnapshotScript,
                        [leaseKey, VersionKey(id), snapshotKey],
                        [token, version, JsonSerializer.Serialize(loaded), (long)SnapshotLifetime.TotalMilliseconds])
                        .WaitAsync(cancellationToken);
                    return loaded;
                }
                finally
                {
                    await ReleaseAsync(leaseKey, token);
                }
            }

            if (!hasWaited)
            {
                hasWaited = true;
                recordLeaseWait();
            }

            await Task.Delay(Random.Shared.Next(40, 100), cancellationToken);
        }

        throw new TimeoutException("Waiting for a shared product snapshot timed out.");
    }

    private async Task<ProductSnapshot?> ReadSnapshotAsync(RedisKey key, CancellationToken cancellationToken)
    {
        var value = await _redis.StringGetAsync(key).WaitAsync(cancellationToken);
        return value.HasValue ? JsonSerializer.Deserialize<ProductSnapshot>(value.ToString()) : null;
    }

    private async Task ReleaseAsync(RedisKey key, string token)
    {
        try
        {
            await _redis.ScriptEvaluateAsync(ReleaseLeaseScript, [key], [token]).WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch (Exception error) when (error is RedisException or TimeoutException)
        {
            logger.LogWarning("Product snapshot lease release failed. The short expiry still applies.");
        }
    }

    // The Redis hash tag keeps the current marker, lease and snapshot in the same slot.
    private static string Prefix(int id) => $"cache-consistency:product:{{{id}}}";
    private static RedisKey VersionKey(int id) => $"{Prefix(id)}:current";
    private static RedisKey SnapshotKey(int id, int version) => $"{Prefix(id)}:snapshot:{version}";
    private static RedisKey LeaseKey(int id, int version) => $"{Prefix(id)}:lease:{version}";
}

internal sealed class CacheGenerationChangedException : Exception;
