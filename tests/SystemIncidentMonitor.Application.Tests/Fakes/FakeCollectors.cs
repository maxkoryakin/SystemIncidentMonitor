using System.Threading.Channels;
using SystemIncidentMonitor.Core.Contracts;
using SystemIncidentMonitor.Core.Models;

namespace SystemIncidentMonitor.Application.Tests.Fakes;

internal abstract class FakeCollectorBase(
    string id,
    string displayName) : IEventCollector
{
    private int _status = (int)CollectorStatus.Stopped;

    public string Id { get; } = id;

    public string DisplayName { get; } = displayName;

    public bool RequiresAdministrator => false;

    public CollectorStatus Status =>
        (CollectorStatus)Volatile.Read(ref _status);

    public AsyncCounter Starts { get; } = new();

    public AsyncCounter Stops { get; } = new();

    public abstract Task StartAsync(
        ChannelWriter<DiagnosticEvent> writer,
        CancellationToken cancellationToken);

    public virtual Task StopAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        SetStatus(CollectorStatus.Stopped);
        Stops.Increment();
        return Task.CompletedTask;
    }

    public virtual ValueTask DisposeAsync()
    {
        SetStatus(CollectorStatus.Stopped);
        return ValueTask.CompletedTask;
    }

    protected void MarkStarted()
    {
        SetStatus(CollectorStatus.Running);
        Starts.Increment();
    }

    protected void SetStatus(CollectorStatus status) =>
        Volatile.Write(ref _status, (int)status);
}

internal sealed class SteadyFakeCollector(
    string id,
    DiagnosticEvent diagnosticEvent)
    : FakeCollectorBase(id, "Steady fake collector")
{
    public AsyncCounter Published { get; } = new();

    public override async Task StartAsync(
        ChannelWriter<DiagnosticEvent> writer,
        CancellationToken cancellationToken)
    {
        MarkStarted();
        await writer
            .WriteAsync(diagnosticEvent, cancellationToken)
            .ConfigureAwait(false);
        Published.Increment();

        try
        {
            await Task.Delay(
                    Timeout.InfiniteTimeSpan,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            SetStatus(CollectorStatus.Stopped);
        }
    }
}

internal sealed class BurstFakeCollector(
    string id,
    IReadOnlyList<DiagnosticEvent> events)
    : FakeCollectorBase(id, "Burst fake collector")
{
    public AsyncCounter Published { get; } = new();

    public override async Task StartAsync(
        ChannelWriter<DiagnosticEvent> writer,
        CancellationToken cancellationToken)
    {
        MarkStarted();

        foreach (DiagnosticEvent diagnosticEvent in events)
        {
            await writer
                .WriteAsync(diagnosticEvent, cancellationToken)
                .ConfigureAwait(false);
            Published.Increment();
        }

        try
        {
            await Task.Delay(
                    Timeout.InfiniteTimeSpan,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            SetStatus(CollectorStatus.Stopped);
        }
    }
}

internal sealed class FaultingFakeCollector(string id)
    : FakeCollectorBase(id, "Faulting fake collector")
{
    public override Task StartAsync(
        ChannelWriter<DiagnosticEvent> writer,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        MarkStarted();
        SetStatus(CollectorStatus.Failed);
        return Task.FromException(
            new SyntheticCollectorException());
    }
}

internal sealed class HangingFakeCollector(
    string id,
    bool releaseOnStop)
    : FakeCollectorBase(id, "Hanging fake collector")
{
    private readonly TaskCompletionSource<bool> _release =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public AsyncCounter StopInvoked { get; } = new();

    public override async Task StartAsync(
        ChannelWriter<DiagnosticEvent> writer,
        CancellationToken cancellationToken)
    {
        MarkStarted();
        await _release.Task.ConfigureAwait(false);
        SetStatus(CollectorStatus.Stopped);
    }

    public override Task StopAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Stops.Increment();
        StopInvoked.Increment();

        if (releaseOnStop)
        {
            Release();
        }

        return Task.CompletedTask;
    }

    public void Release() => _release.TrySetResult(true);

    public override ValueTask DisposeAsync()
    {
        Release();
        return base.DisposeAsync();
    }
}

internal sealed class CancellationObservingFakeCollector(string id)
    : FakeCollectorBase(id, "Cancellation-aware fake collector")
{
    public AsyncCounter CancellationObserved { get; } = new();

    public override async Task StartAsync(
        ChannelWriter<DiagnosticEvent> writer,
        CancellationToken cancellationToken)
    {
        MarkStarted();

        try
        {
            await Task.Delay(
                    Timeout.InfiniteTimeSpan,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            CancellationObserved.Increment();
            throw;
        }
        finally
        {
            SetStatus(CollectorStatus.Stopped);
        }
    }
}

internal sealed class SyntheticCollectorException : Exception
{
}
