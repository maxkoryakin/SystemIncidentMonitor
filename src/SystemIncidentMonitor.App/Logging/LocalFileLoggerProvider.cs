using System.IO;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace SystemIncidentMonitor.App.Logging;

public sealed class LocalFileLoggerProvider :
    ILoggerProvider,
    IAsyncDisposable
{
    private const int DefaultCapacity = 2_048;
    private const int DefaultRetainedFileCount = 10;
    private const long DefaultMaximumFileBytes = 5 * 1024 * 1024;

    private readonly Channel<LocalLogEntry> _entries;
    private readonly RollingLogWriter _writer;
    private readonly Task _writerTask;
    private long _droppedEntryCount;
    private int _completionRequested;

    public LocalFileLoggerProvider(
        string logDirectory,
        int capacity = DefaultCapacity,
        int retainedFileCount = DefaultRetainedFileCount,
        long maximumFileBytes = DefaultMaximumFileBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logDirectory);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(retainedFileCount);
        ArgumentOutOfRangeException.ThrowIfLessThan(
            maximumFileBytes,
            64 * 1024);

        _entries = Channel.CreateBounded<LocalLogEntry>(
            new BoundedChannelOptions(capacity)
            {
                AllowSynchronousContinuations = false,
                FullMode = BoundedChannelFullMode.Wait,
                SingleReader = true,
                SingleWriter = false,
            });

        _writer = new RollingLogWriter(
            logDirectory,
            maximumFileBytes,
            retainedFileCount);
        _writerTask = Task.Run(WriteEntriesAsync);
    }

    public ILogger CreateLogger(string categoryName) =>
        new LocalFileLogger(categoryName, this);

    public async Task FlushAsync(CancellationToken cancellationToken = default)
    {
        RequestCompletion();
        await _writerTask.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    public void Dispose()
    {
        RequestCompletion();
        GC.SuppressFinalize(this);
    }

    public async ValueTask DisposeAsync()
    {
        RequestCompletion();
        await _writerTask.ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }

    internal void Enqueue(LocalLogEntry entry)
    {
        if (Volatile.Read(ref _completionRequested) != 0)
        {
            return;
        }

        if (!_entries.Writer.TryWrite(entry))
        {
            Interlocked.Increment(ref _droppedEntryCount);
        }
    }

    private void RequestCompletion()
    {
        if (Interlocked.Exchange(ref _completionRequested, 1) == 0)
        {
            _entries.Writer.TryComplete();
        }
    }

    private async Task WriteEntriesAsync()
    {
        try
        {
            while (await _entries.Reader.WaitToReadAsync().ConfigureAwait(false))
            {
                long droppedEntries =
                    Interlocked.Exchange(ref _droppedEntryCount, 0);

                if (droppedEntries > 0)
                {
                    await _writer.WriteLineAsync(
                            FormatDroppedEntryWarning(droppedEntries),
                            CancellationToken.None)
                        .ConfigureAwait(false);
                }

                while (_entries.Reader.TryRead(out LocalLogEntry entry))
                {
                    await _writer.WriteLineAsync(
                            FormatEntry(entry),
                            CancellationToken.None)
                        .ConfigureAwait(false);
                }

                await _writer.FlushAsync(CancellationToken.None)
                    .ConfigureAwait(false);
            }

            long finalDroppedEntries =
                Interlocked.Exchange(ref _droppedEntryCount, 0);

            if (finalDroppedEntries > 0)
            {
                await _writer.WriteLineAsync(
                        FormatDroppedEntryWarning(finalDroppedEntries),
                        CancellationToken.None)
                    .ConfigureAwait(false);
                await _writer.FlushAsync(CancellationToken.None)
                    .ConfigureAwait(false);
            }
        }
        catch (IOException)
        {
            // Internal logging must not terminate the application.
        }
        catch (UnauthorizedAccessException)
        {
            // Internal logging must not terminate the application.
        }
        finally
        {
            RequestCompletion();

            try
            {
                await _writer.DisposeAsync().ConfigureAwait(false);
            }
            catch (IOException)
            {
                // Internal logging must not terminate the application.
            }
            catch (UnauthorizedAccessException)
            {
                // Internal logging must not terminate the application.
            }
        }
    }

    private static string FormatEntry(LocalLogEntry entry)
    {
        string eventName = string.IsNullOrWhiteSpace(entry.EventId.Name)
            ? "-"
            : entry.EventId.Name;

        string category = LocalLogSanitizer.Sanitize(entry.Category);
        string sanitizedEventName = LocalLogSanitizer.Sanitize(eventName);
        string message = LocalLogSanitizer.Sanitize(entry.Message);

        return FormattableString.Invariant(
            $"{entry.TimestampUtc:O} [{entry.Level}] {category} ({entry.EventId.Id}:{sanitizedEventName}) {message}");
    }

    private static string FormatDroppedEntryWarning(long droppedEntries) =>
        FormattableString.Invariant(
            $"{DateTimeOffset.UtcNow:O} [Warning] InternalLogging (0:-) {droppedEntries} internal log entries were dropped because the bounded logging queue was full.");
}
