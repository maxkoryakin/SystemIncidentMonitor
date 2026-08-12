namespace SystemIncidentMonitor.Application.Contracts;

public interface ICollectorHealthReporter
{
    void ReportRunning(string collectorId);

    void ReportDegraded(
        string collectorId,
        string errorCode,
        string sanitizedError);
}
