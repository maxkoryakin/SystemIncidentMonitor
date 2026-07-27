namespace SystemIncidentMonitor.Application.Models;

public sealed record ExportFieldSelection(
    bool IncludeDetailedDescription,
    bool IncludeDeviceIdentifiers,
    bool IncludeProcessIdentifiers,
    bool IncludeServiceNames,
    bool IncludeProviderMetadata,
    bool IncludeCorrelationProperties,
    bool IncludeRawPayload)
{
    public static ExportFieldSelection PrivacySafeDefault { get; } =
        new(
            IncludeDetailedDescription: true,
            IncludeDeviceIdentifiers: true,
            IncludeProcessIdentifiers: true,
            IncludeServiceNames: true,
            IncludeProviderMetadata: true,
            IncludeCorrelationProperties: true,
            IncludeRawPayload: false);
}
