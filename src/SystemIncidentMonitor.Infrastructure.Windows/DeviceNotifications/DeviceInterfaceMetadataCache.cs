namespace SystemIncidentMonitor.Infrastructure.Windows.DeviceNotifications;

public sealed class DeviceInterfaceMetadataCache
{
    private readonly object _syncRoot = new();
    private readonly Dictionary<string, DeviceInterfaceMetadata> _entries =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _insertionOrder = new();

    public DeviceInterfaceMetadataCache(int capacity = 4096)
    {
        if (capacity is < 1 or > 100_000)
        {
            throw new ArgumentOutOfRangeException(
                nameof(capacity),
                "Cache capacity must be between 1 and 100,000.");
        }

        Capacity = capacity;
    }

    public int Capacity { get; }

    public int Count
    {
        get
        {
            lock (_syncRoot)
            {
                return _entries.Count;
            }
        }
    }

    public void Remember(
        string interfacePath,
        DeviceInterfaceMetadata metadata)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(interfacePath);
        ArgumentNullException.ThrowIfNull(metadata);

        lock (_syncRoot)
        {
            bool isNew = !_entries.ContainsKey(interfacePath);
            _entries[interfacePath] = metadata;

            if (isNew)
            {
                _insertionOrder.Enqueue(interfacePath);
            }

            while (_entries.Count > Capacity &&
                   _insertionOrder.TryDequeue(out string? oldest))
            {
                _entries.Remove(oldest);
            }
        }
    }

    public bool TryGet(
        string interfacePath,
        out DeviceInterfaceMetadata? metadata)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(interfacePath);

        lock (_syncRoot)
        {
            return _entries.TryGetValue(
                interfacePath,
                out metadata);
        }
    }

    public void Clear()
    {
        lock (_syncRoot)
        {
            _entries.Clear();
            _insertionOrder.Clear();
        }
    }
}
