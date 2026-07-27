namespace SystemIncidentMonitor.Core.Contracts;

public interface IEventIdGenerator
{
    Guid NewEventId();
}
