using System.Diagnostics.Eventing.Reader;

namespace SystemIncidentMonitor.Infrastructure.Windows.EventLogs;

internal sealed class WindowsEventLogRecord(
    EventRecord eventRecord) :
    IWindowsEventLogRecord
{
    private EventRecord? _eventRecord =
        eventRecord ??
        throw new ArgumentNullException(nameof(eventRecord));

    public EventLogRecordSnapshot Capture(
        IReadOnlyList<EventLogPropertySelection> propertySelections,
        bool includeFormattedDescription)
    {
        ArgumentNullException.ThrowIfNull(propertySelections);
        EventRecord record = _eventRecord ??
            throw new ObjectDisposedException(
                nameof(WindowsEventLogRecord));
        var properties = new Dictionary<int, object?>();
        int propertyReadFailures = 0;
        IList<EventProperty>? values = null;

#pragma warning disable CA1031 // Selected values are optional and must not hide core metadata.
        try
        {
            values = record.Properties;
        }
        catch
        {
            propertyReadFailures = propertySelections.Count;
        }
#pragma warning restore CA1031

        if (values is not null)
        {
            foreach (EventLogPropertySelection selection in
                     propertySelections)
            {
#pragma warning disable CA1031 // An unavailable selected value must not hide the event.
                try
                {
                    if (selection.Index < values.Count)
                    {
                        properties[selection.Index] =
                            values[selection.Index].Value;
                    }
                }
                catch
                {
                    propertyReadFailures++;
                }
#pragma warning restore CA1031
            }
        }

        string? formattedDescription = null;
        bool formattedDescriptionAvailable = false;

        if (includeFormattedDescription)
        {
#pragma warning disable CA1031 // Missing message resources are common and non-fatal.
            try
            {
                formattedDescription =
                    record.FormatDescription();
                formattedDescriptionAvailable =
                    !string.IsNullOrWhiteSpace(
                        formattedDescription);
            }
            catch
            {
                formattedDescription = null;
            }
#pragma warning restore CA1031
        }

        return new EventLogRecordSnapshot(
            ReadTimestamp(record),
            TryRead(() => record.LogName),
            TryRead(() => record.ProviderName),
            TryReadNullable(() => record.Id),
            TryRead(() => record.Level),
            TryRead(() => record.LevelDisplayName),
            TryRead(() => record.RecordId),
            TryRead(() => record.ProcessId),
            TryRead(() => record.ThreadId),
            TryRead(() => record.ActivityId),
            TryRead(() => record.RelatedActivityId),
            TryRead(() => record.Task),
            TryRead(() => record.TaskDisplayName),
            TryRead(() => record.Opcode),
            TryRead(() => record.OpcodeDisplayName),
            formattedDescription,
            formattedDescriptionAvailable,
            properties,
            propertyReadFailures);
    }

    public void Dispose()
    {
        EventRecord? record = Interlocked.Exchange(
            ref _eventRecord,
            null);
        record?.Dispose();
    }

    private static DateTimeOffset? ReadTimestamp(
        EventRecord record)
    {
        DateTime? timestamp = TryRead(
            () => record.TimeCreated);

        if (!timestamp.HasValue)
        {
            return null;
        }

        DateTime value = timestamp.Value;

        if (value.Kind == DateTimeKind.Unspecified)
        {
            value = DateTime.SpecifyKind(
                value,
                DateTimeKind.Local);
        }

        return new DateTimeOffset(value).ToUniversalTime();
    }

    private static int? TryReadNullable(
        Func<int> read) => TryRead(read);

    private static T? TryRead<T>(Func<T> read)
    {
#pragma warning disable CA1031 // Individual EventRecord fields are best-effort.
        try
        {
            return read();
        }
        catch
        {
            return default;
        }
#pragma warning restore CA1031
    }
}
