using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using SystemIncidentMonitor.Application.Contracts;
using SystemIncidentMonitor.Application.Models;
using SystemIncidentMonitor.Core.Contracts;
using SystemIncidentMonitor.Core.Models;

namespace SystemIncidentMonitor.Infrastructure.Windows.EventLogs;

public sealed class WindowsEventLogCollector :
    IEventCollector
{
    private readonly object _lifecycleSync = new();
    private readonly EventLogSubscriptionDefinition _definition;
    private readonly WindowsEventLogCollectorOptions _options;
    private readonly IWindowsEventLogSubscription _subscription;
    private readonly IDiagnosticEventNormalizer _normalizer;
    private readonly IRedactionService _redactionService;
    private readonly ICollectorHealthReporter _healthReporter;
    private CancellationTokenSource? _runCancellation;
    private int _started;
    private bool _disposed;
    private long _rejectedRecordCount;
    private long _pendingRejectedRecordCount;
    private long _observedSourceRejectionCount;

    public WindowsEventLogCollector(
        EventLogSubscriptionDefinition definition,
        WindowsEventLogCollectorOptions options,
        IWindowsEventLogSubscription subscription,
        IDiagnosticEventNormalizer normalizer,
        IRedactionService redactionService,
        ICollectorHealthReporter healthReporter)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(subscription);
        ArgumentNullException.ThrowIfNull(normalizer);
        ArgumentNullException.ThrowIfNull(redactionService);
        ArgumentNullException.ThrowIfNull(healthReporter);

        _definition = definition;
        _options = options;
        _subscription = subscription;
        _normalizer = normalizer;
        _redactionService = redactionService;
        _healthReporter = healthReporter;
    }

    public string Id =>
        $"windows-event-log.{_definition.Id}";

    public string DisplayName =>
        $"Event Log: {_definition.ChannelName}";

    public bool RequiresAdministrator => false;

    public CollectorStatus Status { get; private set; } =
        CollectorStatus.Stopped;

    public long RejectedRecordCount =>
        Interlocked.Read(ref _rejectedRecordCount);

    public int ActiveWatcherCount =>
        _subscription.ActiveWatcherCount;

    public async Task StartAsync(
        ChannelWriter<DiagnosticEvent> writer,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        if (Interlocked.CompareExchange(ref _started, 1, 0) != 0)
        {
            throw new InvalidOperationException(
                "The Event Log collector is already running.");
        }

        var records = Channel.CreateBounded<IWindowsEventLogRecord>(
            new BoundedChannelOptions(
                _options.CallbackBufferCapacity)
            {
                FullMode = BoundedChannelFullMode.Wait,
                SingleReader = true,
                SingleWriter = false,
                AllowSynchronousContinuations = false,
            });
        using var linkedCancellation =
            CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken);

        lock (_lifecycleSync)
        {
            _runCancellation = linkedCancellation;
        }

        Status = CollectorStatus.Starting;

        try
        {
            try
            {
                await _subscription
                    .StartAsync(
                        record => PublishRecord(
                            records.Writer,
                            record),
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (EventLogSubscriptionException exception)
            {
                await HandleSubscriptionFailureAsync(
                        writer,
                        exception.Failure,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (exception.Failure.Retryable)
                {
                    throw;
                }

                await Task.Delay(
                        Timeout.InfiniteTimeSpan,
                        linkedCancellation.Token)
                    .ConfigureAwait(false);
                return;
            }

            Status = CollectorStatus.Running;
            _healthReporter.ReportRunning(Id);

            await ConsumeUntilFailureAsync(
                    records.Reader,
                    writer,
                    linkedCancellation.Token)
                .ConfigureAwait(false);
        }
        finally
        {
            try
            {
                await StopSubscriptionAsync()
                    .ConfigureAwait(false);
            }
            finally
            {
                records.Writer.TryComplete();
                DisposeBufferedRecords(records.Reader);
                Status = CollectorStatus.Stopped;

                lock (_lifecycleSync)
                {
                    if (ReferenceEquals(
                            _runCancellation,
                            linkedCancellation))
                    {
                        _runCancellation = null;
                    }
                }

                Interlocked.Exchange(ref _started, 0);
            }
        }
    }

    public async Task StopAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        CancellationTokenSource? runCancellation;

        lock (_lifecycleSync)
        {
            runCancellation = _runCancellation;
        }

        runCancellation?.Cancel();
        await _subscription
            .StopAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        using var timeout = new CancellationTokenSource(
            _options.StopTimeout);

        try
        {
            await StopAsync(timeout.Token)
                .ConfigureAwait(false);
        }
        finally
        {
            try
            {
                await _subscription
                    .DisposeAsync()
                    .ConfigureAwait(false);
            }
            finally
            {
                Status = CollectorStatus.Stopped;
            }
        }
    }

    private void PublishRecord(
        ChannelWriter<IWindowsEventLogRecord> writer,
        IWindowsEventLogRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (writer.TryWrite(record))
        {
            return;
        }

        record.Dispose();
        Interlocked.Increment(ref _rejectedRecordCount);
        Interlocked.Increment(ref _pendingRejectedRecordCount);
    }

    private async Task ConsumeUntilFailureAsync(
        ChannelReader<IWindowsEventLogRecord> reader,
        ChannelWriter<DiagnosticEvent> writer,
        CancellationToken cancellationToken)
    {
        Task<EventLogSubscriptionFailure> failureTask =
            _subscription.WaitForFailureAsync(
                cancellationToken);

        while (!cancellationToken.IsCancellationRequested)
        {
            Task<bool> recordsAvailable = reader
                .WaitToReadAsync(cancellationToken)
                .AsTask();
            Task completed = await Task.WhenAny(
                    recordsAvailable,
                    failureTask)
                .ConfigureAwait(false);

            if (ReferenceEquals(completed, failureTask))
            {
                EventLogSubscriptionFailure failure =
                    await failureTask.ConfigureAwait(false);
                await HandleSubscriptionFailureAsync(
                        writer,
                        failure,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (!failure.Retryable)
                {
                    await _subscription
                        .StopAsync(cancellationToken)
                        .ConfigureAwait(false);
                    await Task.Delay(
                            Timeout.InfiniteTimeSpan,
                            cancellationToken)
                        .ConfigureAwait(false);
                    return;
                }

                throw new EventLogSubscriptionException(
                    failure);
            }

            if (!await recordsAvailable.ConfigureAwait(false))
            {
                throw new InvalidOperationException(
                    "The Event Log callback buffer ended unexpectedly.");
            }

            while (reader.TryRead(
                       out IWindowsEventLogRecord? record))
            {
                await PublishLossWarningIfNeededAsync(
                        writer,
                        cancellationToken)
                    .ConfigureAwait(false);
                await PublishRecordAsync(
                        record,
                        writer,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    private async Task PublishRecordAsync(
        IWindowsEventLogRecord record,
        ChannelWriter<DiagnosticEvent> writer,
        CancellationToken cancellationToken)
    {
        using (record)
        {
            EventLogRecordSnapshot snapshot;

#pragma warning disable CA1031 // A malformed EventRecord must not stop the watcher.
            try
            {
                snapshot = record.Capture(
                    _definition.AllowlistedProperties,
                    _definition.IncludeFormattedDescription);
            }
            catch
            {
                DiagnosticEvent unreadable =
                    CreateUnreadableRecordEvent();
                await writer.WriteAsync(
                        unreadable,
                        cancellationToken)
                    .ConfigureAwait(false);
                return;
            }
#pragma warning restore CA1031

            DiagnosticEvent diagnosticEvent =
                CreateDiagnosticEvent(snapshot);
            await writer.WriteAsync(
                    diagnosticEvent,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private DiagnosticEvent CreateDiagnosticEvent(
        EventLogRecordSnapshot snapshot)
    {
        string channel = Limit(
                snapshot.ChannelName,
                512) ??
            _definition.ChannelName;
        string provider = Limit(
                snapshot.ProviderName,
                512) ??
            "Unknown Event Log provider";
        string? formattedMessage = Limit(
            snapshot.FormattedDescription,
            8_000);
        string? redactedMessage = formattedMessage is null
            ? null
            : TryRedactText(formattedMessage);
        string summary = CreateSummary(
            provider,
            channel,
            snapshot.EventId,
            redactedMessage);
        string description = CreateDescription(
            snapshot,
            redactedMessage);
        Dictionary<string, string?> allowlistedProperties =
            CreateAllowlistedProperties(snapshot);
        JsonElement rawPayload = JsonSerializer.SerializeToElement(
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["channel"] = channel,
                ["provider"] = provider,
                ["eventId"] = snapshot.EventId,
                ["recordId"] = snapshot.RecordId,
                ["level"] = snapshot.Level,
                ["levelName"] = Limit(
                    snapshot.LevelDisplayName,
                    256),
                ["task"] = snapshot.Task,
                ["taskName"] = Limit(
                    snapshot.TaskDisplayName,
                    256),
                ["opcode"] = snapshot.Opcode,
                ["opcodeName"] = Limit(
                    snapshot.OpcodeDisplayName,
                    256),
                ["processId"] = PositiveOrNull(
                    snapshot.ProcessId),
                ["threadId"] = PositiveOrNull(
                    snapshot.ThreadId),
                ["activityId"] =
                    snapshot.ActivityId?.ToString("D"),
                ["relatedActivityId"] =
                    snapshot.RelatedActivityId?.ToString("D"),
                ["formattedDescriptionStatus"] =
                    !_definition.IncludeFormattedDescription
                        ? "disabled"
                        : snapshot.FormattedDescriptionAvailable &&
                          redactedMessage is not null
                            ? "available-redacted"
                            : "unavailable",
                ["propertyReadFailureCount"] =
                    snapshot.PropertyReadFailureCount,
                ["allowlistedProperties"] =
                    allowlistedProperties,
                ["rawXmlIncluded"] = false,
            });

        return _normalizer.Normalize(
            new DiagnosticEventDraft
            {
                TimestampUtc = snapshot.TimestampUtc,
                CollectorId = Id,
                Category = EventCategory.EventLog,
                Severity = MapSeverity(snapshot.Level),
                EventType = "event-log-record",
                Source = provider,
                Summary = summary,
                DetailedDescription = description,
                ProcessId = PositiveOrNull(
                    snapshot.ProcessId),
                WindowsEventId =
                    NonNegativeOrNull(snapshot.EventId),
                ProviderName = provider,
                CorrelationProperties =
                    CreateCorrelationProperties(
                        channel,
                        provider,
                        snapshot),
                RawPayload = rawPayload,
            });
    }

    private Dictionary<string, string?>
        CreateAllowlistedProperties(
            EventLogRecordSnapshot snapshot)
    {
        var result = new Dictionary<string, string?>(
            StringComparer.Ordinal);
        int remainingValueBytes = 16_384;

        foreach (EventLogPropertySelection selection in
                 _definition.AllowlistedProperties)
        {
            if (!snapshot.PropertyValues.TryGetValue(
                    selection.Index,
                    out object? value))
            {
                result[selection.Name] = null;
                continue;
            }

            string? converted = ConvertPropertyValue(value);
            string? bounded = converted is null ||
                remainingValueBytes == 0
                    ? null
                    : LimitUtf8(
                        converted,
                        Math.Min(1_024, remainingValueBytes));
            string? redacted = bounded is null
                ? null
                : TryRedactText(bounded);
            string? finalValue = redacted is null
                ? null
                : LimitUtf8(
                    redacted,
                    Math.Min(1_024, remainingValueBytes));
            result[selection.Name] = finalValue;

            if (finalValue is not null)
            {
                remainingValueBytes -=
                    Encoding.UTF8.GetByteCount(finalValue);
            }
        }

        return result;
    }

    private string? TryRedactText(string value)
    {
#pragma warning disable CA1031 // Privacy failure must omit text rather than persist it or stop metadata collection.
        try
        {
            return _redactionService.RedactText(
                value,
                RedactionPurpose.Persistence);
        }
        catch
        {
            Status = CollectorStatus.Degraded;
            _healthReporter.ReportDegraded(
                Id,
                "event-text-redaction-failed",
                "An Event Log text field was omitted because privacy redaction could not complete.");
            return null;
        }
#pragma warning restore CA1031
    }

    private static Dictionary<string, string>
        CreateCorrelationProperties(
            string channel,
            string provider,
            EventLogRecordSnapshot snapshot)
    {
        var properties = new Dictionary<string, string>(
            StringComparer.Ordinal)
        {
            ["event.channel"] = Limit(channel, 1_024)!,
            ["event.provider"] = Limit(provider, 1_024)!,
        };

        AddInvariant(
            properties,
            "event.id",
            NonNegativeOrNull(snapshot.EventId));
        AddInvariant(
            properties,
            "event.record-id",
            snapshot.RecordId is >= 0
                ? snapshot.RecordId
                : null);

        if (snapshot.ActivityId is Guid activityId)
        {
            properties["event.activity-id"] =
                activityId.ToString("D");
        }

        return properties;
    }

    private async Task HandleSubscriptionFailureAsync(
        ChannelWriter<DiagnosticEvent> writer,
        EventLogSubscriptionFailure failure,
        CancellationToken cancellationToken)
    {
        Status = CollectorStatus.Degraded;
        DiagnosticEvent diagnosticEvent =
            CreateSubscriptionFailureEvent(failure);
        await writer.WriteAsync(
                diagnosticEvent,
                cancellationToken)
            .ConfigureAwait(false);
        _healthReporter.ReportDegraded(
            Id,
            failure.ReasonCode,
            failure.SanitizedDescription);
    }

    private DiagnosticEvent CreateSubscriptionFailureEvent(
        EventLogSubscriptionFailure failure)
    {
        JsonElement payload = JsonSerializer.SerializeToElement(
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["subscriptionId"] = _definition.Id,
                ["channel"] = _definition.ChannelName,
                ["reasonCode"] = failure.ReasonCode,
                ["retryable"] = failure.Retryable,
                ["rawXmlIncluded"] = false,
            });

        return _normalizer.Normalize(
            new DiagnosticEventDraft
            {
                CollectorId = Id,
                Category = EventCategory.CollectorHealth,
                Severity = DiagnosticSeverity.Warning,
                EventType = "event-log-subscription-degraded",
                Source = _definition.ChannelName,
                Summary =
                    $"Event Log subscription '{_definition.ChannelName}' is degraded.",
                DetailedDescription =
                    failure.SanitizedDescription,
                CorrelationProperties =
                    new Dictionary<string, string>
                    {
                        ["collector.id"] = Id,
                        ["event.channel"] =
                            _definition.ChannelName,
                    },
                RawPayload = payload,
            });
    }

    private DiagnosticEvent CreateUnreadableRecordEvent()
    {
        JsonElement payload = JsonSerializer.SerializeToElement(
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["subscriptionId"] = _definition.Id,
                ["channel"] = _definition.ChannelName,
                ["reasonCode"] = "record-unreadable",
                ["rawXmlIncluded"] = false,
            });

        return _normalizer.Normalize(
            new DiagnosticEventDraft
            {
                CollectorId = Id,
                Category = EventCategory.CollectorHealth,
                Severity = DiagnosticSeverity.Warning,
                EventType = "event-log-record-unreadable",
                Source = _definition.ChannelName,
                Summary =
                    $"An Event Log record from '{_definition.ChannelName}' could not be read.",
                DetailedDescription =
                    "The individual record was disposed and skipped; the channel subscription remains active.",
                CorrelationProperties =
                    new Dictionary<string, string>
                    {
                        ["collector.id"] = Id,
                        ["event.channel"] =
                            _definition.ChannelName,
                    },
                RawPayload = payload,
            });
    }

    private async Task PublishLossWarningIfNeededAsync(
        ChannelWriter<DiagnosticEvent> writer,
        CancellationToken cancellationToken)
    {
        long rejected = Interlocked.Exchange(
            ref _pendingRejectedRecordCount,
            0);
        long sourceRejected =
            _subscription.RejectedCallbackCount;
        long sourceDelta = Math.Max(
            0,
            sourceRejected -
            Interlocked.Exchange(
                ref _observedSourceRejectionCount,
                sourceRejected));
        long totalRejected = checked(
            rejected + sourceDelta);

        if (totalRejected == 0)
        {
            return;
        }

        JsonElement payload = JsonSerializer.SerializeToElement(
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["rejectedRecordCount"] = totalRejected,
                ["collectorQueueRejectedCount"] = rejected,
                ["watcherCallbackRejectedCount"] = sourceDelta,
                ["channel"] = _definition.ChannelName,
            });
        DiagnosticEvent warning = _normalizer.Normalize(
            new DiagnosticEventDraft
            {
                CollectorId = Id,
                Category = EventCategory.CollectorHealth,
                Severity = DiagnosticSeverity.Warning,
                EventType = "event-log-record-loss",
                Source = _definition.ChannelName,
                Summary =
                    $"{totalRejected.ToString(CultureInfo.InvariantCulture)} Event Log record(s) could not be queued.",
                DetailedDescription =
                    "The watcher callback remained non-blocking, but the bounded subscription buffer was full or a record envelope could not be transferred.",
                CorrelationProperties =
                    new Dictionary<string, string>
                    {
                        ["collector.id"] = Id,
                        ["event.channel"] =
                            _definition.ChannelName,
                    },
                RawPayload = payload,
            });
        await writer.WriteAsync(
                warning,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static string CreateSummary(
        string provider,
        string channel,
        int? eventId,
        string? redactedMessage)
    {
        if (!string.IsNullOrWhiteSpace(redactedMessage))
        {
            string collapsed = string.Join(
                ' ',
                redactedMessage.Split(
                    (char[]?)null,
                    StringSplitOptions.RemoveEmptyEntries));
            return Limit(collapsed, 900) ??
                "Event Log record received.";
        }

        string eventNumber = eventId is >= 0
            ? eventId.Value.ToString(
                CultureInfo.InvariantCulture)
            : "unknown";
        return Limit(
                $"{provider} event {eventNumber} was written to {channel}.",
                1_000) ??
            "Event Log record received.";
    }

    private string CreateDescription(
        EventLogRecordSnapshot snapshot,
        string? redactedMessage)
    {
        if (!_definition.IncludeFormattedDescription)
        {
            return "Windows delivered this record in real time. Formatted message collection is disabled for this subscription.";
        }

        if (snapshot.FormattedDescriptionAvailable &&
            !string.IsNullOrWhiteSpace(redactedMessage))
        {
            return redactedMessage;
        }

        return "Windows delivered this record in real time, but its formatted message was unavailable. Core metadata was preserved without reading raw XML.";
    }

    private static DiagnosticSeverity MapSeverity(byte? level) =>
        level switch
        {
            1 => DiagnosticSeverity.Critical,
            2 => DiagnosticSeverity.Error,
            3 => DiagnosticSeverity.Warning,
            4 => DiagnosticSeverity.Information,
            5 => DiagnosticSeverity.Trace,
            _ => DiagnosticSeverity.Notice,
        };

    private static string? ConvertPropertyValue(object? value) =>
        value switch
        {
            null => null,
            string text => text,
            char character => character.ToString(),
            bool boolean => boolean.ToString(
                CultureInfo.InvariantCulture),
            byte or sbyte or short or ushort or int or uint or
                long or ulong or float or double or decimal =>
                Convert.ToString(
                    value,
                    CultureInfo.InvariantCulture),
            Guid guid => guid.ToString("D"),
            DateTime timestamp => timestamp.ToString(
                "O",
                CultureInfo.InvariantCulture),
            DateTimeOffset timestamp => timestamp.ToString(
                "O",
                CultureInfo.InvariantCulture),
            _ => null,
        };

    private static void AddInvariant<T>(
        Dictionary<string, string> properties,
        string key,
        T? value)
        where T : struct, IFormattable
    {
        if (value.HasValue)
        {
            properties[key] = value.Value.ToString(
                format: null,
                CultureInfo.InvariantCulture);
        }
    }

    private static int? PositiveOrNull(int? value) =>
        value is > 0 ? value : null;

    private static int? NonNegativeOrNull(int? value) =>
        value is >= 0 ? value : null;

    private static string? Limit(
        string? value,
        int maximumLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string normalized = value.Trim();
        return normalized.Length <= maximumLength
            ? normalized
            : normalized[..maximumLength];
    }

    private static string? LimitUtf8(
        string? value,
        int maximumBytes)
    {
        if (string.IsNullOrWhiteSpace(value) ||
            maximumBytes <= 0)
        {
            return null;
        }

        string normalized = value.Trim();

        if (Encoding.UTF8.GetByteCount(normalized) <=
            maximumBytes)
        {
            return normalized;
        }

        var result = new StringBuilder();
        int byteCount = 0;

        foreach (Rune rune in normalized.EnumerateRunes())
        {
            if (byteCount + rune.Utf8SequenceLength >
                maximumBytes)
            {
                break;
            }

            result.Append(rune.ToString());
            byteCount += rune.Utf8SequenceLength;
        }

        return result.Length == 0
            ? null
            : result.ToString();
    }

    private async Task StopSubscriptionAsync()
    {
        using var timeout = new CancellationTokenSource(
            _options.StopTimeout);
        await _subscription.StopAsync(timeout.Token)
            .ConfigureAwait(false);
    }

    private static void DisposeBufferedRecords(
        ChannelReader<IWindowsEventLogRecord> reader)
    {
        while (reader.TryRead(
                   out IWindowsEventLogRecord? record))
        {
            record.Dispose();
        }
    }
}
