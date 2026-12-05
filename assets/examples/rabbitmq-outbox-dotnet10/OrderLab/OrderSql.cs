namespace OrderLab;

internal static class OrderSql
{
    internal const string CreateDatabase = """
        IF DB_ID(N'OrderLab') IS NULL
            EXEC(N'CREATE DATABASE [OrderLab]');
        """;

    internal const string Initialize = """
        SET XACT_ABORT ON;
        BEGIN TRANSACTION;

        IF OBJECT_ID('dbo.Orders', 'U') IS NULL
        BEGIN
            CREATE TABLE dbo.Orders (
                OrderId uniqueidentifier NOT NULL PRIMARY KEY,
                CreatedAtUtc datetime2(3) NOT NULL DEFAULT SYSUTCDATETIME()
            );

            CREATE TABLE dbo.OutboxMessages (
                EventId uniqueidentifier NOT NULL PRIMARY KEY,
                OrderId uniqueidentifier NOT NULL UNIQUE REFERENCES dbo.Orders(OrderId),
                Scenario varchar(12) NOT NULL CHECK (Scenario IN ('normal', 'duplicate', 'transient', 'permanent')),
                Status varchar(7) NOT NULL DEFAULT 'Pending' CHECK (Status IN ('Pending', 'Sent')),
                PublishAttempts int NOT NULL DEFAULT 0,
                PublishConfirmations int NOT NULL DEFAULT 0,
                Deliveries int NOT NULL DEFAULT 0,
                MaxRetryAttempt int NOT NULL DEFAULT 0,
                CreatedAtUtc datetime2(3) NOT NULL DEFAULT SYSUTCDATETIME(),
                NextAttemptUtc datetime2(3) NOT NULL DEFAULT SYSUTCDATETIME()
            );

            CREATE INDEX IX_OutboxMessages_Pending ON dbo.OutboxMessages (NextAttemptUtc, CreatedAtUtc)
                WHERE Status = 'Pending';

            CREATE TABLE dbo.NotificationReceipts (
                ConsumerName varchar(40) NOT NULL,
                EventId uniqueidentifier NOT NULL REFERENCES dbo.OutboxMessages(EventId),
                PRIMARY KEY (ConsumerName, EventId)
            );

            CREATE TABLE dbo.Notifications (
                EventId uniqueidentifier NOT NULL PRIMARY KEY REFERENCES dbo.OutboxMessages(EventId),
                OrderId uniqueidentifier NOT NULL REFERENCES dbo.Orders(OrderId),
                CreatedAtUtc datetime2(3) NOT NULL DEFAULT SYSUTCDATETIME()
            );
        END;

        COMMIT TRANSACTION;
        """;

    internal const string CreateOrder = """
        SET XACT_ABORT ON;
        BEGIN TRANSACTION;
        INSERT dbo.Orders (OrderId) VALUES (@orderId);
        INSERT dbo.OutboxMessages (EventId, OrderId, Scenario) VALUES (@eventId, @orderId, @scenario);
        COMMIT TRANSACTION;
        """;

    internal const string GetNext = """
        SET NOCOUNT ON;
        ;WITH candidate AS (
            SELECT TOP (1) *
            FROM dbo.OutboxMessages WITH (UPDLOCK, ROWLOCK)
            WHERE Status = 'Pending' AND NextAttemptUtc <= SYSUTCDATETIME()
            ORDER BY NextAttemptUtc, CreatedAtUtc, EventId
        )
        UPDATE candidate
        SET PublishAttempts = PublishAttempts + 1, NextAttemptUtc = DATEADD(millisecond, 1250, SYSUTCDATETIME())
        OUTPUT inserted.OrderId, inserted.EventId, inserted.Scenario;
        """;

    internal const string MarkPublishConfirmed = """
        UPDATE dbo.OutboxMessages
        SET PublishConfirmations = PublishConfirmations + 1,
            Status = CASE WHEN Scenario = 'duplicate' AND PublishConfirmations = 0 THEN 'Pending' ELSE 'Sent' END,
            NextAttemptUtc = DATEADD(millisecond, 1250, SYSUTCDATETIME())
        WHERE EventId = @eventId AND Status = 'Pending';
        """;

    internal const string RecordDelivery = """
        UPDATE dbo.OutboxMessages
        SET Deliveries = Deliveries + 1,
            MaxRetryAttempt = CASE WHEN MaxRetryAttempt > @retryAttempt THEN MaxRetryAttempt ELSE @retryAttempt END
        WHERE EventId = @eventId AND OrderId = @orderId AND Scenario = @scenario;
        IF @@ROWCOUNT = 0 THROW 51001, 'Order event does not match the stored Outbox record.', 1;
        """;

    internal const string DeliverNotification = """
        SET XACT_ABORT ON;
        BEGIN TRANSACTION;

        IF NOT EXISTS (
            SELECT 1 FROM dbo.NotificationReceipts WITH (UPDLOCK, HOLDLOCK)
            WHERE ConsumerName = 'order-notification' AND EventId = @eventId
        )
        BEGIN
            INSERT dbo.NotificationReceipts (ConsumerName, EventId) VALUES ('order-notification', @eventId);
            INSERT dbo.Notifications (EventId, OrderId) VALUES (@eventId, @orderId);
        END;

        COMMIT TRANSACTION;
        """;

    internal const string GetOrder = """
        SELECT m.OrderId, m.EventId, m.Status, m.PublishAttempts, m.PublishConfirmations, m.Deliveries,
            (SELECT COUNT(*) FROM dbo.Notifications AS n WHERE n.EventId = m.EventId) AS Notifications,
            m.MaxRetryAttempt
        FROM dbo.OutboxMessages AS m
        WHERE m.OrderId = @orderId;
        """;
}
