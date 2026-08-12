using System.Text.Json;
using SystemIncidentMonitor.Application.Models;
using SystemIncidentMonitor.Application.Services;
using SystemIncidentMonitor.Core.Models;
using SystemIncidentMonitor.Core.Services;
using Xunit;

namespace SystemIncidentMonitor.Application.Tests.Services;

public sealed class PrivacyRedactionServiceTests
{
    [Fact]
    public void RedactTextRemovesCommonSensitiveValues()
    {
        PrivacyRedactionService service = CreateService();
        const string Input =
            @"C:\Users\Alice\Documents\case.txt alice@example.test " +
            @"192.168.10.12 fe80::1 https://example.test/private " +
            @"\\server\share\case.txt WORKSTATION-7 Alice";

        string result = service.RedactText(
            Input,
            RedactionPurpose.Persistence);

        Assert.DoesNotContain("Alice", result, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("example.test", result, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("192.168.10.12", result, StringComparison.Ordinal);
        Assert.DoesNotContain("fe80::1", result, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("WORKSTATION-7", result, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("[redacted-user-path]", result, StringComparison.Ordinal);
        Assert.Contains("[redacted-email]", result, StringComparison.Ordinal);
        Assert.Contains("[redacted-ip]", result, StringComparison.Ordinal);
        Assert.Contains("[redacted-url]", result, StringComparison.Ordinal);
        Assert.Contains("[redacted-network-path]", result, StringComparison.Ordinal);
    }

    [Fact]
    public void RedactPreservesIdentityAndRedactsNestedRawStrings()
    {
        var normalizer = new DiagnosticEventNormalizer(
            new SystemClock(),
            new Version7EventIdGenerator());
        PrivacyRedactionService service = CreateService(normalizer);
        Guid sessionId = Guid.NewGuid();
        DiagnosticEvent original = normalizer.Normalize(
            new DiagnosticEventDraft
            {
                CollectorId = "test-collector",
                Category = EventCategory.EventLog,
                Severity = DiagnosticSeverity.Warning,
                EventType = "test-event",
                Source = "WORKSTATION-7",
                Summary = @"Failure in C:\Users\Alice\case.txt",
                DetailedDescription = "Contact alice@example.test.",
                CorrelationProperties =
                    new Dictionary<string, string>
                    {
                        ["test.address"] = "192.168.10.12",
                    },
                RawPayload = JsonSerializer.SerializeToElement(
                    new
                    {
                        nested = new
                        {
                            path = @"C:\Users\Alice\case.txt",
                        },
                    }),
            }).WithPipelineIdentity(sessionId, 7);

        DiagnosticEvent result = service.Redact(
            original,
            RedactionPurpose.Export);

        Assert.Equal(original.EventId, result.EventId);
        Assert.Equal(sessionId, result.SessionId);
        Assert.Equal(7, result.Sequence);
        Assert.DoesNotContain("Alice", result.Summary, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(
            "[redacted-ip]",
            result.CorrelationProperties["test.address"]);
        JsonElement raw = Assert.IsType<JsonElement>(result.RawPayload);
        Assert.Equal(
            "[redacted-user-path]",
            raw.GetProperty("nested").GetProperty("path").GetString());
    }

    private static PrivacyRedactionService CreateService(
        DiagnosticEventNormalizer? normalizer = null) =>
        new(
            normalizer ??
            new DiagnosticEventNormalizer(
                new SystemClock(),
                new Version7EventIdGenerator()),
            "Alice",
            "WORKSTATION-7");
}
