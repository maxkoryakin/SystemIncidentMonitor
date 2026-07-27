using System.IO;
using System.Text;

namespace SystemIncidentMonitor.App.Logging;

internal sealed class RollingLogWriter(
    string logDirectory,
    long maximumFileBytes,
    int retainedFileCount) : IAsyncDisposable
{
    private static readonly Encoding LogEncoding = new UTF8Encoding(false);

    private StreamWriter? _writer;
    private long _currentFileBytes;
    private int _fileSequence;

    public async Task WriteLineAsync(
        string value,
        CancellationToken cancellationToken)
    {
        long lineBytes =
            LogEncoding.GetByteCount(value) + Environment.NewLine.Length;

        if (_writer is null ||
            _currentFileBytes + lineBytes > maximumFileBytes)
        {
            await OpenNextFileAsync(cancellationToken).ConfigureAwait(false);
        }

        StreamWriter writer = _writer ??
            throw new InvalidOperationException("The log writer was not opened.");

        await writer.WriteLineAsync(value.AsMemory(), cancellationToken)
            .ConfigureAwait(false);
        _currentFileBytes += lineBytes;
    }

    public Task FlushAsync(CancellationToken cancellationToken) =>
        _writer?.FlushAsync(cancellationToken) ?? Task.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        if (_writer is not null)
        {
            await _writer.DisposeAsync().ConfigureAwait(false);
            _writer = null;
        }
    }

    private async Task OpenNextFileAsync(CancellationToken cancellationToken)
    {
        if (_writer is not null)
        {
            await _writer.DisposeAsync().ConfigureAwait(false);
        }

        Directory.CreateDirectory(logDirectory);

        string fileName = FormattableString.Invariant(
            $"internal-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmssfff}-{Environment.ProcessId}-{_fileSequence++:D3}.log");
        string filePath = Path.Combine(logDirectory, fileName);

        var stream = new FileStream(
            filePath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.Read,
            bufferSize: 4_096,
            FileOptions.Asynchronous | FileOptions.SequentialScan);

        _writer = new StreamWriter(stream, LogEncoding);
        _currentFileBytes = 0;

        DeleteExpiredFiles(filePath);
        await _writer.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private void DeleteExpiredFiles(string currentFilePath)
    {
        try
        {
            FileInfo[] expiredFiles = new DirectoryInfo(logDirectory)
                .EnumerateFiles("internal-*.log", SearchOption.TopDirectoryOnly)
                .Where(
                    file => !string.Equals(
                        file.FullName,
                        currentFilePath,
                        StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(file => file.LastWriteTimeUtc)
                .Skip(Math.Max(0, retainedFileCount - 1))
                .ToArray();

            foreach (FileInfo file in expiredFiles)
            {
                file.Delete();
            }
        }
        catch (IOException)
        {
            // Retention will be attempted again when the next file opens.
        }
        catch (UnauthorizedAccessException)
        {
            // Retention will be attempted again when the next file opens.
        }
    }
}
