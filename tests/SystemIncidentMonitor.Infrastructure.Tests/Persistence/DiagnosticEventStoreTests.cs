using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using SystemIncidentMonitor.Application.Contracts;
using SystemIncidentMonitor.Application.Models;
using SystemIncidentMonitor.Application.Services;
using SystemIncidentMonitor.Core.Contracts;
using SystemIncidentMonitor.Core.Models;
using SystemIncidentMonitor.Core.Services;
using SystemIncidentMonitor.Infrastructure.Persistence;
using Xunit;

namespace SystemIncidentMonitor.Infrastructure.Tests.Persistence;

public sealed class DiagnosticEventStoreTests
{
    [Fact]
    public async Task InitializeCreatesVersionedSchemaAndIsIdempotent()
    {
        await using var environment = new PersistenceTestEnvironment();
        SqliteDiagnosticEventStore store = environment.CreateSqliteStore();

        await store.InitializeAsync(
            TestContext.Current.CancellationToken);
        await store.InitializeAsync(
            TestContext.Current.CancellationToken);

        using SqliteConnection connection =
            environment.OpenDatabaseConnection();
        using SqliteCommand versionCommand = connection.CreateCommand();
        versionCommand.CommandText = "PRAGMA user_version;";
        long version = (long)(
            versionCommand.ExecuteScalar()
            ?? throw new InvalidOperationException());

        using SqliteCommand tableCommand = connection.CreateCommand();
        tableCommand.CommandText =
            """
            SELECT COUNT(*)
            FROM sqlite_master
            WHERE type = 'table' AND name = 'diagnostic_events';
            """;
        long tableCount = (long)(
            tableCommand.ExecuteScalar()
            ?? throw new InvalidOperationException());

        Assert.Equal(
            SqliteDiagnosticEventStore.CurrentSchemaVersion,
            version);
        Assert.Equal(1, tableCount);

        await store.DisposeAsync();
    }

    [Fact]
    public async Task AppendRoundTripsStructuredDataAndIgnoresDuplicateIds()
    {
        await using var environment = new PersistenceTestEnvironment();
        SqliteDiagnosticEventStore store = environment.CreateSqliteStore();
        Guid sessionId = Guid.NewGuid();
        DiagnosticEvent expected = environment
            .CreateEvent(
                DateTimeOffset.Parse(
                    "2026-07-27T12:34:56.789Z",
                    CultureInfo.InvariantCulture),
                "USB device returned",
                source: "Test USB source",
                category: EventCategory.Device,
                severity: DiagnosticSeverity.Warning)
            .WithPipelineIdentity(sessionId, 42);

        await store.AppendBatchAsync(
            [expected, expected],
            TestContext.Current.CancellationToken);

        DiagnosticEvent actual = Assert.Single(
            await MaterializeAsync(
                store.QueryAsync(
                    new DiagnosticEventQuery(),
                    TestContext.Current.CancellationToken)));

        Assert.Equal(expected.EventId, actual.EventId);
        Assert.Equal(expected.SessionId, actual.SessionId);
        Assert.Equal(expected.Sequence, actual.Sequence);
        Assert.Equal(expected.TimestampUtc, actual.TimestampUtc);
        Assert.Equal(expected.TimestampLocal, actual.TimestampLocal);
        Assert.Equal(expected.CollectorId, actual.CollectorId);
        Assert.Equal(expected.Category, actual.Category);
        Assert.Equal(expected.Severity, actual.Severity);
        Assert.Equal(expected.EventType, actual.EventType);
        Assert.Equal(expected.Source, actual.Source);
        Assert.Equal(expected.Summary, actual.Summary);
        Assert.Equal(
            expected.DetailedDescription,
            actual.DetailedDescription);
        Assert.Equal("usb\\vid_1234&pid_5678", actual.DeviceInstanceId);
        Assert.Equal("test-value", actual.CorrelationProperties["test-key"]);
        Assert.Equal(
            "round-trip",
            actual.RawPayload?.GetProperty("kind").GetString());

        await store.DisposeAsync();
    }

