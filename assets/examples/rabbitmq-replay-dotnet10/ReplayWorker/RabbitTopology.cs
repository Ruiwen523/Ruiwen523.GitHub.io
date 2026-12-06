using RabbitMQ.Client;

namespace ReplayWorker;

internal static class RabbitTopology
{
    internal const string EventExchange = "orders.advanced.events";
    internal const string EventKey = "order.created";
    internal const string NotificationQueue = "orders.advanced.notify";
    internal const string RetryExchange = "orders.advanced.retry";
    internal const string RetryKey = "notify.retry";
    internal const string RetryQueue = "orders.advanced.notify.retry";
    internal const string DeadExchange = "orders.advanced.dlx";
    internal const string DeadKey = "notify.dead";
    internal const string DeadQueue = "orders.advanced.notify.dlq";

    internal static async Task DeclareAsync(IChannel channel, CancellationToken token)
    {
        await channel.ExchangeDeclareAsync(EventExchange, ExchangeType.Direct, durable: true,
            cancellationToken: token);
        await channel.ExchangeDeclareAsync(RetryExchange, ExchangeType.Direct, durable: true,
            cancellationToken: token);
        await channel.ExchangeDeclareAsync(DeadExchange, ExchangeType.Direct, durable: true,
            cancellationToken: token);

        await channel.QueueDeclareAsync(NotificationQueue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?>
            {
                ["x-queue-type"] = "classic",
                ["x-dead-letter-exchange"] = DeadExchange,
                ["x-dead-letter-routing-key"] = DeadKey
            }, cancellationToken: token);

        await channel.QueueDeclareAsync(RetryQueue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?>
            {
                ["x-queue-type"] = "classic",
                ["x-message-ttl"] = 1800,
                ["x-dead-letter-exchange"] = EventExchange,
                ["x-dead-letter-routing-key"] = EventKey
            }, cancellationToken: token);

        await channel.QueueDeclareAsync(DeadQueue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?> { ["x-queue-type"] = "classic" },
            cancellationToken: token);

        await channel.QueueBindAsync(DeadQueue, DeadExchange, DeadKey, cancellationToken: token);
        await channel.QueueBindAsync(RetryQueue, RetryExchange, RetryKey, cancellationToken: token);
        await channel.QueueBindAsync(NotificationQueue, EventExchange, EventKey, cancellationToken: token);
    }
}
