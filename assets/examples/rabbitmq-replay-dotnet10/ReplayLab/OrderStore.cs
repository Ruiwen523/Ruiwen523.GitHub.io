using System.Data;
using Microsoft.Data.SqlClient;

namespace ReplayLab;

public sealed class OrderStore(string connectionString)
{
    private const string ConsumerName = "notification";
    private static readonly string[] Scenarios = ["normal", "missing-template", "publisher-gap", "consumer-gap"];

    // Local lab only: sa and a trusted development-server certificate are not production defaults.
    public static string CreateConnectionString(string server, string password)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(server);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        return new SqlConnectionStringBuilder
        {
            DataSource = server,
            InitialCatalog = "ReplayLab",
            UserID = "sa",
            Password = password,
            Encrypt = SqlConnectionEncryptOption.Mandatory,
            TrustServerCertificate = true,
            ConnectTimeout = 3,
            ApplicationName = "RabbitMqReplayLab"
        }.ConnectionString;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        var masterSettings = new SqlConnectionStringBuilder(connectionString) { InitialCatalog = "master" };
        await using (var master = new SqlConnection(masterSettings.ConnectionString))
        {
            await master.OpenAsync(cancellationToken);
            await using var create = Command(master, "IF DB_ID(N'ReplayLab') IS NULL CREATE DATABASE [ReplayLab];");
            await create.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var connection = await OpenAsync(cancellationToken);
        await using var schema = Command(connection, Schema);
        await schema.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<bool> IsReadyAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = await OpenAsync(cancellationToken);
            await using var command = Command(connection, """
                SELECT CASE WHEN
                    (SELECT is_read_committed_snapshot_on FROM sys.databases WHERE database_id = DB_ID()) = 0
                    AND OBJECT_ID(N'dbo.Orders', N'U') IS NOT NULL
                    AND OBJECT_ID(N'dbo.Dispatches', N'U') IS NOT NULL
                    AND OBJECT_ID(N'dbo.ConsumerReceipts', N'U') IS NOT NULL
                    AND OBJECT_ID(N'dbo.Notifications', N'U') IS NOT NULL
                    AND OBJECT_ID(N'dbo.ArchivedEvents', N'U') IS NOT NULL
                    AND OBJECT_ID(N'dbo.FaultGates', N'U') IS NOT NULL
                    THEN CAST(1 AS bit) ELSE CAST(0 AS bit) END;
                """);
            command.CommandTimeout = 3;
            return (bool)(await command.ExecuteScalarAsync(cancellationToken) ?? false);
        }
        catch (SqlException) { return false; }
    }

    public async Task<CreateOrderResult> CreateAsync(string key, string scenario, CancellationToken cancellationToken)
    {
        ValidateKey(key);
        ValidateScenario(scenario);
        await using var connection = await OpenAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);

        // The unique BIN2 key is case-sensitive. HOLDLOCK also protects a missing key until commit.
        await using (var existing = Command(connection, """
            SELECT OrderId, EventId, Scenario FROM dbo.Orders WITH (UPDLOCK, HOLDLOCK)
            WHERE IdempotencyKey = @key;
            """, transaction))
        {
            Add(existing, "@key", SqlDbType.NVarChar, key, 200);
            await using var reader = await existing.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                var result = new CreateOrderResult(reader.GetGuid(0), reader.GetGuid(1), false,
                    string.Equals(reader.GetString(2), scenario, StringComparison.Ordinal));
                await reader.DisposeAsync();
                await transaction.CommitAsync(cancellationToken);
                return result;
            }
        }

        Guid orderId = Guid.NewGuid(), eventId = Guid.NewGuid();
        await using (var insert = Command(connection, """
            INSERT dbo.Orders(OrderId, EventId, IdempotencyKey, Scenario, TemplateReady)
            VALUES (@orderId, @eventId, @key, @scenario, @ready);
            INSERT dbo.Dispatches(DispatchId, OrderId, EventId, [Round], Scenario)
            VALUES (@dispatchId, @orderId, @eventId, 0, @scenario);
            """, transaction))
        {
            Add(insert, "@orderId", SqlDbType.UniqueIdentifier, orderId);
            Add(insert, "@eventId", SqlDbType.UniqueIdentifier, eventId);
            Add(insert, "@dispatchId", SqlDbType.UniqueIdentifier, Guid.NewGuid());
            Add(insert, "@key", SqlDbType.NVarChar, key, 200);
            Add(insert, "@scenario", SqlDbType.VarChar, scenario, 32);
            Add(insert, "@ready", SqlDbType.Bit, scenario != "missing-template");
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        return new CreateOrderResult(orderId, eventId, true, true);
    }

    public async Task<OrderSnapshot?> GetAsync(Guid orderId, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = Command(connection, """
            SELECT o.OrderId, o.EventId, o.TemplateReady, initial.Status,
                (SELECT COALESCE(SUM(d.PublishClaims), 0) FROM dbo.Dispatches d WHERE d.EventId = o.EventId),
                initial.LastPublisher, o.Deliveries, o.LastConsumer,
                (SELECT COUNT_BIG(*) FROM dbo.Notifications n WHERE n.EventId = o.EventId),
                (SELECT COUNT_BIG(*) FROM dbo.ArchivedEvents a WHERE a.EventId = o.EventId),
                (SELECT TOP (1) a.BrokerReason FROM dbo.ArchivedEvents a WHERE a.EventId = o.EventId ORDER BY a.[Round] DESC),
                (SELECT COUNT_BIG(*) FROM dbo.Dispatches d WHERE d.EventId = o.EventId AND d.SourceRound IS NOT NULL),
                (SELECT TOP (1) d.Status FROM dbo.Dispatches d WHERE d.EventId = o.EventId AND d.SourceRound IS NOT NULL ORDER BY d.[Round] DESC),
                (SELECT f.WorkerId FROM dbo.FaultGates f WHERE f.EventId = o.EventId AND f.Stage = 'publisher'),
                (SELECT f.WorkerId FROM dbo.FaultGates f WHERE f.EventId = o.EventId AND f.Stage = 'consumer')
            FROM dbo.Orders o
            JOIN dbo.Dispatches initial ON initial.EventId = o.EventId AND initial.[Round] = 0
            WHERE o.OrderId = @orderId;
            """);
        Add(command, "@orderId", SqlDbType.UniqueIdentifier, orderId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;
        return new OrderSnapshot(reader.GetGuid(0), reader.GetGuid(1), reader.GetBoolean(2), reader.GetString(3),
            reader.GetInt64(4), NullableString(reader, 5), reader.GetInt64(6), NullableString(reader, 7),
            reader.GetInt64(8), reader.GetInt64(9), NullableString(reader, 10), reader.GetInt64(11),
            NullableString(reader, 12), NullableString(reader, 13), NullableString(reader, 14));
    }

    public async Task<bool> RepairAsync(Guid orderId, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = Command(connection, "UPDATE dbo.Orders SET TemplateReady = 1 WHERE OrderId = @orderId;");
        Add(command, "@orderId", SqlDbType.UniqueIdentifier, orderId);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    public async Task<ReplayResult> ReplayAsync(Guid eventId, Guid replayId, CancellationToken cancellationToken)
    {
        if (replayId == Guid.Empty) throw new ArgumentException("A non-empty replay ID is required.", nameof(replayId));
        await using var connection = await OpenAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);
        try
        {
            var prior = await FindReplayAsync(connection, transaction, replayId, cancellationToken);
            if (prior is not null)
            {
                await transaction.CommitAsync(cancellationToken);
                return new ReplayResult(replayId, prior.Value.EventId == eventId ? "Existing" : "Conflict");
            }

            // Serialize work for one business event, not the entire replay table.
            bool ready;
            await using (var order = Command(connection, """
                SELECT TemplateReady FROM dbo.Orders WITH (UPDLOCK, HOLDLOCK) WHERE EventId = @eventId;
                """, transaction))
            {
                Add(order, "@eventId", SqlDbType.UniqueIdentifier, eventId);
                object? value = await order.ExecuteScalarAsync(cancellationToken);
                if (value is null) { await transaction.CommitAsync(cancellationToken); return new(replayId, "NotFound"); }
                ready = (bool)value;
            }
            // A competing replay may have committed while this call waited for the order lock.
            prior = await FindReplayAsync(connection, transaction, replayId, cancellationToken);
            if (prior is not null)
            {
                await transaction.CommitAsync(cancellationToken);
                return new(replayId, prior.Value.EventId == eventId ? "Existing" : "Conflict");
            }

            OrderEvent? archived = null;
            await using (var archive = Command(connection, """
                SELECT TOP (1) OrderId, EventId, [Round], Scenario FROM dbo.ArchivedEvents
                WHERE EventId = @eventId ORDER BY [Round] DESC;
                """, transaction))
            {
                Add(archive, "@eventId", SqlDbType.UniqueIdentifier, eventId);
                await using var reader = await archive.ExecuteReaderAsync(cancellationToken);
                if (await reader.ReadAsync(cancellationToken)) archived = ReadEvent(reader, 0);
            }
            if (archived is null) { await transaction.CommitAsync(cancellationToken); return new(replayId, "NotFound"); }
            if (!ready) { await transaction.CommitAsync(cancellationToken); return new(replayId, "Unrepaired"); }

            await using (var existing = Command(connection, """
                SELECT ReplayId FROM dbo.Dispatches WHERE EventId = @eventId AND SourceRound = @sourceRound;
                """, transaction))
            {
                Add(existing, "@eventId", SqlDbType.UniqueIdentifier, eventId);
                Add(existing, "@sourceRound", SqlDbType.Int, archived.Round);
                object? winner = await existing.ExecuteScalarAsync(cancellationToken);
                if (winner is Guid id) { await transaction.CommitAsync(cancellationToken); return new(id, "Existing"); }
            }
            await using (var insert = Command(connection, """
                INSERT dbo.Dispatches(DispatchId, OrderId, EventId, [Round], Scenario, ReplayId, SourceRound)
                VALUES (@dispatchId, @orderId, @eventId, @round, @scenario, @replayId, @sourceRound);
                """, transaction))
            {
                EventParameters(insert, archived with { Round = checked(archived.Round + 1) });
                Add(insert, "@dispatchId", SqlDbType.UniqueIdentifier, Guid.NewGuid());
                Add(insert, "@replayId", SqlDbType.UniqueIdentifier, replayId);
                Add(insert, "@sourceRound", SqlDbType.Int, archived.Round);
                await insert.ExecuteNonQueryAsync(cancellationToken);
            }
            await transaction.CommitAsync(cancellationToken);
            return new(replayId, "Created");
        }
        catch (SqlException error) when (error.Number is 2601 or 2627)
        {
            // Different events can race for the same globally unique replay ID.
            await transaction.RollbackAsync(cancellationToken);
            var prior = await FindReplayAsync(connection, null, replayId, cancellationToken);
            if (prior is not null) return new(replayId, prior.Value.EventId == eventId ? "Existing" : "Conflict");
            throw;
        }
    }

    public async Task<ClaimedDispatch?> ClaimAsync(string workerId, CancellationToken cancellationToken)
    {
        ValidateWorker(workerId);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = Command(connection, """
            DECLARE @now datetime2(7) = SYSUTCDATETIME();
            ;WITH candidate AS (
                SELECT TOP (1) * FROM dbo.Dispatches WITH (UPDLOCK, READPAST, ROWLOCK)
                WHERE Status = 'Pending' AND (LeaseUntil IS NULL OR LeaseUntil <= @now)
                ORDER BY CreatedAt, DispatchId
            )
            UPDATE candidate SET ClaimToken = NEWID(), LeaseUntil = DATEADD(second, 10, @now),
                LastPublisher = @workerId, PublishClaims = PublishClaims + 1
            OUTPUT inserted.DispatchId, inserted.ClaimToken, inserted.OrderId, inserted.EventId,
                inserted.[Round], inserted.Scenario;
            """);
        Add(command, "@workerId", SqlDbType.NVarChar, workerId, 80);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new ClaimedDispatch(reader.GetGuid(0), reader.GetGuid(1), ReadEvent(reader, 2)) : null;
    }

    public async Task<bool> MarkSentAsync(ClaimedDispatch claim, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = Command(connection, """
            UPDATE dbo.Dispatches SET Status = 'Sent', SentAt = SYSUTCDATETIME(), ClaimToken = NULL, LeaseUntil = NULL
            WHERE DispatchId = @dispatchId AND ClaimToken = @claimToken AND LeaseUntil > SYSUTCDATETIME()
                AND Status = 'Pending' AND EventId = @eventId AND [Round] = @round;
            """);
        Add(command, "@dispatchId", SqlDbType.UniqueIdentifier, claim.DispatchId);
        Add(command, "@claimToken", SqlDbType.UniqueIdentifier, claim.ClaimToken);
        Add(command, "@eventId", SqlDbType.UniqueIdentifier, claim.Event.EventId);
        Add(command, "@round", SqlDbType.Int, claim.Event.Round);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    public async Task RecordDeliveryAsync(OrderEvent evt, string workerId, CancellationToken cancellationToken)
    {
        ValidateEvent(evt); ValidateWorker(workerId);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = Command(connection, """
            UPDATE dbo.Orders SET Deliveries = Deliveries + 1, LastConsumer = @workerId
            WHERE OrderId = @orderId AND EventId = @eventId AND Scenario = @scenario
                AND EXISTS (SELECT 1 FROM dbo.Dispatches d WHERE d.EventId = @eventId AND d.[Round] = @round);
            """);
        EventParameters(command, evt); Add(command, "@workerId", SqlDbType.NVarChar, workerId, 80);
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1) throw new UnknownOrderEventException();
    }

    public async Task<bool> ProcessNotificationAsync(OrderEvent evt, CancellationToken cancellationToken)
    {
        ValidateEvent(evt);
        await using var connection = await OpenAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);
        bool ready = await LockEventAsync(connection, transaction, evt, cancellationToken);
        await using (var receipt = Command(connection, """
            SELECT COUNT_BIG(*) FROM dbo.ConsumerReceipts WHERE ConsumerName = @consumer AND EventId = @eventId;
            """, transaction))
        {
            Add(receipt, "@consumer", SqlDbType.VarChar, ConsumerName, 80);
            Add(receipt, "@eventId", SqlDbType.UniqueIdentifier, evt.EventId);
            if ((long)(await receipt.ExecuteScalarAsync(cancellationToken) ?? 0L) != 0)
            { await transaction.CommitAsync(cancellationToken); return true; }
        }
        if (!ready) { await transaction.CommitAsync(cancellationToken); return false; }
        await using (var insert = Command(connection, """
            INSERT dbo.ConsumerReceipts(ConsumerName, EventId) VALUES (@consumer, @eventId);
            INSERT dbo.Notifications(EventId, OrderId) VALUES (@eventId, @orderId);
            """, transaction))
        {
            Add(insert, "@consumer", SqlDbType.VarChar, ConsumerName, 80);
            Add(insert, "@eventId", SqlDbType.UniqueIdentifier, evt.EventId);
            Add(insert, "@orderId", SqlDbType.UniqueIdentifier, evt.OrderId);
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task ArchiveAsync(OrderEvent evt, string brokerReason, CancellationToken cancellationToken)
    {
        ValidateEvent(evt);
        if (string.IsNullOrWhiteSpace(brokerReason) || brokerReason.Length > 1000)
            throw new ArgumentException("A broker reason of 1 to 1000 characters is required.", nameof(brokerReason));
        await using var connection = await OpenAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);
        _ = await LockEventAsync(connection, transaction, evt, cancellationToken);
        await using var command = Command(connection, """
            IF NOT EXISTS (SELECT 1 FROM dbo.ArchivedEvents WHERE EventId = @eventId AND [Round] = @round)
                INSERT dbo.ArchivedEvents(EventId, [Round], OrderId, Scenario, BrokerReason)
                VALUES (@eventId, @round, @orderId, @scenario, @reason);
            """, transaction);
        EventParameters(command, evt); Add(command, "@reason", SqlDbType.NVarChar, brokerReason, 1000);
        await command.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<bool> TryReachFaultAsync(OrderEvent evt, string stage, string workerId, CancellationToken cancellationToken)
    {
        ValidateEvent(evt); ValidateWorker(workerId);
        if (evt.Round != 0 || !(stage == "publisher" && evt.Scenario == "publisher-gap"
            || stage == "consumer" && evt.Scenario == "consumer-gap")) return false;
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = Command(connection, """
            INSERT dbo.FaultGates(EventId, Stage, WorkerId)
            SELECT @eventId, @stage, @workerId
            FROM dbo.Orders WITH (UPDLOCK, HOLDLOCK)
            WHERE OrderId = @orderId AND EventId = @eventId AND Scenario = @scenario
                AND NOT EXISTS (SELECT 1 FROM dbo.FaultGates WITH (UPDLOCK, HOLDLOCK)
                    WHERE EventId = @eventId AND Stage = @stage);
            SELECT CAST(CASE WHEN @@ROWCOUNT = 1 THEN 1 ELSE 0 END AS bit);
            """);
        Add(command, "@orderId", SqlDbType.UniqueIdentifier, evt.OrderId);
        Add(command, "@eventId", SqlDbType.UniqueIdentifier, evt.EventId);
        Add(command, "@scenario", SqlDbType.VarChar, evt.Scenario, 32);
        Add(command, "@stage", SqlDbType.VarChar, stage, 16);
        Add(command, "@workerId", SqlDbType.NVarChar, workerId, 80);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken) ?? false);
    }

    private async Task<SqlConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = new SqlConnection(connectionString);
        try { await connection.OpenAsync(cancellationToken); return connection; }
        catch { await connection.DisposeAsync(); throw; }
    }

    private static SqlCommand Command(SqlConnection connection, string sql, SqlTransaction? transaction = null)
        => new(sql, connection, transaction) { CommandTimeout = 15 };

    private static void Add(SqlCommand command, string name, SqlDbType type, object value, int size = 0)
    {
        SqlParameter parameter = size > 0 ? new(name, type, size) : new(name, type);
        parameter.Value = value; command.Parameters.Add(parameter);
    }

    private static void EventParameters(SqlCommand command, OrderEvent evt)
    {
        Add(command, "@orderId", SqlDbType.UniqueIdentifier, evt.OrderId);
        Add(command, "@eventId", SqlDbType.UniqueIdentifier, evt.EventId);
        Add(command, "@round", SqlDbType.Int, evt.Round);
        Add(command, "@scenario", SqlDbType.VarChar, evt.Scenario, 32);
    }

    private static OrderEvent ReadEvent(SqlDataReader reader, int offset)
        => new(reader.GetGuid(offset), reader.GetGuid(offset + 1), reader.GetInt32(offset + 2), reader.GetString(offset + 3));
    private static string? NullableString(SqlDataReader reader, int index) => reader.IsDBNull(index) ? null : reader.GetString(index);

    private static async Task<(Guid EventId, Guid ReplayId)?> FindReplayAsync(SqlConnection connection,
        SqlTransaction? transaction, Guid replayId, CancellationToken cancellationToken)
    {
        await using var command = Command(connection, "SELECT EventId, ReplayId FROM dbo.Dispatches WHERE ReplayId = @replayId;", transaction);
        Add(command, "@replayId", SqlDbType.UniqueIdentifier, replayId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? (reader.GetGuid(0), reader.GetGuid(1)) : null;
    }

    private static async Task<bool> LockEventAsync(SqlConnection connection, SqlTransaction transaction,
        OrderEvent evt, CancellationToken cancellationToken)
    {
        await using var command = Command(connection, """
            SELECT o.TemplateReady FROM dbo.Orders o WITH (UPDLOCK, HOLDLOCK)
            WHERE o.OrderId = @orderId AND o.EventId = @eventId AND o.Scenario = @scenario
                AND EXISTS (SELECT 1 FROM dbo.Dispatches d WHERE d.EventId = @eventId AND d.[Round] = @round);
            """, transaction);
        EventParameters(command, evt);
        object? value = await command.ExecuteScalarAsync(cancellationToken);
        return value is bool ready ? ready : throw new UnknownOrderEventException();
    }

    private static void ValidateKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 200 || !string.Equals(key, key.Trim(), StringComparison.Ordinal))
            throw new ArgumentException("An idempotency key of 1 to 200 characters without edge whitespace is required.", nameof(key));
    }
    private static void ValidateScenario(string scenario)
    {
        if (!Scenarios.Contains(scenario, StringComparer.Ordinal)) throw new ArgumentException("Unknown canonical scenario.", nameof(scenario));
    }
    private static void ValidateWorker(string workerId)
    {
        if (string.IsNullOrWhiteSpace(workerId) || workerId.Length > 80) throw new ArgumentException("A worker ID of 1 to 80 characters is required.", nameof(workerId));
    }
    private static void ValidateEvent(OrderEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        ValidateScenario(evt.Scenario);
        if (evt.OrderId == Guid.Empty || evt.EventId == Guid.Empty || evt.Round < 0) throw new ArgumentException("Invalid event identity or round.", nameof(evt));
    }

    private const string Schema = """
        SET XACT_ABORT ON;
        IF (SELECT is_read_committed_snapshot_on FROM sys.databases WHERE database_id = DB_ID()) <> 0
            THROW 51000, 'ReplayLab requires READ_COMMITTED_SNAPSHOT OFF for its READPAST claim demonstration.', 1;

        IF OBJECT_ID(N'dbo.Orders', N'U') IS NULL
        CREATE TABLE dbo.Orders (
            OrderId uniqueidentifier NOT NULL CONSTRAINT PK_Orders PRIMARY KEY,
            EventId uniqueidentifier NOT NULL CONSTRAINT UQ_Orders_EventId UNIQUE,
            IdempotencyKey nvarchar(200) COLLATE Latin1_General_100_BIN2 NOT NULL CONSTRAINT UQ_Orders_IdempotencyKey UNIQUE,
            Scenario varchar(32) COLLATE Latin1_General_100_BIN2 NOT NULL,
            TemplateReady bit NOT NULL,
            Deliveries bigint NOT NULL CONSTRAINT DF_Orders_Deliveries DEFAULT 0,
            LastConsumer nvarchar(80) NULL,
            CreatedAt datetime2(7) NOT NULL CONSTRAINT DF_Orders_CreatedAt DEFAULT SYSUTCDATETIME(),
            CONSTRAINT UQ_Orders_Identity UNIQUE (OrderId, EventId),
            CONSTRAINT CK_Orders_Scenario CHECK (Scenario IN ('normal', 'missing-template', 'publisher-gap', 'consumer-gap'))
        );
        IF OBJECT_ID(N'dbo.Dispatches', N'U') IS NULL
        CREATE TABLE dbo.Dispatches (
            DispatchId uniqueidentifier NOT NULL CONSTRAINT PK_Dispatches PRIMARY KEY,
            OrderId uniqueidentifier NOT NULL,
            EventId uniqueidentifier NOT NULL,
            [Round] int NOT NULL,
            Scenario varchar(32) COLLATE Latin1_General_100_BIN2 NOT NULL,
            ReplayId uniqueidentifier NULL,
            SourceRound int NULL,
            Status varchar(8) NOT NULL CONSTRAINT DF_Dispatches_Status DEFAULT 'Pending',
            ClaimToken uniqueidentifier NULL,
            LeaseUntil datetime2(7) NULL,
            PublishClaims bigint NOT NULL CONSTRAINT DF_Dispatches_Claims DEFAULT 0,
            LastPublisher nvarchar(80) NULL,
            CreatedAt datetime2(7) NOT NULL CONSTRAINT DF_Dispatches_CreatedAt DEFAULT SYSUTCDATETIME(),
            SentAt datetime2(7) NULL,
            CONSTRAINT FK_Dispatches_Order FOREIGN KEY (OrderId, EventId) REFERENCES dbo.Orders(OrderId, EventId),
            CONSTRAINT UQ_Dispatches_EventRound UNIQUE (EventId, [Round]),
            CONSTRAINT CK_Dispatches_Status CHECK (Status IN ('Pending', 'Sent')),
            CONSTRAINT CK_Dispatches_Round CHECK (([Round] = 0 AND ReplayId IS NULL AND SourceRound IS NULL)
                OR ([Round] > 0 AND ReplayId IS NOT NULL AND SourceRound IS NOT NULL AND SourceRound >= 0 AND [Round] = SourceRound + 1))
        );
        IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.Dispatches') AND name = N'UX_Dispatches_ReplayId')
            CREATE UNIQUE INDEX UX_Dispatches_ReplayId ON dbo.Dispatches(ReplayId) WHERE ReplayId IS NOT NULL;
        IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.Dispatches') AND name = N'UX_Dispatches_SourceRound')
            CREATE UNIQUE INDEX UX_Dispatches_SourceRound ON dbo.Dispatches(EventId, SourceRound) WHERE SourceRound IS NOT NULL;
        IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.Dispatches') AND name = N'IX_Dispatches_Claim')
            CREATE INDEX IX_Dispatches_Claim ON dbo.Dispatches(Status, LeaseUntil, CreatedAt);

        IF OBJECT_ID(N'dbo.ConsumerReceipts', N'U') IS NULL
        CREATE TABLE dbo.ConsumerReceipts (
            ConsumerName varchar(80) NOT NULL,
            EventId uniqueidentifier NOT NULL REFERENCES dbo.Orders(EventId),
            ProcessedAt datetime2(7) NOT NULL DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_ConsumerReceipts PRIMARY KEY (ConsumerName, EventId)
        );
        IF OBJECT_ID(N'dbo.Notifications', N'U') IS NULL
        CREATE TABLE dbo.Notifications (
            EventId uniqueidentifier NOT NULL CONSTRAINT PK_Notifications PRIMARY KEY,
            OrderId uniqueidentifier NOT NULL,
            CreatedAt datetime2(7) NOT NULL DEFAULT SYSUTCDATETIME(),
            CONSTRAINT FK_Notifications_Order FOREIGN KEY (OrderId, EventId) REFERENCES dbo.Orders(OrderId, EventId)
        );
        IF OBJECT_ID(N'dbo.ArchivedEvents', N'U') IS NULL
        CREATE TABLE dbo.ArchivedEvents (
            EventId uniqueidentifier NOT NULL,
            [Round] int NOT NULL CHECK ([Round] >= 0),
            OrderId uniqueidentifier NOT NULL,
            Scenario varchar(32) COLLATE Latin1_General_100_BIN2 NOT NULL,
            BrokerReason nvarchar(1000) NOT NULL,
            ArchivedAt datetime2(7) NOT NULL DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_ArchivedEvents PRIMARY KEY (EventId, [Round]),
            CONSTRAINT FK_ArchivedEvents_Order FOREIGN KEY (OrderId, EventId) REFERENCES dbo.Orders(OrderId, EventId)
        );
        IF OBJECT_ID(N'dbo.FaultGates', N'U') IS NULL
        CREATE TABLE dbo.FaultGates (
            EventId uniqueidentifier NOT NULL REFERENCES dbo.Orders(EventId),
            Stage varchar(16) NOT NULL CHECK (Stage IN ('publisher', 'consumer')),
            WorkerId nvarchar(80) NOT NULL,
            ReachedAt datetime2(7) NOT NULL DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_FaultGates PRIMARY KEY (EventId, Stage)
        );
        """;
}