    [Fact]
    public async Task QueryAppliesFiltersSearchAndStableOrdering()
    {
        await using var environment = new PersistenceTestEnvironment();
        SqliteDiagnosticEventStore store = environment.CreateSqliteStore();
        DateTimeOffset firstTime = DateTimeOffset.Parse(
            "2026-07-27T10:00:00.000Z",
            CultureInfo.InvariantCulture);
        Guid sessionId = Guid.NewGuid();
        DiagnosticEvent first = environment
            .CreateEvent(
                firstTime,
                "Controller disconnected",
                collectorId: "device",
                category: EventCategory.Device)
            .WithPipelineIdentity(sessionId, 1);
        DiagnosticEvent second = environment
            .CreateEvent(
                firstTime,
                "Controller returned 100%",
                collectorId: "device",
                category: EventCategory.Device,
                severity: DiagnosticSeverity.Warning)
            .WithPipelineIdentity(sessionId, 2);
        DiagnosticEvent third = environment
            .CreateEvent(
                firstTime.AddSeconds(1),
                "Unrelated process",
                collectorId: "process",
                category: EventCategory.Process)
            .WithPipelineIdentity(sessionId, 3);

        await store.AppendBatchAsync(
            [first, second, third],
            TestContext.Current.CancellationToken);

        var query = new DiagnosticEventQuery(
            fromUtc: firstTime,
            toUtc: firstTime,
            collectorIds: ["device"],
            categories: [EventCategory.Device],
            severities: [DiagnosticSeverity.Warning],
            searchText: "100%",
            newestFirst: true);
        IReadOnlyList<DiagnosticEvent> filtered =
            await MaterializeAsync(
                store.QueryAsync(
                    query,
                    TestContext.Current.CancellationToken));
        IReadOnlyList<DiagnosticEvent> ordered =
            await MaterializeAsync(
                store.QueryAsync(
                    new DiagnosticEventQuery(),
                    TestContext.Current.CancellationToken));

        Assert.Equal(second.EventId, Assert.Single(filtered).EventId);
        Assert.Equal(
            [first.EventId, second.EventId, third.EventId],
            ordered.Select(item => item.EventId));

        await store.DisposeAsync();
    }

