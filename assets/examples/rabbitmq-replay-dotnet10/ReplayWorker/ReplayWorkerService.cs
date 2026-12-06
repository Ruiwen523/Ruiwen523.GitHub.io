using System.Diagnostics.CodeAnalysis;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;
using ReplayLab;

namespace ReplayWorker;

internal enum WorkerRole
{
    Publisher,
    Consumer,
    Archiver
}

internal sealed record WorkerSettings(WorkerRole Role, string Id);

internal sealed class ReplayWorkerService(
    ConnectionFactory rabbit,
    WorkerSettings worker,
    IServiceScopeFactory scopes,
    ILogger<ReplayWorkerService> logger) : BackgroundService
{
    private const string RetryHeader = "x-notification-retry";
    private const string ProcessingFailedHeader = "x-notification-processing-failed";
    private const int MaxRetryAttempts = 2;
    private static readonly JsonSerializerOptions EventJson = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true
    };

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var connection = await rabbit.CreateConnectionAsync(stoppingToken);
                switch (worker.Role)
                {
                    case WorkerRole.Publisher:
                        await RunPublisherAsync(connection, stoppingToken);
                        break;
                    case WorkerRole.Consumer:
                        await using (var retryChannel = await OpenConfirmChannelAsync(connection, stoppingToken))
                        {
                            await RunSubscriberAsync(connection, RabbitTopology.NotificationQueue,
                                (channel, delivery, token) => HandleNotificationAsync(channel, retryChannel, delivery, token),
                                stoppingToken);
                        }
                        break;
                    case WorkerRole.Archiver:
                        await RunSubscriberAsync(connection, RabbitTopology.DeadQueue, ArchiveDeliveryAsync, stoppingToken);
                        break;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception error) when (error is RabbitMQClientException or SqlException or OperationCanceledException
                or TimeoutException or IOException or SocketException)
            {
                logger.LogWarning("Worker {Role} {WorkerId} will reconnect after {ErrorType}.",
                    worker.Role, worker.Id, error.GetType().Name);
            }

            await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
        }
    }

    private async Task RunPublisherAsync(IConnection connection, CancellationToken token)
    {
        await using var channel = await OpenConfirmChannelAsync(connection, token);
        await RabbitTopology.DeclareAsync(channel, token);

        while (channel.IsOpen && !token.IsCancellationRequested)
        {
            await using var scope = scopes.CreateAsyncScope();
            var store = scope.ServiceProvider.GetRequiredService<OrderStore>();
            var claim = await store.ClaimAsync(worker.Id, token);
            if (claim is null)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(300), token);
                continue;
            }

            await PublishConfirmedAsync(channel, RabbitTopology.EventExchange, RabbitTopology.EventKey,
                claim.Event, headers: null, token);
            logger.LogInformation("Publisher {WorkerId} confirmed event {EventId} round {Round}.",
                worker.Id, claim.Event.EventId, claim.Event.Round);
            if (await store.TryReachFaultAsync(claim.Event, "publisher", worker.Id, token))
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }

            if (!await store.MarkSentAsync(claim, token))
            {
                logger.LogInformation("Worker {WorkerId} no longer owns the confirmed dispatch.", worker.Id);
            }
        }
    }

    private static async Task RunSubscriberAsync(IConnection connection, string queue,
        Func<IChannel, BasicDeliverEventArgs, CancellationToken, Task> handle, CancellationToken token)
    {
        await using var channel = await connection.CreateChannelAsync(cancellationToken: token);
        await RabbitTopology.DeclareAsync(channel, token);
        await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: 1, global: false, token);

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
                token, delivery.CancellationToken);
            try
            {
                await handle(channel, delivery, deliveryLifetime.Token);
            }
            catch (Exception error)
            {
                // Close the subscriber outside the callback so unacknowledged messages can return to the queue.
                sessionEnded.TrySetException(error);
            }
        };

        await channel.BasicConsumeAsync(queue, autoAck: false, consumer, cancellationToken: token);
        await sessionEnded.Task.WaitAsync(token);
    }

    private async Task HandleNotificationAsync(IChannel channel, IChannel retryChannel,
        BasicDeliverEventArgs delivery, CancellationToken token)
    {
        if (!TryReadEvent(delivery, out var order) || !TryReadRetryAttempt(delivery, out var retryAttempt))
        {
            await channel.BasicRejectAsync(delivery.DeliveryTag, requeue: false, token);
            return;
        }

        await using var scope = scopes.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<OrderStore>();
        bool processed;
        try
        {
            await store.RecordDeliveryAsync(order, worker.Id, token);
            processed = await store.ProcessNotificationAsync(order, token);
        }
        catch (UnknownOrderEventException)
        {
            await channel.BasicRejectAsync(delivery.DeliveryTag, requeue: false, token);
            return;
        }
        catch (SqlException error) when (!token.IsCancellationRequested)
        {
            logger.LogWarning("Notification SQL processing failed with error {SqlError}.", error.Number);
            if (error.IsTransient && retryAttempt < MaxRetryAttempts)
            {
                await PublishConfirmedAsync(retryChannel, RabbitTopology.RetryExchange, RabbitTopology.RetryKey,
                    order, new Dictionary<string, object?> { [RetryHeader] = retryAttempt + 1 }, token);
            }
            else
            {
                await PublishConfirmedAsync(retryChannel, RabbitTopology.DeadExchange, RabbitTopology.DeadKey,
                    order, new Dictionary<string, object?> { [ProcessingFailedHeader] = true }, token);
            }

            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, token);
            return;
        }

        if (!processed)
        {
            await channel.BasicRejectAsync(delivery.DeliveryTag, requeue: false, token);
            return;
        }

        if (await store.TryReachFaultAsync(order, "consumer", worker.Id, token))
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
        }

        await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, token);
        logger.LogInformation("Consumer {WorkerId} acknowledged event {EventId} round {Round} after SQL processing.",
            worker.Id, order.EventId, order.Round);
    }

    private async Task ArchiveDeliveryAsync(IChannel channel, BasicDeliverEventArgs delivery, CancellationToken token)
    {
        if (!TryReadEvent(delivery, out var order) || !TryReadRetryAttempt(delivery, out _))
        {
            logger.LogWarning("Discarding a DLQ delivery with an invalid order envelope or retry header.");
            await channel.BasicRejectAsync(delivery.DeliveryTag, requeue: false, token);
            return;
        }

        var processingFailed = delivery.BasicProperties.Headers?.TryGetValue(ProcessingFailedHeader, out var marked) is true
            && marked is true;
        var reason = processingFailed ? "processing_failed" : "rejected";
        if (!processingFailed && order.Scenario == "missing-template")
        {
            reason = "template_missing";
        }

        await using var scope = scopes.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<OrderStore>();
        try
        {
            await store.ArchiveAsync(order, reason, token);
        }
        catch (UnknownOrderEventException)
        {
            logger.LogWarning("Discarding a DLQ delivery whose order event or dispatch round is unknown.");
            await channel.BasicRejectAsync(delivery.DeliveryTag, requeue: false, token);
            return;
        }

        await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, token);
        logger.LogInformation("Archiver {WorkerId} archived event {EventId} round {Round} as {Reason}.",
            worker.Id, order.EventId, order.Round, reason);
    }

    private static Task<IChannel> OpenConfirmChannelAsync(IConnection connection, CancellationToken token) =>
        connection.CreateChannelAsync(new CreateChannelOptions(publisherConfirmationsEnabled: true,
            publisherConfirmationTrackingEnabled: true), token);

    private static async Task PublishConfirmedAsync(IChannel channel, string exchange, string routingKey,
        OrderEvent order, Dictionary<string, object?>? headers, CancellationToken token)
    {
        var properties = new BasicProperties
        {
            ContentType = "application/json",
            MessageId = order.EventId.ToString("D"),
            Persistent = true,
            Headers = headers
        };
        using var confirmation = CancellationTokenSource.CreateLinkedTokenSource(token);
        confirmation.CancelAfter(TimeSpan.FromSeconds(5));
        await channel.BasicPublishAsync(exchange, routingKey, mandatory: true, properties,
            JsonSerializer.SerializeToUtf8Bytes(order, EventJson), confirmation.Token);
    }

    private static bool TryReadEvent(BasicDeliverEventArgs delivery, [NotNullWhen(true)] out OrderEvent? order)
    {
        try
        {
            order = JsonSerializer.Deserialize<OrderEvent>(delivery.Body.Span, EventJson);
        }
        catch (JsonException)
        {
            order = null;
            return false;
        }

        return order is { Round: >= 0, Scenario: "normal" or "missing-template" or "publisher-gap" or "consumer-gap" }
            && order.OrderId != Guid.Empty
            && order.EventId != Guid.Empty
            && Guid.TryParseExact(delivery.BasicProperties.MessageId, "D", out var messageId)
            && messageId == order.EventId;
    }

    private static bool TryReadRetryAttempt(BasicDeliverEventArgs delivery, out int retryAttempt)
    {
        retryAttempt = 0;
        if (delivery.BasicProperties.Headers?.TryGetValue(RetryHeader, out var header) is not true)
        {
            return true;
        }

        if (header is not int attempt || attempt is < 1 or > MaxRetryAttempts)
        {
            return false;
        }

        retryAttempt = attempt;
        return true;
    }
}
