using RabbitMQ.Client;

namespace NotificationWorker;

internal static class RabbitTopology
{
    internal const string EventExchange = "orders.events";
    internal const string EventKey = "order.created";
    internal const string NotificationQueue = "orders.notify";
    internal const string RetryExchange = "orders.retry";
    internal const string RetryKey = "notify.retry";
    internal const string RetryQueue = "orders.notify.retry";
    internal const string DeadExchange = "orders.dlx";
    internal const string DeadKey = "notify.dead";
    internal const string DeadQueue = "orders.notify.dlq";
    internal const int RetryDelayMilliseconds = 1800;

    internal static async Task DeclareAsync(IChannel channel, CancellationToken cancellationToken)
    {
        await channel.ExchangeDeclareAsync(EventExchange, ExchangeType.Direct, durable: true,
            cancellationToken: cancellationToken);
        await channel.ExchangeDeclareAsync(RetryExchange, ExchangeType.Direct, durable: true,
            cancellationToken: cancellationToken);
        await channel.ExchangeDeclareAsync(DeadExchange, ExchangeType.Direct, durable: true,
            cancellationToken: cancellationToken);

        await channel.QueueDeclareAsync(NotificationQueue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?>
            {
                ["x-queue-type"] = "classic",
                ["x-dead-letter-exchange"] = DeadExchange,
                ["x-dead-letter-routing-key"] = DeadKey
            }, cancellationToken: cancellationToken);

        await channel.QueueDeclareAsync(RetryQueue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?>
            {
                ["x-queue-type"] = "classic",
                ["x-message-ttl"] = RetryDelayMilliseconds,
                ["x-dead-letter-exchange"] = EventExchange,
                ["x-dead-letter-routing-key"] = EventKey
            }, cancellationToken: cancellationToken);

        await channel.QueueDeclareAsync(DeadQueue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?> { ["x-queue-type"] = "classic" },
            cancellationToken: cancellationToken);

        await channel.QueueBindAsync(DeadQueue, DeadExchange, DeadKey, cancellationToken: cancellationToken);
        await channel.QueueBindAsync(RetryQueue, RetryExchange, RetryKey, cancellationToken: cancellationToken);
        await channel.QueueBindAsync(NotificationQueue, EventExchange, EventKey, cancellationToken: cancellationToken);
    }
}
