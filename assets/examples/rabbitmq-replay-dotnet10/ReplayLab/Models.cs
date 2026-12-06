namespace ReplayLab;

public sealed record OrderEvent(Guid OrderId, Guid EventId, int Round, string Scenario);
public sealed record ClaimedDispatch(Guid DispatchId, Guid ClaimToken, OrderEvent Event);
public sealed record CreateOrderResult(Guid OrderId, Guid EventId, bool Created, bool PayloadMatches);
public sealed record ReplayResult(Guid ReplayId, string Outcome);

// An unrecognized, well-formed broker payload is not a transient SQL outage.
public sealed class UnknownOrderEventException : Exception
{
    public UnknownOrderEventException() : base("Unknown event payload or dispatch round.") { }
}

public sealed record OrderSnapshot(
    Guid OrderId,
    Guid EventId,
    bool TemplateReady,
    string OutboxStatus,
    long PublishClaims,
    string? LastPublisher,
    long Deliveries,
    string? LastConsumer,
    long Notifications,
    long DeadLetters,
    string? FailureReason,
    long ReplayDispatches,
    string? ReplayStatus,
    string? PublisherPausedWorker,
    string? ConsumerPausedWorker);
