using System.Text.Json;

namespace ExpenseReport;

public interface IExpenseStore
{
    Task<IReadOnlyList<Expense>> ReadAsync(string path, CancellationToken cancellationToken);
    Task WriteAsync(string path, Report report, CancellationToken cancellationToken);
}

public sealed class JsonExpenseStore : IExpenseStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    public async Task<IReadOnlyList<Expense>> ReadAsync(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await using FileStream stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<List<Expense>>(stream, Options, cancellationToken)
            ?? throw new InvalidDataException("輸入必須是 JSON 陣列，空清單請使用 []。");
    }

    public async Task WriteAsync(string path, Report report, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (FileStream stream = File.Create(temporaryPath))
            {
                await JsonSerializer.SerializeAsync(stream, report, Options, cancellationToken);
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }
}
