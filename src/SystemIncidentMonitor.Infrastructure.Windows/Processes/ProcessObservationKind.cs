namespace SystemIncidentMonitor.Infrastructure.Windows.Processes;

public enum ProcessObservationKind
{
    Present = 0,
    Started = 1,
    Exited = 2,
    ResponsivenessChanged = 3,
    SourceDegraded = 4,
}
