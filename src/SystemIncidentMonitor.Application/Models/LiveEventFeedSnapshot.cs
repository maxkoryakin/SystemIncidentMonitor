using System.Collections.ObjectModel;
using SystemIncidentMonitor.Core.Models;

namespace SystemIncidentMonitor.Application.Models;

public sealed record LiveEventFeedSnapshot
{
    public LiveEventFeedSnapshot(
        long currentRevision,
        long readThroughRevision,
        long missedEventCount,
        IReadOnlyList<DiagnosticEvent> events)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(currentRevision);
        ArgumentOutOfRangeException.ThrowIfNegative(readThroughRevision);
        ArgumentOutOfRangeException.ThrowIfNegative(missedEventCount);
        ArgumentNullException.ThrowIfNull(events);

        if (readThroughRevision > currentRevision)
        {
            throw new ArgumentException(
                "Read-through revision cannot exceed the current revision.",
                nameof(readThroughRevision));
        }

        CurrentRevision = currentRevision;
        ReadThroughRevision = readThroughRevision;
        MissedEventCount = missedEventCount;
        Events = new ReadOnlyCollection<DiagnosticEvent>(
            events.ToArray());
    }

    public long CurrentRevision { get; }

    public long ReadThroughRevision { get; }

    public long MissedEventCount { get; }

    public IReadOnlyList<DiagnosticEvent> Events { get; }
}
