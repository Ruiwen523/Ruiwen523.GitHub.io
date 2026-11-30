using System.Globalization;
using System.Text.Json;

namespace ExpenseReport;

public static class Cli
{
    public static async Task<int> RunAsync(
        string[] args, TextWriter output, TextWriter error,
        CancellationToken cancellationToken = default, IExpenseStore? store = null)
    {
        if (args.Length != 2)
        {
            await error.WriteLineAsync("用法：ExpenseReport <輸入.json> <報表.json>");
            return 2;
        }

        try
        {
            StringComparison pathComparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (string.Equals(Path.GetFullPath(args[0]), Path.GetFullPath(args[1]), pathComparison))
                throw new ArgumentException("輸入與輸出路徑不可相同。");
            store ??= new JsonExpenseStore();
            IReadOnlyList<Expense> expenses = await store.ReadAsync(args[0], cancellationToken);
            Report report = new ReportService().CreateReport(expenses, cancellationToken);
            await store.WriteAsync(args[1], report, cancellationToken);
            foreach (CategoryTotal category in report.Categories)
                await output.WriteLineAsync($"{category.Category}：{category.Total.ToString("F2", CultureInfo.InvariantCulture)}");
            await output.WriteLineAsync($"總計：{report.Total.ToString("F2", CultureInfo.InvariantCulture)}（{report.Count} 筆）");
            return 0;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await error.WriteLineAsync("已取消，報表未完成。");
            return 130;
        }
        catch (JsonException exception)
        {
            await error.WriteLineAsync($"JSON 格式錯誤：{exception.Message}");
            return 2;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or OverflowException)
        {
            await error.WriteLineAsync($"資料錯誤：{exception.Message}");
            return 2;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            await error.WriteLineAsync($"檔案存取失敗：{exception.Message}");
            return 1;
        }
    }
}
