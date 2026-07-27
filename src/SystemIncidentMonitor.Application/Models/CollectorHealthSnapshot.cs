using System.Collections.ObjectModel;
using SystemIncidentMonitor.Core.Models;

namespace SystemIncidentMonitor.Application.Models;

public sealed record CollectorHealthSnapshot
{
    public CollectorHealthSnapshot(
        long revision,
        IReadOnlyList<CollectorHealth> collectors)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(revision);
        ArgumentNullException.ThrowIfNull(collectors);

        Revision = revision;
        Collectors = new ReadOnlyCollection<CollectorHealth>(
            collectors.ToArray());
    }

    public long Revision { get; }

    public IReadOnlyList<CollectorHealth> Collectors { get; }
}
