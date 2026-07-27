using System.Globalization;
using System.Text;
using System.Text.Json;
using SystemIncidentMonitor.Core.Models;

namespace SystemIncidentMonitor.App.ViewModels.Pages;

public sealed class TimelineEventViewModel
{
    private static readonly JsonSerializerOptions DisplayJsonOptions =
        new()
        {
            WriteIndented = true,
        };

    public TimelineEventViewModel(DiagnosticEvent diagnosticEvent)
    {
        ArgumentNullException.ThrowIfNull(diagnosticEvent);

        EventId = diagnosticEvent.EventId;
        TimestampLocal = diagnosticEvent.TimestampLocal;
        TimestampDisplay = diagnosticEvent.TimestampLocal.ToString(
            "HH:mm:ss.fff",
            CultureInfo.CurrentCulture);
        Severity = diagnosticEvent.Severity;
        Category = diagnosticEvent.Category;
        Source = diagnosticEvent.Source;
        Summary = diagnosticEvent.Summary;
        EventType = diagnosticEvent.EventType;
        CollectorId = diagnosticEvent.CollectorId;
        DetailsText = CreateDetailsText(diagnosticEvent);
        RawPayloadText = diagnosticEvent.RawPayload.HasValue
            ? JsonSerializer.Serialize(
                diagnosticEvent.RawPayload.Value,
                DisplayJsonOptions)
            : "No structured raw payload.";
    }

    public Guid EventId { get; }

    public DateTimeOffset TimestampLocal { get; }

    public string TimestampDisplay { get; }

    public DiagnosticSeverity Severity { get; }

    public EventCategory Category { get; }

    public string Source { get; }

    public string Summary { get; }

    public string EventType { get; }

    public string CollectorId { get; }

    public string DetailsText { get; }

    public string RawPayloadText { get; }

    private static string CreateDetailsText(
        DiagnosticEvent diagnosticEvent)
    {
        var builder = new StringBuilder();
        builder.AppendLine(diagnosticEvent.DetailedDescription);
        builder.AppendLine();
        builder.Append("Event ID: ");
        builder.AppendLine(diagnosticEvent.EventId.ToString("D"));
        builder.Append("Collector: ");
        builder.AppendLine(diagnosticEvent.CollectorId);
        builder.Append("Event type: ");
        builder.AppendLine(diagnosticEvent.EventType);
        builder.Append("UTC time: ");
        builder.AppendLine(
            diagnosticEvent.TimestampUtc.ToString(
                "O",
                CultureInfo.InvariantCulture));

        if (diagnosticEvent.CorrelationProperties.Count > 0)
        {
            builder.AppendLine("Correlation properties:");

            foreach ((string key, string value) in
                     diagnosticEvent.CorrelationProperties
                         .OrderBy(
                             pair => pair.Key,
                             StringComparer.Ordinal))
            {
                builder.Append("  ");
                builder.Append(key);
                builder.Append(": ");
                builder.AppendLine(value);
            }
        }

        return builder.ToString().TrimEnd();
    }
}
