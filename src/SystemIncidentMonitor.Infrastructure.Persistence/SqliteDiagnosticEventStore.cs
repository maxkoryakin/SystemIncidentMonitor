using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Data.Sqlite;
using SystemIncidentMonitor.Application.Contracts;
using SystemIncidentMonitor.Application.Models;
using SystemIncidentMonitor.Core.Contracts;
using SystemIncidentMonitor.Core.Models;
using SystemIncidentMonitor.Core.Serialization;

namespace SystemIncidentMonitor.Infrastructure.Persistence;

public sealed class SqliteDiagnosticEventStore :
    IDiagnosticEventStore,
    IDiagnosticEventQueryService
{
    public const int CurrentSchemaVersion = 1;
    private const int SqliteBusy = 5;
    private const int SqliteLocked = 6;

    private readonly SqlitePersistenceOptions _options;
    private readonly IDiagnosticEventNormalizer _normalizer;
    private readonly IClock _clock;
    private readonly IAsyncDelay _delay;
    private readonly SemaphoreSlim _initializationGate = new(1, 1);
    private volatile bool _initialized;
    private bool _disposed;

    public SqliteDiagnosticEventStore(
        SqlitePersistenceOptions options,
        IDiagnosticEventNormalizer normalizer,
        IClock clock,
        IAsyncDelay delay)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(normalizer);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(delay);

        _options = options;
        _normalizer = normalizer;
        _clock = clock;
        _delay = delay;
    }

    public async ValueTask InitializeAsync(
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_initialized)
        {
            return;
        }

        await _initializationGate
            .WaitAsync(cancellationToken)
            .ConfigureAwait(false);

        try
        {
            if (_initialized)
            {
                return;
            }

            await ExecuteWithRetryAsync(
                    InitializeCore,
                    cancellationToken)
                .ConfigureAwait(false);
            _initialized = true;
        }
        finally
        {
            _initializationGate.Release();
        }
    }

    public async ValueTask AppendBatchAsync(
        IReadOnlyList<DiagnosticEvent> events,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(events);
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (events.Count == 0)
        {
            return;
        }

        if (events.Any(static diagnosticEvent =>
                diagnosticEvent is null))
        {
            throw new ArgumentException(
                "An event batch cannot contain null entries.",
                nameof(events));
        }

        await EnsureInitializedAsync(cancellationToken)
            .ConfigureAwait(false);
        await ExecuteWithRetryAsync(
                () => AppendBatchCore(events, cancellationToken),
                cancellationToken)
            .ConfigureAwait(false);
    }

    public async IAsyncEnumerable<DiagnosticEvent> QueryAsync(
        DiagnosticEventQuery query,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        ObjectDisposedException.ThrowIf(_disposed, this);

        await EnsureInitializedAsync(cancellationToken)
            .ConfigureAwait(false);
        IReadOnlyList<DiagnosticEvent> results =
            await ExecuteWithRetryAsync(
                    () => QueryCore(query, cancellationToken),
                    cancellationToken)
                .ConfigureAwait(false);

        foreach (DiagnosticEvent diagnosticEvent in results)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return diagnosticEvent;
        }
    }

    public async ValueTask<RetentionResult> PurgeAsync(
        RetentionPolicy retentionPolicy,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(retentionPolicy);
        ObjectDisposedException.ThrowIf(_disposed, this);

        await EnsureInitializedAsync(cancellationToken)
            .ConfigureAwait(false);
        return await ExecuteWithRetryAsync(
                () => PurgeCore(retentionPolicy, cancellationToken),
                cancellationToken)
            .ConfigureAwait(false);
    }

    public ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return ValueTask.CompletedTask;
        }

        _disposed = true;
        _initializationGate.Dispose();
        return ValueTask.CompletedTask;
    }

    private async ValueTask EnsureInitializedAsync(
        CancellationToken cancellationToken)
    {
        if (!_initialized)
        {
            await InitializeAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private void InitializeCore()
    {
        string? directory = Path.GetDirectoryName(
            _options.DatabasePath);

        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        using SqliteConnection connection = OpenConnection();
        int version = ExecuteScalarInt32(
            connection,
            "PRAGMA user_version;");

        if (version > CurrentSchemaVersion)
        {
            throw new UnsupportedDatabaseVersionException(
                version,
                CurrentSchemaVersion);
        }

        if (version == 0)
        {
            using SqliteTransaction transaction =
                connection.BeginTransaction();
            ExecuteNonQuery(
                connection,
                transaction,
                """
                CREATE TABLE diagnostic_events (
                    row_id INTEGER PRIMARY KEY AUTOINCREMENT,
                    schema_version INTEGER NOT NULL,
                    event_id TEXT NOT NULL UNIQUE,
                    session_id TEXT NULL,
                    sequence INTEGER NULL,
                    timestamp_utc_ms INTEGER NOT NULL,
                    collector_id TEXT NOT NULL,
                    category INTEGER NOT NULL,
                    severity INTEGER NOT NULL,
                    event_type TEXT NOT NULL,
                    source TEXT NOT NULL,
                    summary TEXT NOT NULL,
                    description TEXT NOT NULL,
                    device_instance_id TEXT NULL,
                    process_id INTEGER NULL,
                    service_name TEXT NULL,
                    windows_event_id INTEGER NULL,
                    provider_name TEXT NULL,
                    event_json TEXT NOT NULL,
                    CHECK (
                        (session_id IS NULL AND sequence IS NULL) OR
                        (session_id IS NOT NULL AND sequence > 0)
                    )
                );

                CREATE INDEX ix_diagnostic_events_timestamp
                    ON diagnostic_events(timestamp_utc_ms, row_id);
                CREATE INDEX ix_diagnostic_events_collector_timestamp
                    ON diagnostic_events(
                        collector_id,
                        timestamp_utc_ms,
                        row_id);
                CREATE INDEX ix_diagnostic_events_category_timestamp
                    ON diagnostic_events(
                        category,
                        timestamp_utc_ms,
                        row_id);
                """);
            ExecuteNonQuery(
                connection,
                transaction,
                $"PRAGMA user_version = {CurrentSchemaVersion};");
            transaction.Commit();
        }
    }

    private void AppendBatchCore(
        IReadOnlyList<DiagnosticEvent> events,
        CancellationToken cancellationToken)
    {
        using SqliteConnection connection = OpenConnection();
        using SqliteTransaction transaction =
            connection.BeginTransaction();
        using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            """
            INSERT INTO diagnostic_events (
                schema_version,
                event_id,
                session_id,
                sequence,
                timestamp_utc_ms,
                collector_id,
                category,
                severity,
                event_type,
                source,
                summary,
                description,
                device_instance_id,
                process_id,
                service_name,
                windows_event_id,
                provider_name,
                event_json)
            VALUES (
                $schema_version,
                $event_id,
                $session_id,
                $sequence,
                $timestamp_utc_ms,
                $collector_id,
                $category,
                $severity,
                $event_type,
                $source,
                $summary,
                $description,
                $device_instance_id,
                $process_id,
                $service_name,
                $windows_event_id,
                $provider_name,
                $event_json)
            ON CONFLICT(event_id) DO NOTHING;
            """;

        SqliteParameter schemaVersion =
            command.Parameters.Add("$schema_version", SqliteType.Integer);
        SqliteParameter eventId =
            command.Parameters.Add("$event_id", SqliteType.Text);
        SqliteParameter sessionId =
            command.Parameters.Add("$session_id", SqliteType.Text);
        SqliteParameter sequence =
            command.Parameters.Add("$sequence", SqliteType.Integer);
        SqliteParameter timestampUtc =
            command.Parameters.Add("$timestamp_utc_ms", SqliteType.Integer);
        SqliteParameter collectorId =
            command.Parameters.Add("$collector_id", SqliteType.Text);
        SqliteParameter category =
            command.Parameters.Add("$category", SqliteType.Integer);
        SqliteParameter severity =
            command.Parameters.Add("$severity", SqliteType.Integer);
        SqliteParameter eventType =
            command.Parameters.Add("$event_type", SqliteType.Text);
        SqliteParameter source =
            command.Parameters.Add("$source", SqliteType.Text);
        SqliteParameter summary =
            command.Parameters.Add("$summary", SqliteType.Text);
        SqliteParameter description =
            command.Parameters.Add("$description", SqliteType.Text);
        SqliteParameter deviceInstanceId =
            command.Parameters.Add("$device_instance_id", SqliteType.Text);
        SqliteParameter processId =
            command.Parameters.Add("$process_id", SqliteType.Integer);
        SqliteParameter serviceName =
            command.Parameters.Add("$service_name", SqliteType.Text);
        SqliteParameter windowsEventId =
            command.Parameters.Add("$windows_event_id", SqliteType.Integer);
        SqliteParameter providerName =
            command.Parameters.Add("$provider_name", SqliteType.Text);
        SqliteParameter eventJson =
            command.Parameters.Add("$event_json", SqliteType.Text);

        foreach (DiagnosticEvent diagnosticEvent in events)
        {
            cancellationToken.ThrowIfCancellationRequested();

            schemaVersion.Value = diagnosticEvent.SchemaVersion;
            eventId.Value = diagnosticEvent.EventId.ToString("D");
            sessionId.Value = ToDatabaseValue(
                diagnosticEvent.SessionId?.ToString("D"));
            sequence.Value = ToDatabaseValue(
                diagnosticEvent.Sequence);
            timestampUtc.Value =
                diagnosticEvent.TimestampUtc.ToUnixTimeMilliseconds();
            collectorId.Value = diagnosticEvent.CollectorId;
            category.Value = (int)diagnosticEvent.Category;
            severity.Value = (int)diagnosticEvent.Severity;
            eventType.Value = diagnosticEvent.EventType;
            source.Value = diagnosticEvent.Source;
            summary.Value = diagnosticEvent.Summary;
            description.Value = diagnosticEvent.DetailedDescription;
            deviceInstanceId.Value = ToDatabaseValue(
                diagnosticEvent.DeviceInstanceId);
            processId.Value = ToDatabaseValue(
                diagnosticEvent.ProcessId);
            serviceName.Value = ToDatabaseValue(
                diagnosticEvent.ServiceName);
            windowsEventId.Value = ToDatabaseValue(
                diagnosticEvent.WindowsEventId);
            providerName.Value = ToDatabaseValue(
                diagnosticEvent.ProviderName);
            eventJson.Value =
                DiagnosticEventJsonSerializer.Serialize(diagnosticEvent);
            command.ExecuteNonQuery();
        }

        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
    }

    private List<DiagnosticEvent> QueryCore(
        DiagnosticEventQuery query,
        CancellationToken cancellationToken)
    {
        using SqliteConnection connection = OpenConnection();
        using SqliteCommand command = connection.CreateCommand();
        var sql = new StringBuilder(
            "SELECT event_json FROM diagnostic_events WHERE 1 = 1");

        if (query.FromUtc.HasValue)
        {
            sql.Append(" AND timestamp_utc_ms >= $from_utc_ms");
            command.Parameters.AddWithValue(
                "$from_utc_ms",
                query.FromUtc.Value.ToUnixTimeMilliseconds());
        }

        if (query.ToUtc.HasValue)
        {
            sql.Append(" AND timestamp_utc_ms <= $to_utc_ms");
            command.Parameters.AddWithValue(
                "$to_utc_ms",
                query.ToUtc.Value.ToUnixTimeMilliseconds());
        }

        AppendTextInFilter(
            sql,
            command,
            "collector_id",
            "collector",
            query.CollectorIds);
        AppendEnumInFilter(
            sql,
            command,
            "category",
            "category",
            query.Categories);
        AppendEnumInFilter(
            sql,
            command,
            "severity",
            "severity",
            query.Severities);

        if (query.SearchText is not null)
        {
            sql.Append(
                """
                 AND (
                    event_type LIKE $search ESCAPE '\' COLLATE NOCASE OR
                    source LIKE $search ESCAPE '\' COLLATE NOCASE OR
                    summary LIKE $search ESCAPE '\' COLLATE NOCASE OR
                    description LIKE $search ESCAPE '\' COLLATE NOCASE OR
                    COALESCE(device_instance_id, '') LIKE $search ESCAPE '\' COLLATE NOCASE OR
                    COALESCE(service_name, '') LIKE $search ESCAPE '\' COLLATE NOCASE OR
                    COALESCE(provider_name, '') LIKE $search ESCAPE '\' COLLATE NOCASE
                )
                """);
            command.Parameters.AddWithValue(
                "$search",
                $"%{EscapeLikePattern(query.SearchText)}%");
        }

        string direction = query.NewestFirst ? "DESC" : "ASC";
        sql.Append(
            CultureInfo.InvariantCulture,
            $" ORDER BY timestamp_utc_ms {direction}, row_id {direction} LIMIT $limit;");
        command.Parameters.AddWithValue("$limit", query.Limit);
        command.CommandText = sql.ToString();

        var results = new List<DiagnosticEvent>(
            Math.Min(query.Limit, 1_024));
        using SqliteDataReader reader = command.ExecuteReader();

        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            results.Add(
                DiagnosticEventJsonSerializer.Deserialize(
                    reader.GetString(0),
                    _normalizer));
        }

        return results;
    }

    private RetentionResult PurgeCore(
        RetentionPolicy retentionPolicy,
        CancellationToken cancellationToken)
    {
        using SqliteConnection connection = OpenConnection();
        long bytesBefore = GetDatabaseBytes(connection);
        long deletedCount = 0;

        if (retentionPolicy.MaximumAge.HasValue)
        {
            long cutoffMilliseconds = _clock.UtcNow
                .Subtract(retentionPolicy.MaximumAge.Value)
                .ToUnixTimeMilliseconds();

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int deleted = DeleteOldestBatch(
                    connection,
                    "timestamp_utc_ms < $cutoff",
                    ("$cutoff", cutoffMilliseconds));
                deletedCount += deleted;

                if (deleted < _options.RetentionDeleteBatchSize)
                {
                    break;
                }
            }
        }

        if (retentionPolicy.MaximumDatabaseBytes.HasValue)
        {
            long maximumBytes =
                retentionPolicy.MaximumDatabaseBytes.Value;

            while (GetActiveDatabaseBytes(connection) > maximumBytes)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int deleted = DeleteOldestBatch(
                    connection,
                    condition: null);
                deletedCount += deleted;

                if (deleted == 0)
                {
                    break;
                }
            }
        }

        if (deletedCount > 0)
        {
            ExecuteNonQuery(
                connection,
                transaction: null,
                "PRAGMA wal_checkpoint(TRUNCATE); VACUUM;");
        }

        long bytesAfter = GetDatabaseBytes(connection);
        return new RetentionResult(
            deletedCount,
            bytesBefore,
            bytesAfter);
    }

    private int DeleteOldestBatch(
        SqliteConnection connection,
        string? condition,
        (string Name, object Value)? parameter = null)
    {
        using SqliteTransaction transaction =
            connection.BeginTransaction();
        using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            $"""
            DELETE FROM diagnostic_events
            WHERE row_id IN (
                SELECT row_id
                FROM diagnostic_events
                {(condition is null ? string.Empty : $"WHERE {condition}")}
                ORDER BY timestamp_utc_ms ASC, row_id ASC
                LIMIT $delete_limit
            );
            """;
        command.Parameters.AddWithValue(
            "$delete_limit",
            _options.RetentionDeleteBatchSize);

        if (parameter.HasValue)
        {
            command.Parameters.AddWithValue(
                parameter.Value.Name,
                parameter.Value.Value);
        }

        int deleted = command.ExecuteNonQuery();
        transaction.Commit();
        return deleted;
    }

    private SqliteConnection OpenConnection()
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _options.DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
            DefaultTimeout = 1,
        }.ToString();
        var connection = new SqliteConnection(connectionString);

        try
        {
            connection.Open();
            ExecuteNonQuery(
                connection,
                transaction: null,
                """
                PRAGMA busy_timeout = 0;
                PRAGMA foreign_keys = ON;
                PRAGMA journal_mode = WAL;
                PRAGMA synchronous = NORMAL;
                """);
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private async ValueTask ExecuteWithRetryAsync(
        Action operation,
        CancellationToken cancellationToken)
    {
        await ExecuteWithRetryAsync(
                () =>
                {
                    operation();
                    return true;
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async ValueTask<T> ExecuteWithRetryAsync<T>(
        Func<T> operation,
        CancellationToken cancellationToken)
    {
        TimeSpan retryDelay = _options.InitialRetryDelay;

        for (int attempt = 0; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                return await Task.Run(
                        operation,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (SqliteException exception)
                when (IsBusyOrLocked(exception) &&
                      attempt < _options.RetryCount)
            {
                await _delay
                    .DelayAsync(retryDelay, cancellationToken)
                    .ConfigureAwait(false);
                retryDelay = TimeSpan.FromMilliseconds(
                    Math.Min(
                        retryDelay.TotalMilliseconds * 2,
                        _options.MaximumRetryDelay.TotalMilliseconds));
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                throw new DiagnosticPersistenceException(
                    GetErrorCode(exception),
                    exception);
            }
        }
    }

    private static bool IsBusyOrLocked(SqliteException exception) =>
        exception.SqliteErrorCode is SqliteBusy or SqliteLocked;

    private static string GetErrorCode(Exception exception) =>
        exception switch
        {
            UnsupportedDatabaseVersionException =>
                "database-version-unsupported",
            SqliteException sqliteException
                when IsBusyOrLocked(sqliteException) =>
                    "database-busy",
            SqliteException => "database-sqlite-error",
            UnauthorizedAccessException => "database-access-denied",
            IOException => "database-io-error",
            _ => "database-unavailable",
        };

    private static object ToDatabaseValue(object? value) =>
        value ?? DBNull.Value;

    private static void AppendTextInFilter(
        StringBuilder sql,
        SqliteCommand command,
        string column,
        string parameterPrefix,
        IReadOnlyCollection<string> values)
    {
        if (values.Count == 0)
        {
            return;
        }

        string[] parameterNames = values
            .Select(
                (_, index) =>
                    $"${parameterPrefix}_{index}")
            .ToArray();
        sql.Append(
            CultureInfo.InvariantCulture,
            $" AND {column} IN ({string.Join(", ", parameterNames)})");

        int parameterIndex = 0;

        foreach (string value in values)
        {
            command.Parameters.AddWithValue(
                parameterNames[parameterIndex++],
                value);
        }
    }

    private static void AppendEnumInFilter<TEnum>(
        StringBuilder sql,
        SqliteCommand command,
        string column,
        string parameterPrefix,
        IReadOnlyCollection<TEnum> values)
        where TEnum : struct, Enum
    {
        if (values.Count == 0)
        {
            return;
        }

        string[] parameterNames = values
            .Select(
                (_, index) =>
                    $"${parameterPrefix}_{index}")
            .ToArray();
        sql.Append(
            CultureInfo.InvariantCulture,
            $" AND {column} IN ({string.Join(", ", parameterNames)})");

        int parameterIndex = 0;

        foreach (TEnum value in values)
        {
            command.Parameters.AddWithValue(
                parameterNames[parameterIndex++],
                Convert.ToInt32(value, CultureInfo.InvariantCulture));
        }
    }

    private static string EscapeLikePattern(string value) =>
        value
            .Replace(@"\", @"\\", StringComparison.Ordinal)
            .Replace("%", @"\%", StringComparison.Ordinal)
            .Replace("_", @"\_", StringComparison.Ordinal);

    private static int ExecuteScalarInt32(
        SqliteConnection connection,
        string commandText)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = commandText;
        return Convert.ToInt32(
            command.ExecuteScalar(),
            CultureInfo.InvariantCulture);
    }

    private static long ExecuteScalarInt64(
        SqliteConnection connection,
        string commandText)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = commandText;
        return Convert.ToInt64(
            command.ExecuteScalar(),
            CultureInfo.InvariantCulture);
    }

    private static void ExecuteNonQuery(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string commandText)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = commandText;
        command.ExecuteNonQuery();
    }

    private static long GetActiveDatabaseBytes(
        SqliteConnection connection)
    {
        long pageCount = ExecuteScalarInt64(
            connection,
            "PRAGMA page_count;");
        long freePages = ExecuteScalarInt64(
            connection,
            "PRAGMA freelist_count;");
        long pageSize = ExecuteScalarInt64(
            connection,
            "PRAGMA page_size;");
        return checked((pageCount - freePages) * pageSize);
    }

    private long GetDatabaseBytes(SqliteConnection connection)
    {
        ExecuteNonQuery(
            connection,
            transaction: null,
            "PRAGMA wal_checkpoint(PASSIVE);");

        return GetFileLength(_options.DatabasePath) +
               GetFileLength(_options.DatabasePath + "-wal") +
               GetFileLength(_options.DatabasePath + "-shm");
    }

    private static long GetFileLength(string path) =>
        File.Exists(path) ? new FileInfo(path).Length : 0;
}
