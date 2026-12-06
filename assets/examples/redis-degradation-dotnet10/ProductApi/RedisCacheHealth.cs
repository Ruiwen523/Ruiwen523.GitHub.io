using Microsoft.AspNetCore.OutputCaching;
using StackExchange.Redis;

internal sealed class RedisCacheHealth(IConnectionMultiplexer connection, SqlGateway sql, LabDiagnostics diagnostics)
{
    private const int ProbeIntervalMilliseconds = 500;
    private static readonly TimeSpan CommandDeadline = TimeSpan.FromMilliseconds(350);
    private const string AdvanceVersionScript = """
        local current = tonumber(redis.call('GET', KEYS[1]))
        local proposed = tonumber(ARGV[1])
        if not current or current < proposed then
            redis.call('SET', KEYS[1], ARGV[1])
            return proposed
        end
        return current
        """;

    private readonly IDatabase _redis = connection.GetDatabase();
    private readonly object _sync = new();
    private string _state = "ready";
    private long _nextProbe;
    private bool _probeInFlight;

    public string State
    {
        get
        {
            lock (_sync)
            {
                return _state;
            }
        }
    }

    public static ConfigurationOptions CreateOptions(string configuration)
    {
        var options = ConfigurationOptions.Parse(configuration);
        options.AbortOnConnectFail = false;
        options.BacklogPolicy = BacklogPolicy.FailFast;
        options.AsyncTimeout = 350;
        options.SyncTimeout = 350;
        options.ConnectTimeout = 1500;
        return options;
    }

    public async Task SeedAsync(IReadOnlyList<(int Id, int Version)> versions, CancellationToken cancellationToken)
    {
        foreach (var (id, version) in versions)
        {
            await PublishVersionAsync(id, version, cancellationToken);
        }
    }

    public async Task<VersionProbe> CheckVersionAsync(int id, CancellationToken cancellationToken)
    {
        if (!await TryRecoverAsync())
        {
            return new(false, null);
        }

        try
        {
            var value = await _redis.StringGetAsync(VersionKey(id)).WaitAsync(CommandDeadline, cancellationToken);
            if (value.TryParse(out int version) && version > 0)
            {
                return new(true, version);
            }

            var authoritative = await sql.ReadVersionAsync(id, cancellationToken);
            return authoritative.HasValue
                ? new(true, await PublishVersionAsync(id, authoritative.Value, cancellationToken))
                : new(true, null);
        }
        catch (Exception error) when (IsRedisFailure(error))
        {
            OpenCircuit(error);
            return new(false, null);
        }
    }

    public async Task<bool> ApplyUpdateAsync(int id, int version, IOutputCacheStore outputCache)
    {
        lock (_sync)
        {
            if (_state != "ready")
            {
                // Abandon any scan that might have sampled SQL before this commit.
                _state = "open";
                _nextProbe = Environment.TickCount64 + ProbeIntervalMilliseconds;
                return false;
            }
        }

        try
        {
            await PublishVersionAsync(id, version, CancellationToken.None);
            using var eviction = new CancellationTokenSource(CommandDeadline);
            await outputCache.EvictByTagAsync(ProductTagPolicy.Tag(id), eviction.Token).AsTask()
                .WaitAsync(CommandDeadline);
            return true;
        }
        catch (Exception error) when (IsRedisFailure(error) || error is OperationCanceledException)
        {
            OpenCircuit(error is OperationCanceledException ? new TimeoutException() : error);
            return false;
        }
    }

    private async Task<bool> TryRecoverAsync()
    {
        lock (_sync)
        {
            if (_state == "ready")
            {
                return true;
            }

            if (_probeInFlight || Environment.TickCount64 < _nextProbe)
            {
                return false;
            }

            _probeInFlight = true;
            _state = "recovering";
        }

        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await _redis.PingAsync().WaitAsync(CommandDeadline, deadline.Token);
            var versions = await sql.ReadVersionsAsync(deadline.Token);
            await SeedAsync(versions, deadline.Token);
            lock (_sync)
            {
                if (_state != "recovering")
                {
                    return false;
                }

                diagnostics.RecordRevalidation();
                _state = "ready";
            }

            return true;
        }
        catch (Exception error) when (IsRedisFailure(error))
        {
            OpenCircuit(error);
            return false;
        }
        catch (Exception error) when (error is SqlUnavailableException or OperationCanceledException)
        {
            OpenCircuit();
            return false;
        }
        finally
        {
            lock (_sync)
            {
                _probeInFlight = false;
            }
        }
    }

    private async Task<int> PublishVersionAsync(int id, int version, CancellationToken cancellationToken)
    {
        var value = await _redis.ScriptEvaluateAsync(AdvanceVersionScript, [VersionKey(id)], [version])
            .WaitAsync(CommandDeadline, cancellationToken);
        return (int)value;
    }

    private void OpenCircuit(Exception? error = null)
    {
        if (error is not null)
        {
            diagnostics.RecordRedisFailure(error);
        }

        lock (_sync)
        {
            _nextProbe = Environment.TickCount64 + ProbeIntervalMilliseconds;
            _state = "open";
        }
    }

    private static bool IsRedisFailure(Exception error) => error is RedisException or TimeoutException;

    private static RedisKey VersionKey(int id) => $"redis-degradation:product:{id}:version";
}

internal sealed record VersionProbe(bool Available, int? Version);
