using System.Net.Sockets;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using OrderLab;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;

namespace NotificationWorker;

internal enum WorkerRole { Publisher, Consumer }

internal sealed record WorkerSettings(WorkerRole Role);

internal sealed class NotificationWorkerService(
    ConnectionFactory rabbit,
    WorkerSettings worker,
    IServiceScopeFactory scopes,
    ILogger<NotificationWorkerService> logger) : BackgroundService
{
    private const string RetryHeader = "x-notification-retry";
    private const int MaxRetryAttempts = 2;
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var connection = await rabbit.CreateConnectionAsync(stoppingToken);
                if (worker.Role is WorkerRole.Publisher)
                {
                    await RunPublisherAsync(connection, stoppingToken);
                }
                else
                {
                    await RunConsumerAsync(connection, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception error) when (IsInfrastructureError(error))
            {
                logger.LogWarning("Worker {Role} will reconnect after {ErrorType}.", worker.Role, error.GetType().Name);
            }

            await Task.Delay(ReconnectDelay, stoppingToken);
        }
    }

    private async Task RunPublisherAsync(IConnection connection, CancellationToken cancellationToken)
    {
        await using var channel = await OpenConfirmChannelAsync(connection, cancellationToken);
        await RabbitTopology.DeclareAsync(channel, cancellationToken);

        while (channel.IsOpen && !cancellationToken.IsCancellationRequested)
        {
            await using var scope = scopes.CreateAsyncScope();
            var store = scope.ServiceProvider.GetRequiredService<OrderStore>();
            var order = await store.GetNextAsync(cancellationToken);
            if (order is null)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(300), cancellationToken);
                continue;
            }

            await PublishConfirmedAsync(channel, RabbitTopology.EventExchange, RabbitTopology.EventKey,
                order, retryAttempt: 0, cancellationToken);
            await store.MarkPublishConfirmedAsync(order, cancellationToken);
        }
    }

    private async Task RunConsumerAsync(IConnection connection, CancellationToken cancellationToken)
    {
        await using var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);
        await using var retryChannel = await OpenConfirmChannelAsync(connection, cancellationToken);
        await RabbitTopology.DeclareAsync(channel, cancellationToken);
        await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: 1, global: false, cancellationToken);

        var sessionEnded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ShutdownAsync += (_, _) =>
        {
            sessionEnded.TrySetResult();
            return Task.CompletedTask;
        };
        consumer.UnregisteredAsync += (_, _) =>
        {
            sessionEnded.TrySetResult();
            return Task.CompletedTask;
        };
        consumer.ReceivedAsync += async (_, delivery) =>
        {
            using var deliveryLifetime = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken, delivery.CancellationToken);
            try
            {
                await HandleDeliveryAsync(channel, retryChannel, delivery, deliveryLifetime.Token);
            }
            catch (Exception error)
            {
                // Dispose channels outside this callback. Unacknowledged deliveries can be redelivered.
                sessionEnded.TrySetException(error);
            }
        };

        await channel.BasicConsumeAsync(RabbitTopology.NotificationQueue, autoAck: false, consumer,
            cancellationToken: cancellationToken);
        await sessionEnded.Task.WaitAsync(cancellationToken);
    }

    private async Task HandleDeliveryAsync(IChannel channel, IChannel retryChannel,
        BasicDeliverEventArgs delivery, CancellationToken cancellationToken)
    {
        if (!TryReadDelivery(delivery, out var order, out var retryAttempt))
        {
            await channel.BasicRejectAsync(delivery.DeliveryTag, requeue: false, cancellationToken);
            return;
        }

        await using var scope = scopes.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<OrderStore>();
        bool shouldRetry;
        try
        {
            await store.RecordDeliveryAsync(order, retryAttempt, cancellationToken);

            if (order.Scenario == "permanent")
            {
                await channel.BasicRejectAsync(delivery.DeliveryTag, requeue: false, cancellationToken);
                return;
            }

            shouldRetry = order.Scenario == "transient" && retryAttempt == 0;
            if (!shouldRetry)
            {
                await store.DeliverNotificationAsync(order, cancellationToken);
            }
        }
        catch (SqlException error) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("SQL processing failed with error {SqlError}.", error.Number);
            if (!error.IsTransient)
            {
                await channel.BasicRejectAsync(delivery.DeliveryTag, requeue: false, cancellationToken);
                return;
            }

            shouldRetry = true;
        }

        if (shouldRetry)
        {
            if (retryAttempt >= MaxRetryAttempts)
            {
                await channel.BasicRejectAsync(delivery.DeliveryTag, requeue: false, cancellationToken);
                return;
            }

            await PublishConfirmedAsync(retryChannel, RabbitTopology.RetryExchange, RabbitTopology.RetryKey,
                order, retryAttempt + 1, cancellationToken);
        }

        await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, cancellationToken);
    }

    private static Task<IChannel> OpenConfirmChannelAsync(IConnection connection, CancellationToken cancellationToken) =>
        connection.CreateChannelAsync(new CreateChannelOptions(publisherConfirmationsEnabled: true,
            publisherConfirmationTrackingEnabled: true), cancellationToken);

    private static async Task PublishConfirmedAsync(IChannel channel, string exchange, string routingKey,
        OrderCreated order, int retryAttempt, CancellationToken cancellationToken)
    {
        var properties = new BasicProperties
        {
            ContentType = "application/json",
            MessageId = order.EventId.ToString("D"),
            Persistent = true
        };
        if (retryAttempt > 0)
        {
            properties.Headers = new Dictionary<string, object?> { [RetryHeader] = retryAttempt };
        }

        using var confirmation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        confirmation.CancelAfter(TimeSpan.FromSeconds(5));
        await channel.BasicPublishAsync(exchange, routingKey, mandatory: true, properties,
            JsonSerializer.SerializeToUtf8Bytes(order, JsonSerializerOptions.Web), confirmation.Token);
    }

    private static bool TryReadDelivery(BasicDeliverEventArgs delivery,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out OrderCreated? order, out int retryAttempt)
    {
        order = null;
        retryAttempt = 0;
        if (delivery.BasicProperties.Headers?.TryGetValue(RetryHeader, out var header) is true)
        {
            if (header is not int attempt || attempt < 1 || attempt > MaxRetryAttempts)
            {
                return false;
            }

            retryAttempt = attempt;
        }

        try
        {
            order = JsonSerializer.Deserialize<OrderCreated>(delivery.Body.Span, JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            return false;
        }

        return order is { Scenario: "normal" or "duplicate" or "transient" or "permanent" }
            && order.OrderId != Guid.Empty
            && order.EventId != Guid.Empty
            && Guid.TryParseExact(delivery.BasicProperties.MessageId, "D", out var messageId)
            && messageId == order.EventId;
    }

    private static bool IsInfrastructureError(Exception error) =>
        error is RabbitMQClientException or SqlException or OperationCanceledException
            or TimeoutException or IOException or SocketException;
}
