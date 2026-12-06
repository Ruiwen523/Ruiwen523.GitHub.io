internal sealed class LabStats(string node, string mode)
{
    private long _received;
    private long _endpointRuns;
    private long _sourceReads;
    private long _versionReads;
    private long _leaseWaits;

    public void RecordReceived() => Interlocked.Increment(ref _received);
    public void RecordEndpointRun() => Interlocked.Increment(ref _endpointRuns);
    public void RecordSourceRead() => Interlocked.Increment(ref _sourceReads);
    public void RecordVersionRead() => Interlocked.Increment(ref _versionReads);
    public void RecordLeaseWait() => Interlocked.Increment(ref _leaseWaits);

    public object Read() => new
    {
        node,
        mode,
        received = Interlocked.Read(ref _received),
        endpointRuns = Interlocked.Read(ref _endpointRuns),
        sourceReads = Interlocked.Read(ref _sourceReads),
        versionReads = Interlocked.Read(ref _versionReads),
        leaseWaits = Interlocked.Read(ref _leaseWaits)
    };
}
