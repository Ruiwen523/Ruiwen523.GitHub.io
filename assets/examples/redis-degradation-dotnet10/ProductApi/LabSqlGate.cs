internal sealed class LabSqlGate
{
    private readonly object _sync = new();
    private TaskCompletionSource? _release;
    private int _reached;

    public object Arm()
    {
        lock (_sync)
        {
            if (_release is null || _release.Task.IsCompleted)
            {
                _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
                _reached = 0;
            }

            return new { reached = _reached };
        }
    }

    public object Read()
    {
        lock (_sync)
        {
            return new { reached = _reached };
        }
    }

    public object Release()
    {
        lock (_sync)
        {
            _release?.TrySetResult();
            return new { reached = _reached };
        }
    }

    public async Task WaitAsync()
    {
        TaskCompletionSource release;
        lock (_sync)
        {
            if (_release is null || _release.Task.IsCompleted)
            {
                return;
            }

            _reached++;
            release = _release;
        }

        try
        {
            await release.Task.WaitAsync(TimeSpan.FromSeconds(20));
        }
        catch (TimeoutException)
        {
            release.TrySetCanceled();
            throw;
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException("The demonstration SQL gate expired.");
        }
    }
}
