namespace SystemIncidentMonitor.Core.Models;

public static class DiagnosticEventSchema
{
    public const int CurrentVersion = 1;
    public const int MaximumCollectorIdLength = 128;
    public const int MaximumEventTypeLength = 128;
    public const int MaximumSourceLength = 512;
    public const int MaximumSummaryLength = 1_024;
    public const int MaximumDescriptionLength = 8_192;
    public const int MaximumIdentifierLength = 1_024;
    public const int MaximumProviderNameLength = 512;
    public const int MaximumCorrelationPropertyCount = 64;
    public const int MaximumCorrelationKeyLength = 128;
    public const int MaximumCorrelationValueLength = 1_024;
    public const int MaximumRawPayloadBytes = 64 * 1_024;
}
