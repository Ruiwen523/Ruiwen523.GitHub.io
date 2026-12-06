using System.Data;
using Microsoft.Data.SqlClient;

namespace OrderLab;

public sealed record OrderCreated(Guid OrderId, Guid EventId, string Scenario);

public sealed record OrderStatus(
    Guid OrderId, Guid EventId, string OutboxStatus, int PublishAttempts, int PublishConfirmations,
    int Deliveries, int Notifications, int MaxRetryAttempt);

public sealed class OrderStore(string connectionString)
{
    public static string CreateConnectionString(string server, string password) => new SqlConnectionStringBuilder
    {
        DataSource = server,
        InitialCatalog = "OrderLab",
        UserID = "sa",
        Password = password,
        Encrypt = true,
        TrustServerCertificate = true,
        ConnectTimeout = 4
    }.ConnectionString;

    public async Task InitializeAsync(CancellationToken token)
    {
        var master = new SqlConnectionStringBuilder(connectionString) { InitialCatalog = "master" };
        await using (var connection = new SqlConnection(master.ConnectionString))
        {
            await connection.OpenAsync(token);
            using var command = new SqlCommand(OrderSql.CreateDatabase, connection);
            await command.ExecuteNonQueryAsync(token);
        }

        await ExecuteAsync(OrderSql.Initialize, null, token);
    }

    public async Task<bool> IsReadyAsync(CancellationToken token)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(token);
        using var command = new SqlCommand("SELECT OBJECT_ID('dbo.OutboxMessages', 'U');", connection);
        return await command.ExecuteScalarAsync(token) is int;
    }

    public async Task<OrderCreated> CreateAsync(string scenario, CancellationToken token)
    {
        var order = new OrderCreated(Guid.NewGuid(), Guid.NewGuid(), scenario);
        await ExecuteAsync(OrderSql.CreateOrder, command => AddEventParameters(command, order), token);
        return order;
    }

    public async Task<OrderCreated?> GetNextAsync(CancellationToken token)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(token);
        using var command = new SqlCommand(OrderSql.GetNext, connection);
        await using var reader = await command.ExecuteReaderAsync(token);
        return await reader.ReadAsync(token)
            ? new OrderCreated(reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2))
            : null;
    }

    public Task MarkPublishConfirmedAsync(OrderCreated order, CancellationToken token) =>
        ExecuteAsync(OrderSql.MarkPublishConfirmed,
            command => command.Parameters.Add("@eventId", SqlDbType.UniqueIdentifier).Value = order.EventId, token);

    public Task RecordDeliveryAsync(OrderCreated order, int retryAttempt, CancellationToken token) =>
        ExecuteAsync(OrderSql.RecordDelivery, command =>
        {
            AddEventParameters(command, order);
            command.Parameters.Add("@retryAttempt", SqlDbType.Int).Value = retryAttempt;
        }, token);

    public Task DeliverNotificationAsync(OrderCreated order, CancellationToken token) =>
        ExecuteAsync(OrderSql.DeliverNotification, command => AddEventParameters(command, order), token);

    public async Task<OrderStatus?> GetAsync(Guid orderId, CancellationToken token)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(token);
        using var command = new SqlCommand(OrderSql.GetOrder, connection);
        command.Parameters.Add("@orderId", SqlDbType.UniqueIdentifier).Value = orderId;
        await using var reader = await command.ExecuteReaderAsync(token);
        return await reader.ReadAsync(token)
            ? new OrderStatus(reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2), reader.GetInt32(3),
                reader.GetInt32(4), reader.GetInt32(5), reader.GetInt32(6), reader.GetInt32(7))
            : null;
    }

    private async Task ExecuteAsync(string sql, Action<SqlCommand>? bind, CancellationToken token)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(token);
        using var command = new SqlCommand(sql, connection);
        bind?.Invoke(command);
        await command.ExecuteNonQueryAsync(token);
    }

    private static void AddEventParameters(SqlCommand command, OrderCreated order)
    {
        command.Parameters.Add("@orderId", SqlDbType.UniqueIdentifier).Value = order.OrderId;
        command.Parameters.Add("@eventId", SqlDbType.UniqueIdentifier).Value = order.EventId;
        command.Parameters.Add("@scenario", SqlDbType.VarChar, 12).Value = order.Scenario;
    }
}
