using System.Collections.ObjectModel;
using SystemIncidentMonitor.Application.Contracts;

namespace SystemIncidentMonitor.Application.Tests.Fakes;

internal sealed class ControlledAsyncDelay : IAsyncDelay
{
    private readonly object _sync = new();
    private readonly List<DelayRequest> _requests = [];

    public AsyncCounter Requested { get; } = new();

    public IReadOnlyList<TimeSpan> Durations
    {
        get
        {
            lock (_sync)
            {
                return new ReadOnlyCollection<TimeSpan>(
                    _requests
                        .Select(request => request.Duration)
                        .ToArray());
            }
        }
    }

    public async ValueTask DelayAsync(
        TimeSpan delay,
        CancellationToken cancellationToken)
    {
        var completion = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        lock (_sync)
        {
            _requests.Add(new DelayRequest(delay, completion));
        }

        Requested.Increment();
        await completion.Task
            .WaitAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public void Release(int requestIndex)
    {
        TaskCompletionSource<bool> completion;

        lock (_sync)
        {
            completion = _requests[requestIndex].Completion;
        }

        completion.TrySetResult(true);
    }

    private sealed record DelayRequest(
        TimeSpan Duration,
        TaskCompletionSource<bool> Completion);
}
