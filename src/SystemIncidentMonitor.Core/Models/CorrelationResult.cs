using System.Collections.ObjectModel;

namespace SystemIncidentMonitor.Core.Models;

public sealed record CorrelationResult
{
    public CorrelationResult(
        Guid correlationId,
        string ruleId,
        CorrelationConfidence confidence,
        IReadOnlyList<Guid> contributingEventIds,
        string explanation,
        TimeSpan timeWindow,
        IReadOnlyList<string>? possibleInterpretations = null)
    {
        if (correlationId == Guid.Empty)
        {
            throw new ArgumentException(
                "Correlation ID cannot be empty.",
                nameof(correlationId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(ruleId);
        ArgumentNullException.ThrowIfNull(contributingEventIds);
        ArgumentException.ThrowIfNullOrWhiteSpace(explanation);

        if (contributingEventIds.Count == 0)
        {
            throw new ArgumentException(
                "At least one contributing event is required.",
                nameof(contributingEventIds));
        }

        if (timeWindow <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(timeWindow),
                "The correlation time window must be positive.");
        }

        CorrelationId = correlationId;
        RuleId = ruleId.Trim();
        Confidence = confidence;
        ContributingEventIds = new ReadOnlyCollection<Guid>(
            contributingEventIds.ToArray());
        Explanation = explanation.Trim();
        TimeWindow = timeWindow;
        PossibleInterpretations = new ReadOnlyCollection<string>(
            possibleInterpretations?
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Select(value => value.Trim())
                .ToArray() ?? []);
    }

    public Guid CorrelationId { get; }

    public string RuleId { get; }

    public CorrelationConfidence Confidence { get; }

    public IReadOnlyList<Guid> ContributingEventIds { get; }

    public string Explanation { get; }

    public TimeSpan TimeWindow { get; }

    public IReadOnlyList<string> PossibleInterpretations { get; }
}