    [Fact]
    public async Task BusyDatabaseRetriesThenCompletesAfterLockIsReleased()
    {
        await using var environment = new PersistenceTestEnvironment();
        var controlledDelay = new ControlledDelay();
        SqliteDiagnosticEventStore store = environment.CreateSqliteStore(
            retryCount: 2,
            delay: controlledDelay);
        CancellationToken cancellationToken =
            TestContext.Current.CancellationToken;
        await store.InitializeAsync(cancellationToken);

        using SqliteConnection lockingConnection =
            environment.OpenDatabaseConnection();
        using SqliteCommand lockCommand =
            lockingConnection.CreateCommand();
        lockCommand.CommandText =
            "PRAGMA busy_timeout = 0; BEGIN IMMEDIATE;";
        lockCommand.ExecuteNonQuery();

        Task appendTask = store
            .AppendBatchAsync(
                [
                    environment.CreateEvent(
                        DateTimeOffset.Parse(
                            "2026-07-27T11:00:00.000Z",
                            CultureInfo.InvariantCulture),
                        "Retry test"),
                ],
                cancellationToken)
            .AsTask();

        await controlledDelay
            .WaitUntilRequestedAsync(cancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

        using SqliteCommand unlockCommand =
            lockingConnection.CreateCommand();
        unlockCommand.CommandText = "ROLLBACK;";
        unlockCommand.ExecuteNonQuery();
        controlledDelay.Release();
        await appendTask;

        Assert.Single(
            await MaterializeAsync(
                store.QueryAsync(
                    new DiagnosticEventQuery(),
                    cancellationToken)));

        await store.DisposeAsync();
    }

    [Fact]
    public async Task RetentionRemovesOldAndOversizeHistoryInBatches()
    {
        await using var environment = new PersistenceTestEnvironment();
        SqliteDiagnosticEventStore store = environment.CreateSqliteStore(
            retentionDeleteBatchSize: 3);
        DateTimeOffset now = environment.Clock.UtcNow;
        DiagnosticEvent oldEvent = environment.CreateEvent(
            now.AddDays(-2),
            "Old event");
        DiagnosticEvent currentEvent = environment.CreateEvent(
            now,
            "Current event");
        CancellationToken cancellationToken =
            TestContext.Current.CancellationToken;

        await store.AppendBatchAsync(
            [oldEvent, currentEvent],
            cancellationToken);
        RetentionResult ageResult = await store.PurgeAsync(
            new RetentionPolicy(
                TimeSpan.FromDays(1),
                maximumDatabaseBytes: null),
            cancellationToken);

        Assert.Equal(1, ageResult.DeletedEventCount);
        Assert.Equal(
            currentEvent.EventId,
            Assert.Single(
                await MaterializeAsync(
                    store.QueryAsync(
                        new DiagnosticEventQuery(),
                        cancellationToken))).EventId);

        string largeValue = new('x', 20_000);
        DiagnosticEvent[] largeEvents = Enumerable
            .Range(0, 24)
            .Select(
                index => environment.CreateEvent(
                    now.AddSeconds(index + 1),
                    $"Large event {index}",
                    rawValue: largeValue))
            .ToArray();
        await store.AppendBatchAsync(largeEvents, cancellationToken);
        RetentionResult sizeResult = await store.PurgeAsync(
            new RetentionPolicy(
                maximumAge: null,
                maximumDatabaseBytes: 100_000),
            cancellationToken);
        IReadOnlyList<DiagnosticEvent> remaining =
            await MaterializeAsync(
                store.QueryAsync(
                    new DiagnosticEventQuery(),
                    cancellationToken));

        Assert.True(sizeResult.DeletedEventCount > 0);
        Assert.True(
            sizeResult.DatabaseBytesAfter <=
            sizeResult.DatabaseBytesBefore);
        Assert.True(remaining.Count < largeEvents.Length + 1);

        await store.DisposeAsync();
    }

    [Fact]
    public async Task NewerSchemaFailsWithSanitizedVersionCode()
    {
        await using var environment = new PersistenceTestEnvironment();

        using (SqliteConnection connection =
               environment.OpenDatabaseConnection())
        {
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText =
                $"PRAGMA user_version = " +
                $"{SqliteDiagnosticEventStore.CurrentSchemaVersion + 1};";
            command.ExecuteNonQuery();
        }

        SqliteDiagnosticEventStore store = environment.CreateSqliteStore();
        DiagnosticPersistenceException exception =
            await Assert.ThrowsAsync<DiagnosticPersistenceException>(
                () => store
                    .InitializeAsync(
                        TestContext.Current.CancellationToken)
                    .AsTask());

        Assert.Equal(
            "database-version-unsupported",
            exception.ErrorCode);
        Assert.IsType<UnsupportedDatabaseVersionException>(
            exception.InnerException);

        await store.DisposeAsync();
    }

    [Fact]
    public async Task DamagedDatabaseFallsBackWithoutReplacingOriginalFile()
    {
        await using var environment = new PersistenceTestEnvironment();
        byte[] damagedContents = "not a sqlite database"u8.ToArray();
        Directory.CreateDirectory(
            Path.GetDirectoryName(environment.DatabasePath)!);
        await File.WriteAllBytesAsync(
            environment.DatabasePath,
            damagedContents,
            TestContext.Current.CancellationToken);
        ResilientDiagnosticEventStore store =
            environment.CreateResilientStore();

        await store.InitializeAsync(
            TestContext.Current.CancellationToken);
        DiagnosticPersistenceHealth health = store.GetSnapshot();

        Assert.Equal(PersistenceMode.SessionOnly, health.Mode);
        Assert.True(health.IsInitialized);
        Assert.Equal(1, health.FallbackActivationCount);
        Assert.Equal(
            damagedContents,
            await File.ReadAllBytesAsync(
                environment.DatabasePath,
                TestContext.Current.CancellationToken));

        DiagnosticEvent diagnosticEvent = environment.CreateEvent(
            DateTimeOffset.UtcNow,
            "Held in session memory");
        await store.AppendBatchAsync(
            [diagnosticEvent],
            TestContext.Current.CancellationToken);

        Assert.Equal(
            diagnosticEvent.EventId,
            Assert.Single(
                await MaterializeAsync(
                    store.QueryAsync(
                        new DiagnosticEventQuery(),
                        TestContext.Current.CancellationToken))).EventId);

        await store.DisposeAsync();
    }

    [Fact]
    public async Task ExplicitSessionOnlyModeDoesNotCreateDatabase()
    {
        await using var environment = new PersistenceTestEnvironment();
        ResilientDiagnosticEventStore store =
            environment.CreateResilientStore(
                startInSessionOnlyMode: true);

        await store.InitializeAsync(
            TestContext.Current.CancellationToken);

        DiagnosticPersistenceHealth health = store.GetSnapshot();
        Assert.Equal(PersistenceMode.SessionOnly, health.Mode);
        Assert.True(health.IsInitialized);
        Assert.Equal(0, health.FallbackActivationCount);
        Assert.Null(health.LastErrorCode);
        Assert.False(File.Exists(environment.DatabasePath));

        await store.DisposeAsync();
    }

    [Fact]
    public async Task SessionStoreEnforcesAgeCountAndSizeBounds()
    {
        await using var environment = new PersistenceTestEnvironment(
            sessionCapacity: 2,
            sessionMaximumAge: TimeSpan.FromMinutes(10));
        BoundedSessionEventStore store =
            environment.CreateSessionStore();
        DateTimeOffset now = environment.Clock.UtcNow;

        await store.AppendBatchAsync(
            [
                environment.CreateEvent(
                    now.AddHours(-1),
                    "Expired"),
                environment.CreateEvent(
                    now.AddMinutes(-2),
                    "First retained"),
                environment.CreateEvent(
                    now.AddMinutes(-1),
                    "Second retained"),
                environment.CreateEvent(
                    now,
                    "Newest retained"),
            ],
            TestContext.Current.CancellationToken);
        IReadOnlyList<DiagnosticEvent> afterCapacity =
            await MaterializeAsync(
                store.QueryAsync(
                    new DiagnosticEventQuery(),
                    TestContext.Current.CancellationToken));

        Assert.Equal(
            ["Second retained", "Newest retained"],
            afterCapacity.Select(item => item.Summary));

        RetentionResult purgeResult = await store.PurgeAsync(
            new RetentionPolicy(
                maximumAge: null,
                maximumDatabaseBytes: 1),
            TestContext.Current.CancellationToken);

        Assert.Equal(2, purgeResult.DeletedEventCount);
        Assert.Empty(
            await MaterializeAsync(
                store.QueryAsync(
                    new DiagnosticEventQuery(),
                    TestContext.Current.CancellationToken)));

        await store.DisposeAsync();
    }

    [Fact]
    public async Task CancelledOperationDoesNotWrite()
    {
        await using var environment = new PersistenceTestEnvironment();
        SqliteDiagnosticEventStore store = environment.CreateSqliteStore();
        await store.InitializeAsync(
            TestContext.Current.CancellationToken);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => store
                .AppendBatchAsync(
                    [
                        environment.CreateEvent(
                            DateTimeOffset.UtcNow,
                            "Cancelled"),
                    ],
                    cancellation.Token)
                .AsTask());
        Assert.Empty(
            await MaterializeAsync(
                store.QueryAsync(
                    new DiagnosticEventQuery(),
                    TestContext.Current.CancellationToken)));

        await store.DisposeAsync();
    }

