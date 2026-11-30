using System.Globalization;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ExpenseReport.Tests;

[TestClass]
public sealed class CliTests
{
    [TestMethod]
    public async Task ValidInput_WritesReportAndInvariantOutput()
    {
        using TemporaryDirectory directory = new();
        string input = Path.Combine(directory.Path, "expenses.json");
        string destination = Path.Combine(directory.Path, "report.json");
        await File.WriteAllTextAsync(input, """
            [{"date":"2026-11-30","category":"餐飲","amount":150.25},
             {"date":"2026-11-30","category":"交通","amount":35},
             {"date":"2026-11-30","category":"餐飲","amount":50.25}]
            """);
        using StringWriter output = new(CultureInfo.InvariantCulture);
        using StringWriter error = new(CultureInfo.InvariantCulture);
        CultureInfo original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            int exitCode = await Cli.RunAsync([input, destination], output, error);
            Assert.AreEqual(0, exitCode);
            Assert.AreEqual("", error.ToString());
            Assert.AreEqual(string.Join(Environment.NewLine,
                "交通：35.00", "餐飲：200.50", "總計：235.50（3 筆）", ""), output.ToString());
            using JsonDocument document = JsonDocument.Parse(await File.ReadAllTextAsync(destination));
            Assert.AreEqual(235.50m, document.RootElement.GetProperty("total").GetDecimal());
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [TestMethod]
    [DataRow("not json", "JSON 格式錯誤")]
    [DataRow("null", "資料錯誤")]
    [DataRow("[{\"date\":\"2026-11-30\",\"category\":\"餐飲\",\"amount\":-1}]", "資料錯誤")]
    public async Task InvalidInput_DoesNotOverwriteExistingReport(string json, string expectedError)
    {
        using TemporaryDirectory directory = new();
        string input = Path.Combine(directory.Path, "expenses.json");
        string destination = Path.Combine(directory.Path, "report.json");
        await File.WriteAllTextAsync(input, json);
        await File.WriteAllTextAsync(destination, "previous report");
        using StringWriter output = new();
        using StringWriter error = new();

        int exitCode = await Cli.RunAsync([input, destination], output, error);

        Assert.AreEqual(2, exitCode);
        StringAssert.Contains(error.ToString(), expectedError);
        Assert.AreEqual("previous report", await File.ReadAllTextAsync(destination));
        Assert.AreEqual("", output.ToString());
    }

    [TestMethod]
    public async Task MissingFile_ReturnsIoError()
    {
        using TemporaryDirectory directory = new();
        using StringWriter output = new();
        using StringWriter error = new();
        int exitCode = await Cli.RunAsync([Path.Combine(directory.Path, "missing.json"),
            Path.Combine(directory.Path, "report.json")], output, error);
        Assert.AreEqual(1, exitCode);
        StringAssert.Contains(error.ToString(), "檔案存取失敗");
    }

    [TestMethod]
    public async Task SameInputAndOutput_ReturnsErrorWithoutOverwritingInput()
    {
        using TemporaryDirectory directory = new();
        string input = Path.Combine(directory.Path, "expenses.json");
        await File.WriteAllTextAsync(input, "[]");
        using StringWriter output = new();
        using StringWriter error = new();
        Assert.AreEqual(2, await Cli.RunAsync([input, input], output, error));
        Assert.AreEqual("[]", await File.ReadAllTextAsync(input));
    }

    [TestMethod]
    public async Task CanceledToken_ReturnsCancellationCode()
    {
        using StringWriter output = new();
        using StringWriter error = new();
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();
        int exitCode = await Cli.RunAsync(["unused-input.json", "unused-output.json"],
            output, error, cancellation.Token);
        Assert.AreEqual(130, exitCode);
        StringAssert.Contains(error.ToString(), "已取消");
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
            "csharp-guide-" + Guid.NewGuid().ToString("N"));
        public TemporaryDirectory() => Directory.CreateDirectory(Path);
        public void Dispose()
        {
            foreach (string file in Directory.EnumerateFiles(Path)) File.Delete(file);
            Directory.Delete(Path);
        }
    }
}
