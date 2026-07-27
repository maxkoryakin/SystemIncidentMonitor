using System.Collections.ObjectModel;

namespace SystemIncidentMonitor.Application.Models;

public sealed record EventPipelineHealthSnapshot
{
    public EventPipelineHealthSnapshot(
        Guid sessionId,
        EventPipelineStatus status,
        int ingressCapacity,
        int ingressQueuedEventCount,
        long acceptedEventCount,
        long rejectedEventCount,
        long sequencedEventCount,
        IReadOnlyDictionary<string, EventSinkHealthSnapshot> sinks)
    {
        ArgumentNullException.ThrowIfNull(sinks);

        SessionId = sessionId;
        Status = status;
        IngressCapacity = ingressCapacity;
        IngressQueuedEventCount = ingressQueuedEventCount;
        AcceptedEventCount = acceptedEventCount;
        RejectedEventCount = rejectedEventCount;
        SequencedEventCount = sequencedEventCount;
        Sinks = new ReadOnlyDictionary<string, EventSinkHealthSnapshot>(
            new Dictionary<string, EventSinkHealthSnapshot>(
                sinks,
                StringComparer.Ordinal));
    }

    public Guid SessionId { get; }

    public EventPipelineStatus Status { get; }

    public int IngressCapacity { get; }

    public int IngressQueuedEventCount { get; }

    public long AcceptedEventCount { get; }

    public long RejectedEventCount { get; }

    public long SequencedEventCount { get; }

    public IReadOnlyDictionary<string, EventSinkHealthSnapshot> Sinks
    {
        get;
    }
}
