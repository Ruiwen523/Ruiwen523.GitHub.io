using System.Collections.Concurrent;

internal sealed class LabGates
{
    public const string AfterSnapshot = "after-snapshot";
    public const string BeforeSource = "before-source";
    private static readonly object RequestGatesKey = new();
    private readonly ConcurrentDictionary<(string Point, int Id), Gate> _gates = new();

    public static bool IsKnown(string point) => point is AfterSnapshot or BeforeSource;

    public GateStatus Arm(string point, int id)
        => _gates.AddOrUpdate((point, id), _ => new(), (_, current) => current.IsOpen ? current : new())
            .Read();

    public GateStatus Read(string point, int id)
        => _gates.TryGetValue((point, id), out var gate) ? gate.Read() : new(0, 0);

    public GateStatus? Release(string point, int id)
    {
        if (!_gates.TryGetValue((point, id), out var gate))
        {
            return null;
        }

        gate.Release();
        return gate.Read();
    }

    public async Task PauseAsync(string point, int id, HttpContext context, CancellationToken cancellationToken)
    {
        if (!_gates.TryGetValue((point, id), out var gate) || !gate.TryEnter())
        {
            return;
        }

        if (!context.Items.TryGetValue(RequestGatesKey, out var item) || item is not List<Gate> entered)
        {
            entered = [];
            context.Items[RequestGatesKey] = entered;
        }

        entered.Add(gate);
        await gate.WaitAsync(cancellationToken);
    }

    public static void MarkResponseCompleted(HttpContext context)
    {
        if (context.Items.TryGetValue(RequestGatesKey, out var item) && item is List<Gate> entered)
        {
            foreach (var gate in entered)
            {
                gate.MarkCompleted();
            }
        }
    }

    private sealed class Gate
    {
        private readonly object _sync = new();
        private readonly TaskCompletionSource<bool> _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _reached;
        private int _completed;

        public bool IsOpen => !_release.Task.IsCompleted;

        public bool TryEnter()
        {
            lock (_sync)
            {
                if (!IsOpen)
                {
                    return false;
                }

                Interlocked.Increment(ref _reached);
                return true;
            }
        }

        public void Release()
        {
            lock (_sync)
            {
                _release.TrySetResult(true);
            }
        }

        public async Task WaitAsync(CancellationToken cancellationToken)
        {
            try
            {
                if (await _release.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken))
                {
                    return;
                }
            }
            catch (TimeoutException)
            {
                lock (_sync)
                {
                    _release.TrySetResult(false);
                }
            }

            throw new TimeoutException("The lab gate expired.");
        }

        public void MarkCompleted() => Interlocked.Increment(ref _completed);

        public GateStatus Read() => new(Volatile.Read(ref _reached), Volatile.Read(ref _completed));
    }
}

internal sealed record GateStatus(int Reached, int Completed);
