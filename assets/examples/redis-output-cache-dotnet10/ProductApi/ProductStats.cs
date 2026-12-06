internal sealed class ProductStats(string node)
{
    private long _received;
    private long _endpointRuns;
    private long _sourceReads;

    public void RecordReceived() => Interlocked.Increment(ref _received);

    public void RecordEndpointRun() => Interlocked.Increment(ref _endpointRuns);

    public void RecordSourceRead() => Interlocked.Increment(ref _sourceReads);

    public ProductStatsSnapshot Read()
        => new(node, Interlocked.Read(ref _received), Interlocked.Read(ref _endpointRuns), Interlocked.Read(ref _sourceReads));
}

internal sealed record ProductStatsSnapshot(string Node, long Received, long EndpointRuns, long SourceReads);
