using Microsoft.Data.SqlClient;
using ReportJobs;

namespace ReportWorker;

internal sealed record WorkerIdentity(string Id);

internal sealed class ReportWorkerService(
    IServiceScopeFactory scopeFactory,
    WorkerIdentity identity,
    ILogger<ReportWorkerService> logger) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);
    private const string SampleReport = "department,total\nEngineering,12\nSales,7\n";

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(PollJobsAsync(stoppingToken), ScheduleJobsAsync(stoppingToken));

    private async Task PollJobsAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(PollInterval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var store = scope.ServiceProvider.GetRequiredService<JobStore>();
                var claim = await store.ClaimAsync(identity.Id, stoppingToken);
                if (claim is not null)
                {
                    await ProcessJobAsync(store, claim, stoppingToken);
                }
            }
            catch (SqlException exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Worker {WorkerId} could not poll SQL Server. Error {SqlError}.",
                    identity.Id, exception.Number);
            }
        }
    }

    private async Task ScheduleJobsAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(PollInterval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var store = scope.ServiceProvider.GetRequiredService<JobStore>();
                await store.ScheduleAsync(identity.Id, stoppingToken);
            }
            catch (SqlException exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Worker {WorkerId} could not schedule through SQL Server. Error {SqlError}.",
                    identity.Id, exception.Number);
            }
        }
    }

    private async Task ProcessJobAsync(JobStore store, JobClaim claim, CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(claim.WorkSeconds), stoppingToken);
            var published = await store.PublishAsync(claim, SampleReport, stoppingToken);
            if (!published)
            {
                logger.LogInformation("Worker {WorkerId} no longer owns job {JobId}.", identity.Id, claim.JobId);
            }
        }
        catch (Exception exception) when (
            stoppingToken.IsCancellationRequested && (exception is OperationCanceledException or SqlException))
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try
            {
                await store.ReleaseAsync(claim, cleanup.Token);
            }
            catch (Exception cleanupError) when (cleanupError is OperationCanceledException or SqlException)
            {
                logger.LogWarning("Worker {WorkerId} could not release job {JobId}. Its lease can expire.",
                    identity.Id, claim.JobId);
            }

            stoppingToken.ThrowIfCancellationRequested();
        }
        catch (SqlException exception)
        {
            logger.LogWarning("Worker {WorkerId} could not publish job {JobId}. Error {SqlError}.",
                identity.Id, claim.JobId, exception.Number);
            await store.FailAttemptAsync(claim, stoppingToken);
        }
    }
}
