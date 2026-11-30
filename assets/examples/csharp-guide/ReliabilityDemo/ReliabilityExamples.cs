using System.Text;

namespace CSharpGuide.ReliabilityDemo;

public static class ReliabilityExamples
{
    public static async Task<string[]> ReadTogetherAsync(CancellationToken cancellationToken = default)
    {
        Task<string> first = ReadPartAsync("first", 10, cancellationToken);
        Task<string> second = ReadPartAsync("second", 20, cancellationToken);
        return await Task.WhenAll(first, second);
    }

    private static async Task<string> ReadPartAsync(string name, int delayMilliseconds,
        CancellationToken cancellationToken)
    {
        // Simulate an I/O wait without occupying a worker thread.
        await Task.Delay(delayMilliseconds, cancellationToken);
        return name;
    }

    public static async Task WaitUntilTimeoutAsync(TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        if (timeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(timeout));

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        // This demonstration completes only through cancellation or timeout.
        await Task.Delay(Timeout.InfiniteTimeSpan, deadline.Token);
    }

    public static (int Count, int Before, int After) ObserveClear()
    {
        var numbers = new List<int>(capacity: 4) { 1, 2, 3 };
        int before = numbers.Capacity;
        numbers.Clear();
        return (numbers.Count, before, numbers.Capacity);
    }

    public static async Task RunChecksAsync()
    {
        string[] parts = await ReadTogetherAsync();
        Require(parts.SequenceEqual(new[] { "first", "second" }), "WhenAll result order");
        Console.WriteLine($"WhenAll: {string.Join(", ", parts)}");

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await ExpectCancellationAsync(() => ReadTogetherAsync(cancelled.Token));
        await ExpectCancellationAsync(() => WaitUntilTimeoutAsync(TimeSpan.FromMilliseconds(10)));
        Console.WriteLine("Cancellation and timeout: passed.");

        OwnedTextReader reader;
        using (reader = new OwnedTextReader("owned text"))
        {
            Require(reader.ReadToEnd() == "owned text", "Owned reader content");
        }

        bool disposed = false;
        try { reader.ReadToEnd(); }
        catch (ObjectDisposedException) { disposed = true; }
        Require(disposed, "using disposes the owned reader");

        var clear = ObserveClear();
        Require(clear.Count == 0 && clear.Before == clear.After, "Clear preserves capacity");
        Console.WriteLine($"List.Clear: Count={clear.Count}, Capacity {clear.Before} -> {clear.After}.");
        Console.WriteLine("Dispose ownership: passed.");
    }

    private static async Task ExpectCancellationAsync(Func<Task> operation)
    {
        try { await operation(); }
        catch (OperationCanceledException) { return; }
        throw new InvalidOperationException("Expected cancellation was not observed.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}

public sealed class OwnedTextReader : IDisposable
{
    private readonly StreamReader _reader;

    public OwnedTextReader(string text)
    {
        // StreamReader owns the MemoryStream and will dispose it as well.
        _reader = new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes(text)));
    }

    public string ReadToEnd() => _reader.ReadToEnd();

    public void Dispose() => _reader.Dispose();
}
