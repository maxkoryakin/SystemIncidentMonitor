using SystemIncidentMonitor.Application.Contracts;
using SystemIncidentMonitor.Application.Models;
using SystemIncidentMonitor.Core.Contracts;
using SystemIncidentMonitor.Core.Models;

namespace SystemIncidentMonitor.Application.Services;

public sealed class CollectorHealthStore(IClock clock) :
    ICollectorHealthService,
    ICollectorHealthReporter
{
    private readonly object _sync = new();
    private readonly Dictionary<string, CollectorHealth> _health =
        new(StringComparer.Ordinal);
    private TaskCompletionSource<long> _changed =
        CreateChangeSource();
    private long _revision;

    public CollectorHealthSnapshot GetSnapshot()
    {
        lock (_sync)
        {
            return CreateSnapshot();
        }
    }

    public async ValueTask<CollectorHealthSnapshot> WaitForChangeAsync(
        long afterRevision,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(afterRevision);

        Task<long> changeTask;

        lock (_sync)
        {
            if (afterRevision > _revision)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(afterRevision),
                    "The requested health revision is newer than the current snapshot.");
            }

            if (_revision > afterRevision)
            {
                return CreateSnapshot();
            }

            changeTask = _changed.Task;
        }

        await changeTask.WaitAsync(cancellationToken).ConfigureAwait(false);
        return GetSnapshot();
    }

    internal void Register(IEventCollector collector)
    {
        ArgumentNullException.ThrowIfNull(collector);

        var health = new CollectorHealth(
                collector.Id,
                CollectorStatus.Stopped,
                clock.UtcNow,
                collector.RequiresAdministrator);
        TaskCompletionSource<long> completedSource;
        long revision;

        lock (_sync)
        {
            if (!_health.TryAdd(collector.Id, health))
            {
                throw new InvalidOperationException(
                    $"Collector '{collector.Id}' is already registered.");
            }

            (completedSource, revision) = AdvanceRevision();
        }

        completedSource.TrySetResult(revision);
    }

    internal void SetStatus(
        string collectorId,
        CollectorStatus status,
        int retryAttempt = 0,
        DateTimeOffset? nextRetryUtc = null,
        string? errorCode = null,
        string? sanitizedError = null)
    {
        DateTimeOffset statusChangedUtc = clock.UtcNow;
        Update(
            collectorId,
            current => new CollectorHealth(
                collectorId,
                status,
                statusChangedUtc,
                current.RequiresAdministrator,
                current.LastEventUtc,
                errorCode,
                sanitizedError,
                retryAttempt,
                nextRetryUtc,
                current.DroppedEventCount));
    }

    internal void RecordPublishedEvent(
        string collectorId,
        DateTimeOffset eventTimestampUtc)
    {
        Update(
            collectorId,
            current => new CollectorHealth(
                collectorId,
                current.Status,
                current.StatusChangedUtc,
                current.RequiresAdministrator,
                eventTimestampUtc,
                current.ErrorCode,
                current.SanitizedError,
                current.RetryAttempt,
                current.NextRetryUtc,
                current.DroppedEventCount));
    }

    internal void RecordDroppedEvent(string collectorId)
    {
        Update(
            collectorId,
            current => new CollectorHealth(
                collectorId,
                current.Status,
                current.StatusChangedUtc,
                current.RequiresAdministrator,
                current.LastEventUtc,
                current.ErrorCode,
                current.SanitizedError,
                current.RetryAttempt,
                current.NextRetryUtc,
                checked(current.DroppedEventCount + 1)));
    }

    void ICollectorHealthReporter.ReportRunning(
        string collectorId) =>
        SetStatus(
            collectorId,
            CollectorStatus.Running);

    void ICollectorHealthReporter.ReportDegraded(
        string collectorId,
        string errorCode,
        string sanitizedError)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(sanitizedError);
        SetStatus(
            collectorId,
            CollectorStatus.Degraded,
            errorCode: errorCode,
            sanitizedError: sanitizedError);
    }

    private void Update(
        string collectorId,
        Func<CollectorHealth, CollectorHealth> update)
    {
        TaskCompletionSource<long> completedSource;
        long revision;

        lock (_sync)
        {
            if (!_health.TryGetValue(
                    collectorId,
                    out CollectorHealth? current))
            {
                throw new InvalidOperationException(
                    $"Collector '{collectorId}' is not registered.");
            }

            _health[collectorId] = update(current);
            (completedSource, revision) = AdvanceRevision();
        }

        completedSource.TrySetResult(revision);
    }

    private (
        TaskCompletionSource<long> CompletedSource,
        long Revision)
        AdvanceRevision()
    {
        long revision = checked(++_revision);
        TaskCompletionSource<long> completedSource = _changed;
        _changed = CreateChangeSource();
        return (completedSource, revision);
    }

    private CollectorHealthSnapshot CreateSnapshot() =>
        new(
            _revision,
            _health.Values
                .OrderBy(value => value.CollectorId, StringComparer.Ordinal)
                .ToArray());

    private static TaskCompletionSource<long> CreateChangeSource() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);
}
