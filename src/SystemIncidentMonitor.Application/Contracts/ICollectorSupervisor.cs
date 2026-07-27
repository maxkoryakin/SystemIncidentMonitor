namespace SystemIncidentMonitor.Application.Contracts;

public interface ICollectorSupervisor
{
    bool IsRunning { get; }

    IReadOnlyList<string> CollectorIds { get; }
}