    private static async Task<IReadOnlyList<DiagnosticEvent>>
        MaterializeAsync(
            IAsyncEnumerable<DiagnosticEvent> events)
    {
        var results = new List<DiagnosticEvent>();

        await foreach (DiagnosticEvent diagnosticEvent in events)
        {
            results.Add(diagnosticEvent);
        }

        return results;
    }

    private sealed class PersistenceTestEnvironment : IAsyncDisposable
    {
        private readonly string _directory;
        private readonly int _sessionCapacity;
        private readonly TimeSpan _sessionMaximumAge;

        public PersistenceTestEnvironment(
            int sessionCapacity = 10_000,
            TimeSpan? sessionMaximumAge = null)
        {
            _directory = Path.Combine(
                Path.GetTempPath(),
                "SystemIncidentMonitor.Tests",
                Guid.NewGuid().ToString("N"));
            DatabasePath = Path.Combine(
                _directory,
                "events.db");
            _sessionCapacity = sessionCapacity;
            _sessionMaximumAge =
                sessionMaximumAge ?? TimeSpan.FromHours(1);
            Clock = new FixedClock(
                DateTimeOffset.Parse(
                    "2026-07-27T12:00:00.000Z",
                    CultureInfo.InvariantCulture));
            Normalizer = new DiagnosticEventNormalizer(
                Clock,
                new Version7EventIdGenerator());
        }

        public string DatabasePath { get; }

        public FixedClock Clock { get; }

        private DiagnosticEventNormalizer Normalizer { get; }

        public SqliteDiagnosticEventStore CreateSqliteStore(
            int retryCount = 1,
            int retentionDeleteBatchSize = 1_000,
            IAsyncDelay? delay = null)
        {
            var options = CreateOptions(
                retryCount,
                retentionDeleteBatchSize);
            return new SqliteDiagnosticEventStore(
                options,
                Normalizer,
                Clock,
                delay ?? new SystemAsyncDelay());
        }

        public BoundedSessionEventStore CreateSessionStore()
        {
            return new BoundedSessionEventStore(
                CreateOptions(),
                Clock);
        }

