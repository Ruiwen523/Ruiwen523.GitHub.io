namespace ReportJobs;

internal static class JobSql
{
    internal const string CreateDatabase = """
        IF DB_ID(N'ReportLab') IS NULL
            EXEC(N'CREATE DATABASE [ReportLab]');
        """;

    internal const string Initialize = """
        SET XACT_ABORT ON;

        IF EXISTS (
            SELECT 1 FROM sys.databases
            WHERE database_id = DB_ID() AND is_read_committed_snapshot_on = 1
        )
            THROW 51000, 'The ReportLab demo expects READ_COMMITTED_SNAPSHOT OFF.', 1;

        BEGIN TRANSACTION;

        IF OBJECT_ID(N'dbo.ReportJobs', N'U') IS NULL
        BEGIN
            CREATE TABLE dbo.ReportJobs (
                JobId uniqueidentifier NOT NULL PRIMARY KEY,
                Status varchar(9) NOT NULL CHECK (Status IN ('Queued', 'Running', 'Succeeded', 'Failed')),
                WorkSeconds int NOT NULL CHECK (WorkSeconds BETWEEN 0 AND 5),
                Attempts int NOT NULL DEFAULT (0) CHECK (Attempts BETWEEN 0 AND 3),
                WorkerId char(1) NULL,
                ClaimToken uniqueidentifier NULL,
                LeaseUntilUtc datetime2(3) NULL,
                CreatedAtUtc datetime2(3) NOT NULL DEFAULT (SYSUTCDATETIME()),
                AvailableAtUtc datetime2(3) NOT NULL DEFAULT (SYSUTCDATETIME()),
                ScheduleKey varchar(32) NULL,
                ScheduledSlotUtc datetime2(0) NULL
            );

            CREATE UNIQUE INDEX UX_ReportJobs_ScheduleSlot
                ON dbo.ReportJobs (ScheduleKey, ScheduledSlotUtc)
                WHERE ScheduledSlotUtc IS NOT NULL;

            CREATE TABLE dbo.ReportResults (
                JobId uniqueidentifier NOT NULL PRIMARY KEY REFERENCES dbo.ReportJobs (JobId),
                Csv nvarchar(max) NOT NULL
            );

            CREATE TABLE dbo.ReportEvents (
                EventId bigint IDENTITY NOT NULL PRIMARY KEY,
                JobId uniqueidentifier NOT NULL REFERENCES dbo.ReportJobs (JobId),
                EventType varchar(20) NOT NULL,
                WorkerId char(1) NOT NULL
            );

            CREATE TABLE dbo.ReportScheduleAttempts (
                JobId uniqueidentifier NOT NULL REFERENCES dbo.ReportJobs (JobId),
                WorkerId char(1) NOT NULL,
                PRIMARY KEY (JobId, WorkerId)
            );
        END;

        COMMIT TRANSACTION;
        """;

    internal const string Ready = """
        SELECT CAST(CASE WHEN OBJECT_ID(N'dbo.ReportJobs', N'U') IS NOT NULL THEN 1 ELSE 0 END AS bit);
        """;

    internal const string Create = """
        INSERT dbo.ReportJobs (JobId, Status, WorkSeconds)
        VALUES (@jobId, 'Queued', @workSeconds);
        """;

    internal const string Get = """
        SELECT job.Status, job.Attempts, job.WorkerId,
            CASE WHEN result.JobId IS NULL THEN 0 ELSE 1 END AS ReportCount,
            activity.EventType, activity.WorkerId
        FROM dbo.ReportJobs AS job WITH (HOLDLOCK)
        LEFT JOIN dbo.ReportResults AS result ON result.JobId = job.JobId
        LEFT JOIN dbo.ReportEvents AS activity ON activity.JobId = job.JobId
        WHERE job.JobId = @jobId
        ORDER BY activity.EventId;
        """;

    internal const string GetReport = """
        SELECT Csv FROM dbo.ReportResults WHERE JobId = @jobId;
        """;

    internal const string GetLatestSchedule = """
        SET NOCOUNT ON;

        DECLARE @jobId uniqueidentifier;
        SELECT TOP (1) @jobId = job.JobId
        FROM dbo.ReportJobs AS job
        WHERE job.ScheduleKey = 'demo-report' AND job.ScheduledSlotUtc IS NOT NULL
            AND EXISTS (SELECT 1 FROM dbo.ReportScheduleAttempts WHERE JobId = job.JobId AND WorkerId = 'A')
            AND EXISTS (SELECT 1 FROM dbo.ReportScheduleAttempts WHERE JobId = job.JobId AND WorkerId = 'B')
        ORDER BY job.ScheduledSlotUtc DESC;

        SELECT job.JobId, job.ScheduledSlotUtc,
            (SELECT COUNT(*) FROM dbo.ReportJobs AS sameSlot
             WHERE sameSlot.ScheduleKey = job.ScheduleKey AND sameSlot.ScheduledSlotUtc = job.ScheduledSlotUtc) AS JobCount,
            (SELECT COUNT(*) FROM dbo.ReportResults AS result WHERE result.JobId = job.JobId) AS ReportCount
        FROM dbo.ReportJobs AS job
        WHERE job.JobId = @jobId;

        SELECT WorkerId FROM dbo.ReportScheduleAttempts WHERE JobId = @jobId ORDER BY WorkerId;
        """;

