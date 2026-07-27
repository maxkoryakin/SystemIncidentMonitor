using SystemIncidentMonitor.Core.Contracts;

namespace SystemIncidentMonitor.Application.Services;

public sealed class Version7EventIdGenerator : IEventIdGenerator
{
    public Guid NewEventId() => Guid.CreateVersion7();
}
