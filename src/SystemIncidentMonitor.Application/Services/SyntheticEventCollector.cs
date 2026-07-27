using System.Text.Json;
using System.Threading.Channels;
using SystemIncidentMonitor.Application.Models;
using SystemIncidentMonitor.Core.Contracts;
using SystemIncidentMonitor.Core.Models;

namespace SystemIncidentMonitor.Application.Services;

public sealed class SyntheticEventCollector(
    SyntheticCollectorOptions options,
    IDiagnosticEventNormalizer normalizer) : IEventCollector
{
    private static readonly SyntheticEventTemplate[] Templates =
    [
        new(
            EventCategory.Device,
            DiagnosticSeverity.Notice,
            "synthetic-device-signal",
            "Synthetic device source",
            "A generated device arrival/removal signal was observed."),
        new(
            EventCategory.Process,
            DiagnosticSeverity.Information,
            "synthetic-process-signal",
            "Synthetic process source",
            "A generated application start/exit signal was observed."),
        new(
            EventCategory.Service,
            DiagnosticSeverity.Warning,
            "synthetic-service-signal",
            "Synthetic service source",
            "A generated service status warning was observed."),
        new(
            EventCategory.EventLog,
            DiagnosticSeverity.Information,
            "synthetic-event-log-signal",
            "Synthetic Event Log source",
            "A generated Event Log record was observed."),
        new(
            EventCategory.Application,
            DiagnosticSeverity.Error,
            "synthetic-application-signal",
            "Synthetic application source",
            "A generated application failure signal was observed."),
    ];

    public string Id => "synthetic-demo";

    public string DisplayName => "Synthetic demonstration";

    public bool RequiresAdministrator => false;

    public CollectorStatus Status { get; private set; } =
        CollectorStatus.Stopped;

    public async Task StartAsync(
        ChannelWriter<DiagnosticEvent> writer,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(writer);
        Status = CollectorStatus.Running;
        long sampleNumber = 0;
        using var timer = new PeriodicTimer(options.Interval);

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                for (int index = 0;
                     index < options.EventsPerInterval;
                     index++)
                {
                    sampleNumber = checked(sampleNumber + 1);
                    DiagnosticEvent diagnosticEvent =
                        CreateEvent(sampleNumber);
                    await writer
                        .WriteAsync(
                            diagnosticEvent,
                            cancellationToken)
                        .ConfigureAwait(false);
                }

                if (!await timer
                        .WaitForNextTickAsync(cancellationToken)
                        .ConfigureAwait(false))
                {
                    return;
                }
            }
        }
        finally
        {
            Status = CollectorStatus.Stopped;
        }
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        Status = CollectorStatus.Stopped;
        return ValueTask.CompletedTask;
    }

    private DiagnosticEvent CreateEvent(long sampleNumber)
    {
        SyntheticEventTemplate template =
            Templates[(int)((sampleNumber - 1) % Templates.Length)];
        using JsonDocument document = JsonDocument.Parse(
            $$"""
            {
              "synthetic": true,
              "sampleNumber": {{sampleNumber}}
            }
            """);

        return normalizer.Normalize(
            new DiagnosticEventDraft
            {
                CollectorId = Id,
                Category = template.Category,
                Severity = template.Severity,
                EventType = template.EventType,
                Source = template.Source,
                Summary =
                    $"[Synthetic] {template.Summary}",
                DetailedDescription =
                    "This event was generated locally to exercise the diagnostic pipeline. " +
                    "It does not describe activity observed from Windows.",
                CorrelationProperties =
                    new Dictionary<string, string>
                    {
                        ["synthetic.sample"] =
                            sampleNumber.ToString(
                                System.Globalization.CultureInfo.InvariantCulture),
                    },
                RawPayload = document.RootElement.Clone(),
            });
    }

    private sealed record SyntheticEventTemplate(
        EventCategory Category,
        DiagnosticSeverity Severity,
        string EventType,
        string Source,
        string Summary);
}
