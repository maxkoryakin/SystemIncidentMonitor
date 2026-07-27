namespace SystemIncidentMonitor.Application.Tests.Fakes;

internal sealed class AsyncCounter
{
    private readonly object _sync = new();
    private readonly List<Waiter> _waiters = [];
    private int _value;

    public int Value
    {
        get
        {
            lock (_sync)
            {
                return _value;
            }
        }
    }

    public void Increment()
    {
        List<Waiter> completed;

        lock (_sync)
        {
            _value = checked(_value + 1);
            completed = _waiters
                .Where(waiter => waiter.Target <= _value)
                .ToList();
            _waiters.RemoveAll(waiter => waiter.Target <= _value);
        }

        foreach (Waiter waiter in completed)
        {
            waiter.Completion.TrySetResult(true);
        }
    }

    public Task WaitForAsync(
        int target,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(target);

        Task task;

        lock (_sync)
        {
            if (_value >= target)
            {
                return Task.CompletedTask;
            }

            var completion = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            _waiters.Add(new Waiter(target, completion));
            task = completion.Task;
        }

        return task.WaitAsync(cancellationToken);
    }

    private sealed record Waiter(
        int Target,
        TaskCompletionSource<bool> Completion);
}
