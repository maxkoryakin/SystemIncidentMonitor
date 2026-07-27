using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using SystemIncidentMonitor.Application.Contracts;
using SystemIncidentMonitor.Application.Models;
using SystemIncidentMonitor.Core.Contracts;
using SystemIncidentMonitor.Core.Models;

namespace SystemIncidentMonitor.Infrastructure.Persistence;

public sealed class ResilientDiagnosticEventStore :
    IDiagnosticEventStore,
    IDiagnosticEventQueryService,
    IDiagnosticPersistenceHealthService
{
    private static readonly Action<ILogger, string, Exception?>
        FallbackActivated = LoggerMessage.Define<string>(
            LogLevel.Error,
            new EventId(300, nameof(FallbackActivated)),
            "Persistent event storage became unavailable. " +
            "Session-only mode is active with error code {ErrorCode}.");

    private readonly SqlitePersistenceOptions _options;
    private readonly SqliteDiagnosticEventStore _primary;
    private readonly BoundedSessionEventStore _fallback;
    private readonly IClock _clock;
    private readonly ILogger<ResilientDiagnosticEventStore> _logger;
    private int _mode;
    private int _initialized;
    private long _fallbackActivationCount;
    private string? _lastErrorCode;
    private DateTimeOffset? _lastFailureUtc;
    private bool _disposed;

    public ResilientDiagnosticEventStore(
        SqlitePersistenceOptions options,
        SqliteDiagnosticEventStore primary,
        BoundedSessionEventStore fallback,
        IClock clock,
        ILogger<ResilientDiagnosticEventStore> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(primary);
        ArgumentNullException.ThrowIfNull(fallback);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(logger);

        _options = options;
        _primary = primary;
        _fallback = fallback;
        _clock = clock;
        _logger = logger;
        _mode = (int)(
            options.StartInSessionOnlyMode
                ? PersistenceMode.SessionOnly
                : PersistenceMode.Sqlite);
    }

    public async ValueTask InitializeAsync(
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _fallback.InitializeAsync(cancellationToken)
            .ConfigureAwait(false);

        if (GetMode() == PersistenceMode.Sqlite)
        {
            try
            {
                await _primary.InitializeAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (DiagnosticPersistenceException exception)
            {
                ActivateFallback(exception.ErrorCode);
            }
        }

        Volatile.Write(ref _initialized, 1);
    }

    public async ValueTask AppendBatchAsync(
        IReadOnlyList<DiagnosticEvent> events,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(events);
        ObjectDisposedException.ThrowIf(_disposed, this);
        await EnsureInitializedAsync(cancellationToken)
            .ConfigureAwait(false);

        if (GetMode() == PersistenceMode.Sqlite)
        {
            try
            {
                await _primary
                    .AppendBatchAsync(events, cancellationToken)
                    .ConfigureAwait(false);
                return;
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (DiagnosticPersistenceException exception)
            {
                ActivateFallback(exception.ErrorCode);
            }
        }

        await _fallback
            .AppendBatchAsync(events, cancellationToken)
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

        IReadOnlyList<DiagnosticEvent> results;

        if (GetMode() == PersistenceMode.Sqlite)
        {
            try
            {
                results = await MaterializeAsync(
                        _primary.QueryAsync(query, cancellationToken),
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (DiagnosticPersistenceException exception)
            {
                ActivateFallback(exception.ErrorCode);
                results = await MaterializeAsync(
                        _fallback.QueryAsync(query, cancellationToken),
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        else
        {
            results = await MaterializeAsync(
                    _fallback.QueryAsync(query, cancellationToken),
                    cancellationToken)
                .ConfigureAwait(false);
        }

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

        if (GetMode() == PersistenceMode.Sqlite)
        {
            try
            {
                return await _primary
                    .PurgeAsync(retentionPolicy, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (DiagnosticPersistenceException exception)
            {
                ActivateFallback(exception.ErrorCode);
            }
        }

        return await _fallback
            .PurgeAsync(retentionPolicy, cancellationToken)
            .ConfigureAwait(false);
    }

    public DiagnosticPersistenceHealth GetSnapshot()
    {
        lock (_fallback)
        {
            return new DiagnosticPersistenceHealth(
                GetMode(),
                Volatile.Read(ref _initialized) == 1,
                _lastErrorCode,
                _lastFailureUtc,
                Interlocked.Read(ref _fallbackActivationCount));
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await _primary.DisposeAsync().ConfigureAwait(false);
        await _fallback.DisposeAsync().ConfigureAwait(false);
    }

    private async ValueTask EnsureInitializedAsync(
        CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _initialized) == 0)
        {
            await InitializeAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private void ActivateFallback(string errorCode)
    {
        int previous = Interlocked.Exchange(
            ref _mode,
            (int)PersistenceMode.SessionOnly);

        lock (_fallback)
        {
            _lastErrorCode = errorCode;
            _lastFailureUtc = _clock.UtcNow.ToUniversalTime();
        }

        if (previous != (int)PersistenceMode.SessionOnly)
        {
            Interlocked.Increment(ref _fallbackActivationCount);
            FallbackActivated(_logger, errorCode, null);
        }
    }

    private PersistenceMode GetMode() =>
        (PersistenceMode)Volatile.Read(ref _mode);

    private static async ValueTask<IReadOnlyList<DiagnosticEvent>>
        MaterializeAsync(
            IAsyncEnumerable<DiagnosticEvent> events,
            CancellationToken cancellationToken)
    {
        var results = new List<DiagnosticEvent>();

        await foreach (DiagnosticEvent diagnosticEvent in events
                           .WithCancellation(cancellationToken)
                           .ConfigureAwait(false))
        {
            results.Add(diagnosticEvent);
        }

        return results;
    }
}
