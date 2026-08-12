using System.Collections.ObjectModel;

namespace SystemIncidentMonitor.Application.Models;

public sealed record WatchedProcessSnapshot
{
    public WatchedProcessSnapshot(
        long revision,
        IReadOnlyList<string> executableNames)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(revision);
        ArgumentNullException.ThrowIfNull(executableNames);

        Revision = revision;
        ExecutableNames = new ReadOnlyCollection<string>(
            executableNames.ToArray());
    }

    public long Revision { get; }

    public IReadOnlyList<string> ExecutableNames { get; }
}
