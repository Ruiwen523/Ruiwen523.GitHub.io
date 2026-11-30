namespace ExpenseReport;

public sealed record Expense(DateOnly Date, string Category, decimal Amount);
public sealed record CategoryTotal(string Category, decimal Total);
public sealed record Report(int Count, decimal Total, IReadOnlyList<CategoryTotal> Categories);

public sealed class ReportService
{
    public Report CreateReport(IEnumerable<Expense> expenses, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(expenses);
        cancellationToken.ThrowIfCancellationRequested();
        Expense[] items = expenses.ToArray();

        foreach (Expense expense in items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // JSON can still contain null or missing fields despite C# annotations.
            ArgumentNullException.ThrowIfNull(expense);
            ArgumentException.ThrowIfNullOrWhiteSpace(expense.Category);
            if (expense.Date == default)
                throw new ArgumentException("每筆支出都必須包含有效日期。", nameof(expenses));
            if (expense.Amount < 0 || decimal.Round(expense.Amount, 2) != expense.Amount)
                throw new ArgumentOutOfRangeException(nameof(expenses), "金額須為非負數，且最多兩位小數。");
        }

        CategoryTotal[] categories = items
            .GroupBy(expense => expense.Category.Trim(), StringComparer.Ordinal)
            .Select(group => new CategoryTotal(group.Key, group.Sum(expense => expense.Amount)))
            .OrderBy(category => category.Category, StringComparer.Ordinal)
            .ToArray();

        return new Report(items.Length, items.Sum(expense => expense.Amount), categories);
    }
}
