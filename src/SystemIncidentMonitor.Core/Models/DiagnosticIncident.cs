using System.Collections.ObjectModel;

namespace SystemIncidentMonitor.Core.Models;

public sealed record DiagnosticIncident
{
    public DiagnosticIncident(
        Guid incidentId,
        string description,
        DateTimeOffset markerTimestampUtc,
        DateTimeOffset startTimestampUtc,
        DateTimeOffset endTimestampUtc,
        IncidentStatus status,
        IReadOnlyList<Guid>? eventIds = null)
    {
        if (incidentId == Guid.Empty)
        {
            throw new ArgumentException(
                "Incident ID cannot be empty.",
                nameof(incidentId));
        }

        DateTimeOffset markerUtc = markerTimestampUtc.ToUniversalTime();
        DateTimeOffset startUtc = startTimestampUtc.ToUniversalTime();
        DateTimeOffset endUtc = endTimestampUtc.ToUniversalTime();

        if (startUtc > markerUtc || markerUtc > endUtc)
        {
            throw new ArgumentException(
                "The incident marker must fall within the incident time range.");
        }

        IncidentId = incidentId;
        Description = description?.Trim() ?? string.Empty;
        MarkerTimestampUtc = markerUtc;
        StartTimestampUtc = startUtc;
        EndTimestampUtc = endUtc;
        Status = status;
        EventIds = new ReadOnlyCollection<Guid>(
            eventIds?.ToArray() ?? []);
    }

    public Guid IncidentId { get; }

    public string Description { get; }

    public DateTimeOffset MarkerTimestampUtc { get; }

    public DateTimeOffset StartTimestampUtc { get; }

    public DateTimeOffset EndTimestampUtc { get; }

    public IncidentStatus Status { get; }

    public IReadOnlyList<Guid> EventIds { get; }
}