    internal const string Schedule = """
        SET XACT_ABORT ON;
        BEGIN TRANSACTION;

        DECLARE @slot datetime2(0) = DATE_BUCKET(second, 20, SYSUTCDATETIME());
        DECLARE @jobId uniqueidentifier;

        SELECT @jobId = JobId
        FROM dbo.ReportJobs WITH (UPDLOCK, HOLDLOCK)
        WHERE ScheduleKey = 'demo-report' AND ScheduledSlotUtc = @slot;

        IF @jobId IS NULL
        BEGIN
            SET @jobId = NEWID();
            INSERT dbo.ReportJobs (JobId, Status, WorkSeconds, ScheduleKey, ScheduledSlotUtc)
            VALUES (@jobId, 'Queued', 0, 'demo-report', @slot);
        END;

        IF NOT EXISTS (SELECT 1 FROM dbo.ReportScheduleAttempts WHERE JobId = @jobId AND WorkerId = @workerId)
            INSERT dbo.ReportScheduleAttempts (JobId, WorkerId) VALUES (@jobId, @workerId);

        COMMIT TRANSACTION;
        """;

    internal const string Claim = """
        SET NOCOUNT ON;
        SET XACT_ABORT ON;
        SET TRANSACTION ISOLATION LEVEL READ COMMITTED;
        BEGIN TRANSACTION;

        DECLARE @now datetime2(3) = SYSUTCDATETIME();
        DECLARE @expired TABLE (JobId uniqueidentifier, WorkerId char(1));

        UPDATE dbo.ReportJobs WITH (READPAST, ROWLOCK)
        SET Status = 'Failed', ClaimToken = NULL, LeaseUntilUtc = NULL
        OUTPUT inserted.JobId, deleted.WorkerId INTO @expired
        WHERE Status = 'Running' AND Attempts >= 3 AND LeaseUntilUtc <= @now;

        INSERT dbo.ReportEvents (JobId, EventType, WorkerId)
        SELECT JobId, 'failed', WorkerId FROM @expired;

        DECLARE @claimed TABLE (
            JobId uniqueidentifier, ClaimToken uniqueidentifier, WorkSeconds int, PriorStatus varchar(9)
        );

        ;WITH candidate AS (
            SELECT TOP (1) *
            FROM dbo.ReportJobs WITH (UPDLOCK, READPAST, ROWLOCK)
            WHERE Attempts < 3 AND (
                (Status = 'Queued' AND AvailableAtUtc <= @now)
                OR (Status = 'Running' AND LeaseUntilUtc <= @now)
            )
            ORDER BY CreatedAtUtc, JobId
        )
        UPDATE candidate
        SET Status = 'Running', Attempts = Attempts + 1, WorkerId = @workerId,
            ClaimToken = NEWID(), LeaseUntilUtc = DATEADD(second, 10, SYSUTCDATETIME())
        OUTPUT inserted.JobId, inserted.ClaimToken, inserted.WorkSeconds, deleted.Status INTO @claimed;

        INSERT dbo.ReportEvents (JobId, EventType, WorkerId)
        SELECT JobId, CASE WHEN PriorStatus = 'Running' THEN 'reclaimed' ELSE 'claimed' END, @workerId
        FROM @claimed;

        COMMIT TRANSACTION;

        SELECT JobId, ClaimToken, WorkSeconds FROM @claimed;
        """;

    internal const string Publish = """
        SET NOCOUNT ON;
        SET XACT_ABORT ON;
        BEGIN TRANSACTION;

        UPDATE dbo.ReportJobs
        SET Status = 'Succeeded', ClaimToken = NULL, LeaseUntilUtc = NULL
        WHERE JobId = @jobId AND Status = 'Running' AND ClaimToken = @claimToken
            AND LeaseUntilUtc > SYSUTCDATETIME();

        IF @@ROWCOUNT = 0
        BEGIN
            COMMIT TRANSACTION;
            SELECT CAST(0 AS bit);
            RETURN;
        END;

        INSERT dbo.ReportResults (JobId, Csv) VALUES (@jobId, @csv);
        INSERT dbo.ReportEvents (JobId, EventType, WorkerId)
        SELECT JobId, 'published', WorkerId FROM dbo.ReportJobs WHERE JobId = @jobId;

        COMMIT TRANSACTION;
        SELECT CAST(1 AS bit);
        """;

    internal const string FinishAttempt = """
        SET NOCOUNT ON;
        SET XACT_ABORT ON;
        BEGIN TRANSACTION;

        UPDATE dbo.ReportJobs
        SET Status = CASE WHEN Attempts >= 3 THEN 'Failed' ELSE 'Queued' END,
            AvailableAtUtc = DATEADD(second, @delaySeconds, SYSUTCDATETIME()),
            ClaimToken = NULL, LeaseUntilUtc = NULL
        WHERE JobId = @jobId AND Status = 'Running' AND ClaimToken = @claimToken
            AND LeaseUntilUtc > SYSUTCDATETIME();

        IF @@ROWCOUNT = 0
        BEGIN
            COMMIT TRANSACTION;
            SELECT CAST(0 AS bit);
            RETURN;
        END;

        INSERT dbo.ReportEvents (JobId, EventType, WorkerId)
        SELECT JobId, CASE WHEN Status = 'Failed' THEN 'failed' ELSE @eventType END, WorkerId
        FROM dbo.ReportJobs WHERE JobId = @jobId;

        COMMIT TRANSACTION;
        SELECT CAST(1 AS bit);
        """;
}
