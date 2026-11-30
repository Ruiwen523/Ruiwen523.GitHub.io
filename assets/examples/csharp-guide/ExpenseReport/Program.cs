using ExpenseReport;

using CancellationTokenSource cancellation = new();
Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    cancellation.Cancel();
};
return await Cli.RunAsync(args, Console.Out, Console.Error, cancellation.Token);
