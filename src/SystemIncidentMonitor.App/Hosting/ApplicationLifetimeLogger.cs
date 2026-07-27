using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace SystemIncidentMonitor.App.Hosting;

internal sealed class ApplicationLifetimeLogger(
    ILogger<ApplicationLifetimeLogger> logger) : IHostedService
{
    private static readonly Action<ILogger, Exception?> HostStarted =
        LoggerMessage.Define(
            LogLevel.Information,
            new EventId(1, nameof(HostStarted)),
            "Application host started.");

    private static readonly Action<ILogger, Exception?> HostStopping =
        LoggerMessage.Define(
            LogLevel.Information,
            new EventId(2, nameof(HostStopping)),
            "Application host stopping.");

    public Task StartAsync(CancellationToken cancellationToken)
    {
        HostStarted(logger, null);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        HostStopping(logger, null);
        return Task.CompletedTask;
    }
}