        public ResilientDiagnosticEventStore CreateResilientStore(
            bool startInSessionOnlyMode = false)
        {
            SqlitePersistenceOptions options = CreateOptions(
                startInSessionOnlyMode: startInSessionOnlyMode);
            return new ResilientDiagnosticEventStore(
                options,
                new SqliteDiagnosticEventStore(
                    options,
                    Normalizer,
                    Clock,
                    new SystemAsyncDelay()),
                new BoundedSessionEventStore(options, Clock),
                Clock,
                NullLogger<ResilientDiagnosticEventStore>.Instance);
        }

        public DiagnosticEvent CreateEvent(
            DateTimeOffset timestampUtc,
            string summary,
            string collectorId = "test.collector",
            string source = "Test source",
            EventCategory category = EventCategory.Other,
            DiagnosticSeverity severity =
                DiagnosticSeverity.Information,
            string rawValue = "round-trip")
        {
            using JsonDocument document = JsonDocument.Parse(
                JsonSerializer.Serialize(
                    new
                    {
                        kind = rawValue,
                        nested = new
                        {
                            value = 7,
                        },
                    }));

            return Normalizer.Normalize(
                new DiagnosticEventDraft
                {
                    TimestampUtc = timestampUtc,
                    TimestampLocal = timestampUtc.ToOffset(
                        TimeSpan.FromHours(-4)),
                    CollectorId = collectorId,
                    Category = category,
                    Severity = severity,
                    EventType = "test-event",
                    Source = source,
                    Summary = summary,
                    DetailedDescription =
                        "Detailed test description",
                    DeviceInstanceId =
                        @"usb\vid_1234&pid_5678",
                    ProcessId = 1234,
                    ServiceName = "TestService",
                    WindowsEventId = 42,
                    ProviderName = "Test.Provider",
                    CorrelationProperties =
                        new Dictionary<string, string>
                        {
                            ["test-key"] = "test-value",
                        },
                    RawPayload = document.RootElement.Clone(),
                });
        }

        public SqliteConnection OpenDatabaseConnection()
        {
            Directory.CreateDirectory(_directory);
            var connection = new SqliteConnection(
                new SqliteConnectionStringBuilder
                {
                    DataSource = DatabasePath,
                    Mode = SqliteOpenMode.ReadWriteCreate,
                    Pooling = false,
                }.ToString());
            connection.Open();
            return connection;
        }

        public ValueTask DisposeAsync()
        {
            if (Directory.Exists(_directory))
            {
                string expectedParent = Path.GetFullPath(
                    Path.Combine(
                        Path.GetTempPath(),
                        "SystemIncidentMonitor.Tests"));
                string resolvedDirectory =
                    Path.GetFullPath(_directory);

                if (resolvedDirectory.StartsWith(
                        expectedParent +
                        Path.DirectorySeparatorChar,
                        StringComparison.OrdinalIgnoreCase))
                {
                    Directory.Delete(
                        resolvedDirectory,
                        recursive: true);
                }
            }

            return ValueTask.CompletedTask;
        }

        private SqlitePersistenceOptions CreateOptions(
            int retryCount = 1,
            int retentionDeleteBatchSize = 1_000,
            bool startInSessionOnlyMode = false) =>
            new(
                DatabasePath,
                startInSessionOnlyMode:
                    startInSessionOnlyMode,
                retryCount: retryCount,
                initialRetryDelay: TimeSpan.FromMilliseconds(5),
                maximumRetryDelay: TimeSpan.FromMilliseconds(20),
                retentionDeleteBatchSize:
                    retentionDeleteBatchSize,
                sessionEventCapacity: _sessionCapacity,
                sessionMaximumAge: _sessionMaximumAge);
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } =
            utcNow.ToUniversalTime();

        public DateTimeOffset ToLocalTime(DateTimeOffset utcTimestamp) =>
            utcTimestamp.ToUniversalTime();
    }

    private sealed class ControlledDelay : IAsyncDelay
    {
        private readonly TaskCompletionSource<bool> _requested =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<bool> _released =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async ValueTask DelayAsync(
            TimeSpan delay,
            CancellationToken cancellationToken)
        {
            _requested.TrySetResult(true);
            await _released.Task
                .WaitAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        public Task<bool> WaitUntilRequestedAsync(
            CancellationToken cancellationToken) =>
            _requested.Task.WaitAsync(cancellationToken);

        public void Release() => _released.TrySetResult(true);
    }
}
