using System.Collections.ObjectModel;

namespace SystemIncidentMonitor.Infrastructure.Windows.EventLogs;

public sealed record EventLogRecordSnapshot
{
    public EventLogRecordSnapshot(
        DateTimeOffset? timestampUtc,
        string? channelName,
        string? providerName,
        int? eventId,
        byte? level,
        string? levelDisplayName,
        long? recordId,
        int? processId,
        int? threadId,
        Guid? activityId,
        Guid? relatedActivityId,
        int? task,
        string? taskDisplayName,
        short? opcode,
        string? opcodeDisplayName,
        string? formattedDescription,
        bool formattedDescriptionAvailable,
        IReadOnlyDictionary<int, object?>? propertyValues = null,
        int propertyReadFailureCount = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(
            propertyReadFailureCount);

        TimestampUtc = timestampUtc?.ToUniversalTime();
        ChannelName = channelName;
        ProviderName = providerName;
        EventId = eventId;
        Level = level;
        LevelDisplayName = levelDisplayName;
        RecordId = recordId;
        ProcessId = processId;
        ThreadId = threadId;
        ActivityId = activityId;
        RelatedActivityId = relatedActivityId;
        Task = task;
        TaskDisplayName = taskDisplayName;
        Opcode = opcode;
        OpcodeDisplayName = opcodeDisplayName;
        FormattedDescription = formattedDescription;
        FormattedDescriptionAvailable =
            formattedDescriptionAvailable;
        PropertyValues = new ReadOnlyDictionary<int, object?>(
            propertyValues?.ToDictionary(
                pair => pair.Key,
                pair => pair.Value) ??
            new Dictionary<int, object?>());
        PropertyReadFailureCount = propertyReadFailureCount;
    }

    public DateTimeOffset? TimestampUtc { get; }

    public string? ChannelName { get; }

    public string? ProviderName { get; }

    public int? EventId { get; }

    public byte? Level { get; }

    public string? LevelDisplayName { get; }

    public long? RecordId { get; }

    public int? ProcessId { get; }

    public int? ThreadId { get; }

    public Guid? ActivityId { get; }

    public Guid? RelatedActivityId { get; }

    public int? Task { get; }

    public string? TaskDisplayName { get; }

    public short? Opcode { get; }

    public string? OpcodeDisplayName { get; }

    public string? FormattedDescription { get; }

    public bool FormattedDescriptionAvailable { get; }

    public IReadOnlyDictionary<int, object?> PropertyValues { get; }

    public int PropertyReadFailureCount { get; }
}
