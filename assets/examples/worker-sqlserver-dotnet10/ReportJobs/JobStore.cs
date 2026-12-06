using System.Data;
using Microsoft.Data.SqlClient;

namespace ReportJobs;

public sealed class JobStore(string connectionString)
{
    public static string CreateConnectionString(string server, string password)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(server);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);

        return new SqlConnectionStringBuilder
        {
            DataSource = server,
            InitialCatalog = "ReportLab",
            UserID = "sa",
            Password = password,
            Encrypt = true,
            TrustServerCertificate = true,
            ConnectTimeout = 3,
            ApplicationName = "WorkerSqlServerDemo"
        }.ConnectionString;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        var master = new SqlConnectionStringBuilder(connectionString) { InitialCatalog = "master" };
        await using (var connection = new SqlConnection(master.ConnectionString))
        {
            await connection.OpenAsync(cancellationToken);
            await using var create = new SqlCommand(JobSql.CreateDatabase, connection);
            await create.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var lab = new SqlConnection(connectionString);
        await lab.OpenAsync(cancellationToken);
        await using var initialize = new SqlCommand(JobSql.Initialize, lab);
        await initialize.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<bool> IsReadyAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = new SqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken);
            await using var command = new SqlCommand(JobSql.Ready, connection) { CommandTimeout = 3 };
            return await command.ExecuteScalarAsync(cancellationToken) is true;
        }
        catch (SqlException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    public async Task<Guid> CreateAsync(int workSeconds, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(workSeconds);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(workSeconds, 5);

        var jobId = Guid.NewGuid();
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(JobSql.Create, connection);
        command.Parameters.Add("@jobId", SqlDbType.UniqueIdentifier).Value = jobId;
        command.Parameters.Add("@workSeconds", SqlDbType.Int).Value = workSeconds;
        await command.ExecuteNonQueryAsync(cancellationToken);
        return jobId;
    }

    public async Task<JobDetails?> GetAsync(Guid jobId, CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(JobSql.Get, connection);
        command.Parameters.Add("@jobId", SqlDbType.UniqueIdentifier).Value = jobId;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var status = reader.GetString(0);
        var attempts = reader.GetInt32(1);
        var workerId = reader.IsDBNull(2) ? null : reader.GetString(2);
        var reportCount = reader.GetInt32(3);
        var events = new List<JobEvent>();

        do
        {
            if (!reader.IsDBNull(4))
            {
                events.Add(new JobEvent(reader.GetString(4), reader.GetString(5)));
            }
        }
        while (await reader.ReadAsync(cancellationToken));

        return new JobDetails(jobId, status, attempts, workerId, reportCount, events);
    }

    public async Task<string?> GetReportAsync(Guid jobId, CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(JobSql.GetReport, connection);
        command.Parameters.Add("@jobId", SqlDbType.UniqueIdentifier).Value = jobId;
        return await command.ExecuteScalarAsync(cancellationToken) as string;
    }

    public async Task<ScheduleDetails?> GetLatestScheduleAsync(CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(JobSql.GetLatestSchedule, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var jobId = reader.GetGuid(0);
        var slotUtc = DateTime.SpecifyKind(reader.GetDateTime(1), DateTimeKind.Utc);
        var jobCount = reader.GetInt32(2);
        var reportCount = reader.GetInt32(3);
        var attemptedBy = new List<string>();

        await reader.NextResultAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            attemptedBy.Add(reader.GetString(0));
        }

        return new ScheduleDetails(jobId, slotUtc, attemptedBy, jobCount, reportCount);
    }

    public async Task ScheduleAsync(string workerId, CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(JobSql.Schedule, connection) { CommandTimeout = 5 };
        command.Parameters.Add("@workerId", SqlDbType.Char, 1).Value = workerId;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<JobClaim?> ClaimAsync(string workerId, CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(JobSql.Claim, connection) { CommandTimeout = 5 };
        command.Parameters.Add("@workerId", SqlDbType.Char, 1).Value = workerId;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new JobClaim(reader.GetGuid(0), reader.GetGuid(1), reader.GetInt32(2))
            : null;
    }

    public async Task<bool> PublishAsync(JobClaim claim, string csv, CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(JobSql.Publish, connection) { CommandTimeout = 5 };
        command.Parameters.Add("@jobId", SqlDbType.UniqueIdentifier).Value = claim.JobId;
        command.Parameters.Add("@claimToken", SqlDbType.UniqueIdentifier).Value = claim.ClaimToken;
        command.Parameters.Add("@csv", SqlDbType.NVarChar, -1).Value = csv;
        return await command.ExecuteScalarAsync(cancellationToken) is true;
    }

    public Task<bool> ReleaseAsync(JobClaim claim, CancellationToken cancellationToken) =>
        FinishAttemptAsync(claim, "released", delaySeconds: 0, cancellationToken);

    public Task<bool> FailAttemptAsync(JobClaim claim, CancellationToken cancellationToken) =>
        FinishAttemptAsync(claim, "retry_queued", delaySeconds: 1, cancellationToken);

    private async Task<bool> FinishAttemptAsync(
        JobClaim claim, string eventType, int delaySeconds, CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(JobSql.FinishAttempt, connection) { CommandTimeout = 5 };
        command.Parameters.Add("@jobId", SqlDbType.UniqueIdentifier).Value = claim.JobId;
        command.Parameters.Add("@claimToken", SqlDbType.UniqueIdentifier).Value = claim.ClaimToken;
        command.Parameters.Add("@eventType", SqlDbType.VarChar, 20).Value = eventType;
        command.Parameters.Add("@delaySeconds", SqlDbType.Int).Value = delaySeconds;
        return await command.ExecuteScalarAsync(cancellationToken) is true;
    }
}
