using System.Diagnostics.Eventing.Reader;
using System.Security;

namespace SystemIncidentMonitor.Infrastructure.Windows.EventLogs;

public sealed class WindowsEventLogSubscription :
    IWindowsEventLogSubscription
{
    private readonly object _lifecycleSync = new();
    private readonly EventLogSubscriptionDefinition _definition;
    private EventLogWatcher? _watcher;
    private Action<IWindowsEventLogRecord>? _publish;
    private TaskCompletionSource<EventLogSubscriptionFailure>?
        _failureSource;
    private bool _disposed;
    private long _rejectedCallbackCount;

    public WindowsEventLogSubscription(
        EventLogSubscriptionDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        _definition = definition;
    }

    public int ActiveWatcherCount
    {
        get
        {
            lock (_lifecycleSync)
            {
                return _watcher is null ? 0 : 1;
            }
        }
    }

    public long RejectedCallbackCount =>
        Interlocked.Read(ref _rejectedCallbackCount);

    public Task StartAsync(
        Action<IWindowsEventLogRecord> publish,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(publish);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_lifecycleSync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_watcher is not null)
            {
                return Task.CompletedTask;
            }

            EventLogWatcher? createdWatcher = null;

            try
            {
                using (var configuration =
                       new EventLogConfiguration(
                           _definition.ChannelName))
                {
                    if (!configuration.IsEnabled)
                    {
                        throw new EventLogSubscriptionException(
                            new EventLogSubscriptionFailure(
                                "channel-disabled",
                                "The configured Event Log channel is disabled in Windows.",
                                retryable: false));
                    }
                }

                var query = new EventLogQuery(
                    _definition.ChannelName,
                    PathType.LogName,
                    _definition.XPathQuery)
                {
                    ReverseDirection = false,
                    TolerateQueryErrors = false,
                };

                try
                {
                    using var validationReader =
                        new EventLogReader(query);
                    using EventRecord? validationRecord =
                        validationReader.ReadEvent(TimeSpan.Zero);
                }
                catch (EventLogException exception)
                    when (exception.GetType() ==
                          typeof(EventLogException))
                {
                    throw new EventLogSubscriptionException(
                        new EventLogSubscriptionFailure(
                            "query-invalid",
                            "The configured Event Log XPath query is invalid.",
                            retryable: false),
                        exception);
                }

                createdWatcher = new EventLogWatcher(
                    query,
                    bookmark: null,
                    readExistingEvents: false);
                _publish = publish;
                _failureSource =
                    new TaskCompletionSource<
                        EventLogSubscriptionFailure>(
                        TaskCreationOptions
                            .RunContinuationsAsynchronously);
                createdWatcher.EventRecordWritten +=
                    OnEventRecordWritten;
                createdWatcher.Enabled = true;
                _watcher = createdWatcher;
                return Task.CompletedTask;
            }
            catch (EventLogSubscriptionException)
            {
                CleanupFailedStart(createdWatcher);
                throw;
            }
            catch (Exception exception)
            {
                CleanupFailedStart(createdWatcher);
                throw new EventLogSubscriptionException(
                    MapFailure(exception),
                    exception);
            }
        }
    }

    public async Task<EventLogSubscriptionFailure>
        WaitForFailureAsync(
            CancellationToken cancellationToken)
    {
        Task<EventLogSubscriptionFailure> failureTask;

        lock (_lifecycleSync)
        {
            failureTask = (_failureSource ??
                throw new InvalidOperationException(
                    "The Event Log subscription is not active."))
                .Task;
        }

        return await failureTask
            .WaitAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EventLogWatcher? watcher;

        lock (_lifecycleSync)
        {
            watcher = _watcher;
            _watcher = null;
            _publish = null;
            _failureSource = null;
        }

        if (watcher is null)
        {
            return Task.CompletedTask;
        }

        Exception? stopFailure = null;

        try
        {
            watcher.Enabled = false;
        }
        catch (Exception exception)
        {
            stopFailure = exception;
        }
        finally
        {
            watcher.EventRecordWritten -=
                OnEventRecordWritten;

            try
            {
                watcher.Dispose();
            }
            catch (Exception exception)
            {
                stopFailure ??= exception;
            }
        }

        if (stopFailure is not null)
        {
            throw new EventLogSubscriptionException(
                new EventLogSubscriptionFailure(
                    "watcher-stop-failed",
                    "The Event Log watcher could not release all resources cleanly.",
                    retryable: true),
                stopFailure);
        }

        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        lock (_lifecycleSync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        await StopAsync(CancellationToken.None)
            .ConfigureAwait(false);
    }

    private void OnEventRecordWritten(
        object? sender,
        EventRecordWrittenEventArgs eventArgs)
    {
        _ = sender;

#pragma warning disable CA1031 // Exceptions cannot escape the watcher callback.
        try
        {
            if (eventArgs.EventException is Exception exception)
            {
                eventArgs.EventRecord?.Dispose();
                _failureSource?.TrySetResult(
                    MapFailure(exception));
                return;
            }

            EventRecord? eventRecord = eventArgs.EventRecord;

            if (eventRecord is null)
            {
                return;
            }

            var wrappedRecord =
                new WindowsEventLogRecord(eventRecord);
            Action<IWindowsEventLogRecord>? publish = _publish;

            if (publish is null)
            {
                wrappedRecord.Dispose();
                return;
            }

            try
            {
                publish(wrappedRecord);
            }
            catch
            {
                wrappedRecord.Dispose();
                Interlocked.Increment(
                    ref _rejectedCallbackCount);
            }
        }
        catch
        {
            eventArgs.EventRecord?.Dispose();
            Interlocked.Increment(
                ref _rejectedCallbackCount);
        }
#pragma warning restore CA1031
    }

    private void CleanupFailedStart(
        EventLogWatcher? watcher)
    {
        _publish = null;
        _failureSource = null;

        if (watcher is null)
        {
            return;
        }

        watcher.EventRecordWritten -= OnEventRecordWritten;
        watcher.Dispose();
    }

    private static EventLogSubscriptionFailure MapFailure(
        Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception switch
        {
            UnauthorizedAccessException or SecurityException =>
                new(
                    "channel-access-denied",
                    "Windows denied access to the configured Event Log channel.",
                    retryable: false),
            EventLogNotFoundException =>
                new(
                    "channel-missing",
                    "The configured Event Log channel is not available on this computer.",
                    retryable: false),
            EventLogInvalidDataException or ArgumentException =>
                new(
                    "query-invalid",
                    "The configured Event Log XPath query is invalid.",
                    retryable: false),
            _ =>
                new(
                    "watcher-failed",
                    "The Event Log watcher stopped unexpectedly and will use bounded retry.",
                    retryable: true),
        };
    }
}
