using Microsoft.VisualStudio.TestTools.UnitTesting;

[assembly: Parallelize(Scope = ExecutionScope.MethodLevel)]

namespace ExpenseReport.Tests;

[TestClass]
public sealed class ReportTests
{
    private static readonly DateOnly SampleDate = new(2026, 11, 30);

    [TestMethod]
    public void CreateReport_GroupsTrimmedCategoriesAndUsesOrdinalOrder()
    {
        Expense[] expenses = [new(SampleDate, "餐飲", 150.25m),
            new(SampleDate, "交通", 35m), new(SampleDate, " 餐飲 ", 50.25m)];
        Report report = new ReportService().CreateReport(expenses);

        Assert.AreEqual(3, report.Count);
        Assert.AreEqual(235.50m, report.Total);
        CollectionAssert.AreEqual(new[] { "交通", "餐飲" }, report.Categories.Select(item => item.Category).ToArray());
        Assert.AreEqual(200.50m, report.Categories[1].Total);
    }

    [TestMethod]
    public void CreateReport_EmptyInputProducesZeroReport()
    {
        Report report = new ReportService().CreateReport([]);
        Assert.AreEqual(0, report.Count);
        Assert.AreEqual(0m, report.Total);
        Assert.IsEmpty(report.Categories);
    }

    [TestMethod]
    public void CreateReport_ZeroAmountIsAllowed()
    {
        Report report = new ReportService().CreateReport([new(SampleDate, "其他", 0m)]);
        Assert.AreEqual(1, report.Count);
        Assert.AreEqual(0m, report.Total);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow(" ")]
    public void CreateReport_BlankCategoryIsRejected(string category) =>
        Assert.ThrowsExactly<ArgumentException>(() =>
            new ReportService().CreateReport([new(SampleDate, category, 1m)]));

    [TestMethod]
    public void CreateReport_NegativeAmountIsRejected() =>
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            new ReportService().CreateReport([new(SampleDate, "餐飲", -1m)]));

    [TestMethod]
    public void CreateReport_MoreThanTwoDecimalPlacesIsRejected() =>
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            new ReportService().CreateReport([new(SampleDate, "餐飲", 1.001m)]));

    [TestMethod]
    public void CreateReport_MissingDateIsRejected() =>
        Assert.ThrowsExactly<ArgumentException>(() =>
            new ReportService().CreateReport([new(default, "餐飲", 1m)]));

    [TestMethod]
    public void CreateReport_CanceledTokenStopsProcessing()
    {
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();
        Assert.ThrowsExactly<OperationCanceledException>(() =>
            new ReportService().CreateReport([], cancellation.Token));
    }
}
