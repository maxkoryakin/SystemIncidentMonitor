using SystemIncidentMonitor.Application.Contracts;
using SystemIncidentMonitor.Application.Models;

namespace SystemIncidentMonitor.Application.Services;

public sealed class WatchedProcessRegistry : IWatchedProcessRegistry
{
    private readonly object _sync = new();
    private readonly SortedSet<string> _executableNames = new(
        StringComparer.OrdinalIgnoreCase);
    private readonly int _maximumWatchedProcesses;
    private TaskCompletionSource<long> _changed = CreateChangeSource();
    private long _revision;

    public WatchedProcessRegistry(
        WatchedProcessRegistryOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _maximumWatchedProcesses = options.MaximumWatchedProcesses;

        foreach (string executableName in options.InitialExecutableNames)
        {
            if (!TryNormalize(
                    executableName,
                    out string? normalized,
                    out string? error))
            {
                throw new ArgumentException(
                    $"Invalid initial watched process: {error}",
                    nameof(options));
            }

            if (!_executableNames.Add(normalized!))
            {
                throw new ArgumentException(
                    "The initial watched-process list contains a duplicate executable name.",
                    nameof(options));
            }
        }

        if (_executableNames.Count > _maximumWatchedProcesses)
        {
            throw new ArgumentException(
                "The initial watched-process list exceeds the configured limit.",
                nameof(options));
        }
    }

    public WatchedProcessSnapshot GetSnapshot()
    {
        lock (_sync)
        {
            return CreateSnapshot();
        }
    }

    public async ValueTask<WatchedProcessSnapshot> WaitForChangeAsync(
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
                    "The requested revision is newer than the registry.");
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

    public bool TryAdd(
        string executableName,
        out string? normalizedExecutableName,
        out string? validationError)
    {
        if (!TryNormalize(
                executableName,
                out normalizedExecutableName,
                out validationError))
        {
            return false;
        }

        TaskCompletionSource<long>? completedSource = null;
        long revision = 0;

        lock (_sync)
        {
            if (_executableNames.Contains(normalizedExecutableName!))
            {
                validationError =
                    "That executable is already being watched.";
                return false;
            }

            if (_executableNames.Count >= _maximumWatchedProcesses)
            {
                validationError =
                    $"No more than {_maximumWatchedProcesses} executables can be watched at once.";
                return false;
            }

            _executableNames.Add(normalizedExecutableName!);
            (completedSource, revision) = AdvanceRevision();
        }

        completedSource.TrySetResult(revision);
        validationError = null;
        return true;
    }

    public bool Remove(string executableName)
    {
        if (!TryNormalize(
                executableName,
                out string? normalized,
                out _))
        {
            return false;
        }

        TaskCompletionSource<long>? completedSource = null;
        long revision = 0;

        lock (_sync)
        {
            if (!_executableNames.Remove(normalized!))
            {
                return false;
            }

            (completedSource, revision) = AdvanceRevision();
        }

        completedSource.TrySetResult(revision);
        return true;
    }

    private static bool TryNormalize(
        string executableName,
        out string? normalized,
        out string? validationError)
    {
        normalized = null;

        if (string.IsNullOrWhiteSpace(executableName))
        {
            validationError = "Enter an executable name, such as notepad.exe.";
            return false;
        }

        string candidate = executableName.Trim();

        if (candidate.Length > 260 ||
            candidate.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            candidate.Any(char.IsControl) ||
            !string.Equals(
                Path.GetFileName(candidate),
                candidate,
                StringComparison.Ordinal))
        {
            validationError =
                "Enter only a Windows executable name, not a folder path.";
            return false;
        }

        if (!candidate.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            candidate += ".exe";
        }

        normalized = candidate;
        validationError = null;
        return true;
    }

    private WatchedProcessSnapshot CreateSnapshot() =>
        new(
            _revision,
            _executableNames.ToArray());

    private (TaskCompletionSource<long> Source, long Revision)
        AdvanceRevision()
    {
        long revision = checked(++_revision);
        TaskCompletionSource<long> source = _changed;
        _changed = CreateChangeSource();
        return (source, revision);
    }

    private static TaskCompletionSource<long> CreateChangeSource() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);
}
