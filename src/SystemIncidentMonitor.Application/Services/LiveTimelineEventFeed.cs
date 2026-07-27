using SystemIncidentMonitor.Application.Contracts;
using SystemIncidentMonitor.Application.Models;
using SystemIncidentMonitor.Core.Models;

namespace SystemIncidentMonitor.Application.Services;

public sealed class LiveTimelineEventFeed :
    IDiagnosticEventSink,
    ILiveEventFeed
{
    private readonly object _syncRoot = new();
    private readonly LinkedList<FeedEntry> _events = [];
    private readonly LiveTimelineOptions _options;
    private TaskCompletionSource<long> _changed =
        CreateChangeSource();
    private long _revision;

    public LiveTimelineEventFeed(LiveTimelineOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    public string Id => "live-timeline";

    public DiagnosticEventSinkOptions Options =>
        _options.SinkOptions;

    public long CurrentRevision
    {
        get
        {
            lock (_syncRoot)
            {
                return _revision;
            }
        }
    }

    public ValueTask HandleBatchAsync(
        IReadOnlyList<DiagnosticEvent> events,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(events);
        cancellationToken.ThrowIfCancellationRequested();

        if (events.Count == 0)
        {
            return ValueTask.CompletedTask;
        }

        TaskCompletionSource<long> completedSource;
        long revision;

        lock (_syncRoot)
        {
            foreach (DiagnosticEvent diagnosticEvent in events)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ArgumentNullException.ThrowIfNull(diagnosticEvent);
                revision = checked(++_revision);
                _events.AddLast(
                    new FeedEntry(revision, diagnosticEvent));

                if (_events.Count > _options.FeedCapacity)
                {
                    _events.RemoveFirst();
                }
            }

            revision = _revision;
            completedSource = _changed;
            _changed = CreateChangeSource();
        }

        completedSource.TrySetResult(revision);
        return ValueTask.CompletedTask;
    }

    public LiveEventFeedSnapshot ReadAfter(
        long afterRevision,
        int maximumEventCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(afterRevision);

        if (maximumEventCount is < 1 or > 100_000)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maximumEventCount),
                "Maximum event count must be between 1 and 100,000.");
        }

        lock (_syncRoot)
        {
            if (afterRevision > _revision)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(afterRevision),
                    "The requested revision is newer than the live feed.");
            }

            long oldestRevision =
                _events.First?.Value.Revision ?? checked(_revision + 1);
            long expectedNextRevision = checked(afterRevision + 1);
            long missedEventCount = Math.Max(
                0,
                oldestRevision - expectedNextRevision);
            long effectiveRevision = Math.Max(
                afterRevision,
                oldestRevision - 1);
            long readThroughRevision = effectiveRevision;
            var results = new List<DiagnosticEvent>(
                Math.Min(maximumEventCount, _events.Count));
            LinkedListNode<FeedEntry>? node = _events.First;

            while (node is not null &&
                   results.Count < maximumEventCount)
            {
                if (node.Value.Revision > effectiveRevision)
                {
                    results.Add(node.Value.DiagnosticEvent);
                    readThroughRevision = node.Value.Revision;
                }

                node = node.Next;
            }

            return new LiveEventFeedSnapshot(
                _revision,
                readThroughRevision,
                missedEventCount,
                results);
        }
    }

    public async ValueTask<long> WaitForChangeAsync(
        long afterRevision,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(afterRevision);
        Task<long> changeTask;

        lock (_syncRoot)
        {
            if (afterRevision > _revision)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(afterRevision),
                    "The requested revision is newer than the live feed.");
            }

            if (_revision > afterRevision)
            {
                return _revision;
            }

            changeTask = _changed.Task;
        }

        return await changeTask
            .WaitAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    private static TaskCompletionSource<long> CreateChangeSource() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed record FeedEntry(
        long Revision,
        DiagnosticEvent DiagnosticEvent);
}
