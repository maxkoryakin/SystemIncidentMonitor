using System.Collections.ObjectModel;
using SystemIncidentMonitor.Application.Contracts;
using SystemIncidentMonitor.Application.Models;
using SystemIncidentMonitor.Core.Models;

namespace SystemIncidentMonitor.Application.Tests.Fakes;

internal sealed class RecordingEventSink(
    string id,
    DiagnosticEventSinkOptions options) : IDiagnosticEventSink
{
    private readonly object _sync = new();
    private readonly List<IReadOnlyList<DiagnosticEvent>> _batches = [];

    public string Id { get; } = id;

    public DiagnosticEventSinkOptions Options { get; } = options;

    public AsyncCounter HandledBatches { get; } = new();

    public IReadOnlyList<IReadOnlyList<DiagnosticEvent>> Batches
    {
        get
        {
            lock (_sync)
            {
                return new ReadOnlyCollection<
                    IReadOnlyList<DiagnosticEvent>>(
                    _batches
                        .Select(batch =>
                            (IReadOnlyList<DiagnosticEvent>)
                            new ReadOnlyCollection<DiagnosticEvent>(
                                batch.ToArray()))
                        .ToArray());
            }
        }
    }

    public ValueTask HandleBatchAsync(
        IReadOnlyList<DiagnosticEvent> events,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            _batches.Add(
                new ReadOnlyCollection<DiagnosticEvent>(
                    events.ToArray()));
        }

        HandledBatches.Increment();
        return ValueTask.CompletedTask;
    }
}

internal sealed class FailingEventSink(
    string id,
    DiagnosticEventSinkOptions options) : IDiagnosticEventSink
{
    public string Id { get; } = id;

    public DiagnosticEventSinkOptions Options { get; } = options;

    public AsyncCounter Attempts { get; } = new();

    public ValueTask HandleBatchAsync(
        IReadOnlyList<DiagnosticEvent> events,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Attempts.Increment();
        throw new SyntheticSinkException();
    }
}

internal sealed class BlockingEventSink(
    string id,
    DiagnosticEventSinkOptions options) : IDiagnosticEventSink
{
    private readonly TaskCompletionSource<bool> _release =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _isFirstBatch = 1;

    public string Id { get; } = id;

    public DiagnosticEventSinkOptions Options { get; } = options;

    public AsyncCounter EnteredFirstBatch { get; } = new();

    public AsyncCounter HandledBatches { get; } = new();

    public async ValueTask HandleBatchAsync(
        IReadOnlyList<DiagnosticEvent> events,
        CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _isFirstBatch, 0) == 1)
        {
            EnteredFirstBatch.Increment();
            await _release.Task
                .WaitAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        HandledBatches.Increment();
    }

    public void Release() => _release.TrySetResult(true);
}

internal sealed class SyntheticSinkException : Exception
{
}
