internal sealed class LabDiagnostics(string node)
{
    private long _redisTimeouts;
    private long _redisErrors;
    private long _staleHits;
    private long _fallbackReads;
    private long _rejected;
    private long _sourceReads;
    private long _endpointRuns;
    private long _revalidations;
    private int _activeSql;
    private int _peakSql;

    public void RecordRedisFailure(Exception error)
    {
        if (error is TimeoutException)
        {
            Interlocked.Increment(ref _redisTimeouts);
        }
        else
        {
            Interlocked.Increment(ref _redisErrors);
        }
    }

    public void RecordStaleHit() => Interlocked.Increment(ref _staleHits);
    public void RecordFallbackRead() => Interlocked.Increment(ref _fallbackReads);
    public void RecordRejected() => Interlocked.Increment(ref _rejected);
    public void RecordSourceRead() => Interlocked.Increment(ref _sourceReads);
    public void RecordEndpointRun() => Interlocked.Increment(ref _endpointRuns);
    public void RecordRevalidation() => Interlocked.Increment(ref _revalidations);

    public void EnterSql()
    {
        var active = Interlocked.Increment(ref _activeSql);
        var peak = Volatile.Read(ref _peakSql);
        while (active > peak)
        {
            var observed = Interlocked.CompareExchange(ref _peakSql, active, peak);
            if (observed == peak)
            {
                break;
            }

            peak = observed;
        }
    }

    public void ExitSql() => Interlocked.Decrement(ref _activeSql);

    public object Read(string redisState) => new
    {
        node,
        redisState,
        redisTimeouts = Interlocked.Read(ref _redisTimeouts),
        redisErrors = Interlocked.Read(ref _redisErrors),
        staleHits = Interlocked.Read(ref _staleHits),
        fallbackReads = Interlocked.Read(ref _fallbackReads),
        rejected = Interlocked.Read(ref _rejected),
        activeSql = Volatile.Read(ref _activeSql),
        peakSql = Volatile.Read(ref _peakSql),
        sourceReads = Interlocked.Read(ref _sourceReads),
        endpointRuns = Interlocked.Read(ref _endpointRuns),
        revalidations = Interlocked.Read(ref _revalidations)
    };
}
