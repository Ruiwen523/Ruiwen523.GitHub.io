using System.Text;
using ReportJobs;

if (args is ["--healthcheck"])
{
    using var probe = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
    try
    {
        using var response = await probe.GetAsync("http://127.0.0.1:8080/healthz");
        return response.IsSuccessStatusCode ? 0 : 1;
    }
    catch (Exception error) when (error is HttpRequestException or TaskCanceledException)
    {
        return 1;
    }
}

var builder = WebApplication.CreateBuilder(args);
string server = builder.Configuration["Database:Server"] ?? "sqlserver,1433";
string password = builder.Configuration["Database:Password"]
    ?? throw new InvalidOperationException("Set Database__Password through the Compose configuration.");
string connectionString = JobStore.CreateConnectionString(server, password);
builder.Services.AddScoped(_ => new JobStore(connectionString));

var app = builder.Build();
await using (var scope = app.Services.CreateAsyncScope())
{
    using var startup = new CancellationTokenSource(TimeSpan.FromSeconds(45));
    await scope.ServiceProvider.GetRequiredService<JobStore>().InitializeAsync(startup.Token);
}

app.MapGet("/healthz", async (JobStore jobs, CancellationToken token) =>
    await jobs.IsReadyAsync(token)
        ? Results.Ok(new { status = "healthy" })
        : Results.Json(new { status = "unavailable" }, statusCode: StatusCodes.Status503ServiceUnavailable));

app.MapPost("/reports", async (ReportRequest request, JobStore jobs, CancellationToken token) =>
{
    if (request.WorkSeconds is < 0 or > 5)
    {
        return Results.BadRequest(new { code = "work_seconds_out_of_range" });
    }

    Guid jobId = await jobs.CreateAsync(request.WorkSeconds, token);
    return Results.Accepted($"/reports/{jobId:D}", new { jobId });
});

app.MapGet("/reports/{jobId:guid}", async (Guid jobId, JobStore jobs, CancellationToken token) =>
    await jobs.GetAsync(jobId, token) is { } job
        ? Results.Ok(job)
        : Results.NotFound(new { code = "job_not_found" }));

app.MapGet("/reports/{jobId:guid}/download", async (Guid jobId, JobStore jobs, CancellationToken token) =>
    await jobs.GetReportAsync(jobId, token) is { } csv
        ? Results.File(Encoding.UTF8.GetBytes(csv), "text/csv; charset=utf-8", $"report-{jobId:D}.csv")
        : Results.NotFound(new { code = "report_not_ready" }));

app.MapGet("/lab/schedule/latest", async (JobStore jobs, CancellationToken token) =>
    await jobs.GetLatestScheduleAsync(token) is { } schedule
        ? Results.Ok(schedule)
        : Results.NotFound(new { code = "schedule_not_ready" }));

await app.RunAsync();
return 0;

internal sealed record ReportRequest(int WorkSeconds = 1);
