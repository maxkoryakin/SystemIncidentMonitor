using System.Runtime.CompilerServices;
using System.Text;
using SystemIncidentMonitor.Application.Contracts;
using SystemIncidentMonitor.Application.Models;
using SystemIncidentMonitor.Core.Contracts;
using SystemIncidentMonitor.Core.Models;
using SystemIncidentMonitor.Core.Serialization;

namespace SystemIncidentMonitor.Infrastructure.Persistence;

public sealed class BoundedSessionEventStore :
    IDiagnosticEventStore,
    IDiagnosticEventQueryService
{
    private readonly object _syncRoot = new();
    private readonly LinkedList<SessionEntry> _events = [];
    private readonly HashSet<Guid> _eventIds = [];
    private readonly SqlitePersistenceOptions _options;
    private readonly IClock _clock;
    private long _estimatedBytes;
    private bool _disposed;

    public BoundedSessionEventStore(
        SqlitePersistenceOptions options,
        IClock clock)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(clock);

        _options = options;
        _clock = clock;
    }

    public ValueTask InitializeAsync(
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.CompletedTask;
    }

    public ValueTask AppendBatchAsync(
        IReadOnlyList<DiagnosticEvent> events,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(events);
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_syncRoot)
        {
            foreach (DiagnosticEvent diagnosticEvent in events)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ArgumentNullException.ThrowIfNull(diagnosticEvent);

                if (!_eventIds.Add(diagnosticEvent.EventId))
                {
                    continue;
                }

                string eventJson =
                    DiagnosticEventJsonSerializer.Serialize(
                        diagnosticEvent);
                int byteCount = Encoding.UTF8.GetByteCount(eventJson);
                _events.AddLast(
                    new SessionEntry(diagnosticEvent, byteCount));
                _estimatedBytes += byteCount;
            }

            TrimByAgeCore(
                _clock.UtcNow - _options.SessionMaximumAge);
            TrimByCountCore(_options.SessionEventCapacity);
        }

        return ValueTask.CompletedTask;
    }

    public async IAsyncEnumerable<DiagnosticEvent> QueryAsync(
        DiagnosticEventQuery query,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        ObjectDisposedException.ThrowIf(_disposed, this);

        IReadOnlyList<DiagnosticEvent> results = await Task.Run(
                () => QueryCore(query, cancellationToken),
                cancellationToken)
            .ConfigureAwait(false);

        foreach (DiagnosticEvent diagnosticEvent in results)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return diagnosticEvent;
        }
    }

    public ValueTask<RetentionResult> PurgeAsync(
        RetentionPolicy retentionPolicy,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(retentionPolicy);
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_syncRoot)
        {
            long before = _estimatedBytes;
            int countBefore = _events.Count;

            if (retentionPolicy.MaximumAge.HasValue)
            {
                TrimByAgeCore(
                    _clock.UtcNow -
                    retentionPolicy.MaximumAge.Value);
            }

            if (retentionPolicy.MaximumDatabaseBytes.HasValue)
            {
                while (_estimatedBytes >
                       retentionPolicy.MaximumDatabaseBytes.Value &&
                       _events.First is not null)
                {
                    RemoveFirstCore();
                }
            }

            return ValueTask.FromResult(
                new RetentionResult(
                    countBefore - _events.Count,
                    before,
                    _estimatedBytes));
        }
    }

    public ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return ValueTask.CompletedTask;
        }

        lock (_syncRoot)
        {
            _events.Clear();
            _eventIds.Clear();
            _estimatedBytes = 0;
            _disposed = true;
        }

        return ValueTask.CompletedTask;
    }

    private List<DiagnosticEvent> QueryCore(
        DiagnosticEventQuery query,
        CancellationToken cancellationToken)
    {
        DiagnosticEvent[] snapshot;

        lock (_syncRoot)
        {
            snapshot = _events
                .Select(entry => entry.DiagnosticEvent)
                .ToArray();
        }

        IEnumerable<DiagnosticEvent> filtered = snapshot;

        if (query.FromUtc.HasValue)
        {
            filtered = filtered.Where(
                diagnosticEvent =>
                    diagnosticEvent.TimestampUtc >= query.FromUtc.Value);
        }

        if (query.ToUtc.HasValue)
        {
            filtered = filtered.Where(
                diagnosticEvent =>
                    diagnosticEvent.TimestampUtc <= query.ToUtc.Value);
        }

        if (query.CollectorIds.Count > 0)
        {
            var collectorIds = new HashSet<string>(
                query.CollectorIds,
                StringComparer.Ordinal);
            filtered = filtered.Where(
                diagnosticEvent =>
                    collectorIds.Contains(
                        diagnosticEvent.CollectorId));
        }

        if (query.Categories.Count > 0)
        {
            var categories = query.Categories.ToHashSet();
            filtered = filtered.Where(
                diagnosticEvent =>
                    categories.Contains(diagnosticEvent.Category));
        }

        if (query.Severities.Count > 0)
        {
            var severities = query.Severities.ToHashSet();
            filtered = filtered.Where(
                diagnosticEvent =>
                    severities.Contains(diagnosticEvent.Severity));
        }

        if (query.SearchText is not null)
        {
            filtered = filtered.Where(
                diagnosticEvent =>
                    ContainsSearchText(
                        diagnosticEvent,
                        query.SearchText));
        }

        filtered = query.NewestFirst
            ? filtered
                .OrderByDescending(
                    diagnosticEvent =>
                        diagnosticEvent.TimestampUtc)
                .ThenByDescending(
                    diagnosticEvent =>
                        diagnosticEvent.Sequence ?? long.MinValue)
            : filtered
                .OrderBy(
                    diagnosticEvent =>
                        diagnosticEvent.TimestampUtc)
                .ThenBy(
                    diagnosticEvent =>
                        diagnosticEvent.Sequence ?? long.MinValue);

        var results = new List<DiagnosticEvent>(
            Math.Min(query.Limit, snapshot.Length));

        foreach (DiagnosticEvent diagnosticEvent in filtered)
        {
            cancellationToken.ThrowIfCancellationRequested();
            results.Add(diagnosticEvent);

            if (results.Count == query.Limit)
            {
                break;
            }
        }

        return results;
    }

    private static bool ContainsSearchText(
        DiagnosticEvent diagnosticEvent,
        string searchText) =>
        Contains(diagnosticEvent.EventType, searchText) ||
        Contains(diagnosticEvent.Source, searchText) ||
        Contains(diagnosticEvent.Summary, searchText) ||
        Contains(diagnosticEvent.DetailedDescription, searchText) ||
        Contains(diagnosticEvent.DeviceInstanceId, searchText) ||
        Contains(diagnosticEvent.ServiceName, searchText) ||
        Contains(diagnosticEvent.ProviderName, searchText);

    private static bool Contains(string? value, string searchText) =>
        value?.Contains(
            searchText,
            StringComparison.OrdinalIgnoreCase) == true;

    private void TrimByAgeCore(DateTimeOffset cutoffUtc)
    {
        LinkedListNode<SessionEntry>? node = _events.First;

        while (node is not null)
        {
            LinkedListNode<SessionEntry>? next = node.Next;

            if (node.Value.DiagnosticEvent.TimestampUtc < cutoffUtc)
            {
                RemoveCore(node);
            }

            node = next;
        }
    }

    private void TrimByCountCore(int maximumCount)
    {
        while (_events.Count > maximumCount)
        {
            RemoveFirstCore();
        }
    }

    private void RemoveFirstCore()
    {
        if (_events.First is not null)
        {
            RemoveCore(_events.First);
        }
    }

    private void RemoveCore(LinkedListNode<SessionEntry> node)
    {
        _events.Remove(node);
        _eventIds.Remove(node.Value.DiagnosticEvent.EventId);
        _estimatedBytes -= node.Value.EstimatedBytes;
    }

    private sealed record SessionEntry(
        DiagnosticEvent DiagnosticEvent,
        int EstimatedBytes);
}
