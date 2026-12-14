using Andreja.Platform.Contracts.Assistant;
using System.Collections.ObjectModel;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;

namespace Andreja.Modules.Assistant;

public sealed class AssistantRuntimeProvider(
    IAssistantProvider provider,
    IAssistantSessionAuditSink auditSink,
    TimeProvider? timeProvider = null) : IAssistantProvider
{
    private readonly IAssistantProvider provider =
        provider ?? throw new ArgumentNullException(nameof(provider));
    private readonly IAssistantSessionAuditSink auditSink =
        auditSink ?? throw new ArgumentNullException(nameof(auditSink));
    private readonly TimeProvider timeProvider = timeProvider ?? TimeProvider.System;

    public ValueTask<AssistantProviderCapabilities> GetCapabilitiesAsync(
        CancellationToken cancellationToken) =>
        provider.GetCapabilitiesAsync(cancellationToken);

    public async ValueTask<IAssistantSession> CreateSessionAsync(
        AssistantSessionRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var frozenRequest = FreezeSessionRequest(request);
        var auditReservation = await auditSink
            .ReserveAsync(3, cancellationToken)
            .ConfigureAwait(false);
        IAssistantSession? session = null;
        var reservationTransferred = false;
        try
        {
            session = await provider
                .CreateSessionAsync(frozenRequest, cancellationToken)
                .ConfigureAwait(false);
            await auditReservation.AppendAsync(
                Audit(
                    request.SessionId,
                    frozenRequest.Context,
                    null,
                    AssistantSessionLifecycleEvent.Created,
                    timeProvider: timeProvider),
                cancellationToken).ConfigureAwait(false);
            var runtimeSession = new RuntimeSession(
                frozenRequest,
                session,
                auditSink,
                auditReservation,
                timeProvider);
            reservationTransferred = true;
            return runtimeSession;
        }
        catch
        {
            if (session is not null)
            {
                await session.DisposeAsync().ConfigureAwait(false);
            }

            throw;
        }
        finally
        {
            if (!reservationTransferred)
            {
                await auditReservation.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private sealed class RuntimeSession(
        AssistantSessionRequest sessionRequest,
        IAssistantSession session,
        IAssistantSessionAuditSink auditSink,
        IAssistantSessionAuditReservation sessionAuditReservation,
        TimeProvider timeProvider) : IAssistantSession
    {
        private const int MaximumCachedRequests = 100;
        private const int MaximumCachedStreamUpdates = 1024;
        private const int MaximumCachedStreamBytes = 256 * 1024;
        private const int MaximumCachedCompletionBytes = 256 * 1024;
        private readonly SemaphoreSlim operationGate = new(1, 1);
        private readonly SemaphoreSlim auditGate = new(1, 1);
        private readonly Dictionary<Guid, CachedRequest> requests = [];
        private readonly System.Collections.Concurrent.ConcurrentDictionary<
            Guid,
            ActiveRequest> activeRequests = new();
        private readonly CancellationTokenSource sessionCancellation = new();
        private int cancelAudited;
        private int closing;
        private int disposed;
        private int disposeStarted;

        public async ValueTask<AssistantResponse> CompleteAsync(
            AssistantRequest request,
            CancellationToken cancellationToken)
        {
            var snapshot = ValidateRequest(request);
            using var operationCancellation =
                CancellationTokenSource.CreateLinkedTokenSource(
                    cancellationToken,
                    sessionCancellation.Token);
            try
            {
                await operationGate
                    .WaitAsync(operationCancellation.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                ThrowIfDisposed();
                throw;
            }

            try
            {
                ThrowIfDisposed();
                if (TryGetCached(snapshot, out var cached))
                {
                    var replayAudit = await auditSink
                        .ReserveAsync(1, cancellationToken)
                        .ConfigureAwait(false);
                    await using (replayAudit.ConfigureAwait(false))
                    {
                        await AppendReplayAuditAsync(
                                cached,
                                replayAudit,
                                cancellationToken)
                            .ConfigureAwait(false);
                        cancellationToken.ThrowIfCancellationRequested();
                        sessionCancellation.Token.ThrowIfCancellationRequested();
                        return cached.ToResponse(snapshot.RequestId);
                    }
                }

                EnsureRequestCapacity();
                var requestAudit = await auditSink
                    .ReserveAsync(2, cancellationToken)
                    .ConfigureAwait(false);
                await using (requestAudit.ConfigureAwait(false))
                {
                    var started = await BeginRequestAsync(
                        snapshot,
                        AssistantRequestMode.Completion,
                        requestAudit,
                        cancellationToken).ConfigureAwait(false);
                    ObjectDisposedException.ThrowIf(
                        !started,
                        this);

                    var providerRequest = snapshot.ToRequest();
                    try
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        sessionCancellation.Token.ThrowIfCancellationRequested();
                        var response = FreezeResponse(await session
                                .CompleteAsync(providerRequest, operationCancellation.Token)
                            .ConfigureAwait(false));
                        if (response.RequestId != snapshot.RequestId)
                        {
                            throw new InvalidOperationException(
                                "The assistant provider returned a different request ID.");
                        }

                        if (AssistantResponseSize(response) > MaximumCachedCompletionBytes)
                        {
                            response = CompletionLimitFailure(snapshot.RequestId);
                        }

                        var completed = CachedRequest.Completed(snapshot, response);
                        requests.Add(snapshot.RequestId, completed);
                        await AppendOutcomeAuditAsync(
                                response.Status,
                                response.Usage,
                                snapshot.RequestId,
                                AssistantRequestMode.Completion,
                                requestAudit)
                            .ConfigureAwait(false);
                        ThrowIfDisposed();
                        return completed.ToResponse(snapshot.RequestId);
                    }
                    catch (OperationCanceledException exception)
                    {
                        CacheCancellation(
                            snapshot,
                            AssistantRequestMode.Completion,
                            exception);
                        await AppendRequestAuditAsync(
                            AssistantSessionLifecycleEvent.RequestCancelled,
                            snapshot.RequestId,
                            AssistantRequestMode.Completion,
                            AssistantResponseStatus.Cancelled,
                            null,
                            requestAudit,
                            CancellationToken.None).ConfigureAwait(false);
                        throw;
                    }
                    catch (Exception exception) when (IsNonFatalProviderException(exception))
                    {
                        await CacheAndAuditFaultAsync(
                                snapshot,
                                AssistantRequestMode.Completion,
                                exception,
                                requestAudit)
                            .ConfigureAwait(false);
                        throw;
                    }
                }
            }
            finally
            {
                operationGate.Release();
            }
        }

        public async IAsyncEnumerable<AssistantStreamUpdate> CompleteStreamingAsync(
            AssistantRequest request,
            [System.Runtime.CompilerServices.EnumeratorCancellation]
            CancellationToken cancellationToken)
        {
            var snapshot = ValidateRequest(request);
            using var operationCancellation =
                CancellationTokenSource.CreateLinkedTokenSource(
                    cancellationToken,
                    sessionCancellation.Token);
            try
            {
                await operationGate
                    .WaitAsync(operationCancellation.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                ThrowIfDisposed();
                throw;
            }

            CachedRequest? replay = null;
            try
            {
                ThrowIfDisposed();
                if (TryGetCached(snapshot, out var cached))
                {
                    var replayAudit = await auditSink
                        .ReserveAsync(1, cancellationToken)
                        .ConfigureAwait(false);
                    await using (replayAudit.ConfigureAwait(false))
                    {
                        await AppendReplayAuditAsync(
                                cached,
                                replayAudit,
                                cancellationToken)
                            .ConfigureAwait(false);
                        replay = cached;
                    }
                }
                else
                {
                    EnsureRequestCapacity();
                    var requestAudit = await auditSink
                        .ReserveAsync(2, cancellationToken)
                        .ConfigureAwait(false);
                    await using (requestAudit.ConfigureAwait(false))
                    {
                        var started = await BeginRequestAsync(
                            snapshot,
                            AssistantRequestMode.Streaming,
                            requestAudit,
                            cancellationToken).ConfigureAwait(false);
                        ObjectDisposedException.ThrowIf(
                            !started,
                            this);

                        var terminal = false;
                        var updates = new List<AssistantStreamUpdate>();
                        var updateBytes = 0;
                        var streamLimitFailure = StreamLimitFailure(snapshot.RequestId);
                        var reservedTerminalBytes = StreamUpdateSize(streamLimitFailure);
                        try
                        {
                            var providerRequest = snapshot.ToRequest();
                            await foreach (var item in ObserveStreamAsync(
                                providerRequest,
                                operationCancellation.Token).ConfigureAwait(false))
                            {
                                operationCancellation.Token.ThrowIfCancellationRequested();
                                if (item.Error is not null)
                                {
                                    if (item.Error.SourceException is OperationCanceledException)
                                    {
                                        CacheCancellation(
                                            snapshot,
                                            AssistantRequestMode.Streaming,
                                            item.Error.SourceException);
                                        terminal = true;
                                        await AppendRequestAuditAsync(
                                            AssistantSessionLifecycleEvent.RequestCancelled,
                                            snapshot.RequestId,
                                            AssistantRequestMode.Streaming,
                                            AssistantResponseStatus.Cancelled,
                                            null,
                                            requestAudit,
                                            CancellationToken.None).ConfigureAwait(false);
                                    }
                                    else
                                    {
                                        CacheFault(
                                            snapshot,
                                            AssistantRequestMode.Streaming,
                                            item.Error.SourceException);
                                        terminal = true;
                                        await AppendRequestAuditAsync(
                                            AssistantSessionLifecycleEvent.RequestFailed,
                                            snapshot.RequestId,
                                            AssistantRequestMode.Streaming,
                                            AssistantResponseStatus.Failed,
                                            null,
                                            requestAudit,
                                            CancellationToken.None).ConfigureAwait(false);
                                    }

                                    item.Error.Throw();
                                }

                                if (item.Update is null)
                                {
                                    var emptyUpdate = new InvalidOperationException(
                                        "The assistant provider stream returned an empty update.");
                                    CacheFault(
                                        snapshot,
                                        AssistantRequestMode.Streaming,
                                        emptyUpdate);
                                    terminal = true;
                                    await AppendRequestAuditAsync(
                                        AssistantSessionLifecycleEvent.RequestFailed,
                                        snapshot.RequestId,
                                        AssistantRequestMode.Streaming,
                                        AssistantResponseStatus.Failed,
                                        null,
                                        requestAudit,
                                        CancellationToken.None).ConfigureAwait(false);
                                    throw emptyUpdate;
                                }

                                var update = FreezeUpdate(item.Update);
                                if (update.RequestId != snapshot.RequestId)
                                {
                                    var wrongRequestId = new InvalidOperationException(
                                        "The assistant provider returned a different request ID.");
                                    CacheFault(
                                        snapshot,
                                        AssistantRequestMode.Streaming,
                                        wrongRequestId);
                                    terminal = true;
                                    await AppendRequestAuditAsync(
                                        AssistantSessionLifecycleEvent.RequestFailed,
                                        snapshot.RequestId,
                                        AssistantRequestMode.Streaming,
                                        AssistantResponseStatus.Failed,
                                        null,
                                        requestAudit,
                                        CancellationToken.None).ConfigureAwait(false);
                                    throw wrongRequestId;
                                }

                                var size = StreamUpdateSize(update);
                                if (updates.Count >= MaximumCachedStreamUpdates - 1
                                    || size
                                        > MaximumCachedStreamBytes
                                            - updateBytes
                                            - reservedTerminalBytes)
                                {
                                    operationCancellation.Cancel();
                                    var terminalUpdates = new List<AssistantStreamUpdate>(
                                        updates)
                                    {
                                        streamLimitFailure,
                                    };
                                    requests.Add(
                                        snapshot.RequestId,
                                        CachedRequest.Completed(
                                            snapshot,
                                            terminalUpdates));
                                    terminal = true;
                                    await AppendRequestAuditAsync(
                                        AssistantSessionLifecycleEvent.RequestFailed,
                                        snapshot.RequestId,
                                        AssistantRequestMode.Streaming,
                                        AssistantResponseStatus.Failed,
                                        null,
                                        requestAudit,
                                        CancellationToken.None).ConfigureAwait(false);
                                    ThrowIfDisposed();
                                    yield return CloneUpdate(streamLimitFailure);
                                    yield break;
                                }

                                updateBytes += size;
                                updates.Add(update);
                                if (update.IsFinal)
                                {
                                    if (update.FinalStatus is null)
                                    {
                                        var missingStatus = new InvalidOperationException(
                                            "The final assistant stream update has no status.");
                                        CacheFault(
                                            snapshot,
                                            AssistantRequestMode.Streaming,
                                            missingStatus);
                                        terminal = true;
                                        await AppendRequestAuditAsync(
                                            AssistantSessionLifecycleEvent.RequestFailed,
                                            snapshot.RequestId,
                                            AssistantRequestMode.Streaming,
                                            AssistantResponseStatus.Failed,
                                            null,
                                            requestAudit,
                                            CancellationToken.None).ConfigureAwait(false);
                                        throw missingStatus;
                                    }

                                    if (update.Usage is null)
                                    {
                                        var missingUsage = new InvalidOperationException(
                                            "The final assistant stream update has no usage.");
                                        CacheFault(
                                            snapshot,
                                            AssistantRequestMode.Streaming,
                                            missingUsage);
                                        terminal = true;
                                        await AppendRequestAuditAsync(
                                            AssistantSessionLifecycleEvent.RequestFailed,
                                            snapshot.RequestId,
                                            AssistantRequestMode.Streaming,
                                            AssistantResponseStatus.Failed,
                                            null,
                                            requestAudit,
                                            CancellationToken.None).ConfigureAwait(false);
                                        throw missingUsage;
                                    }

                                    var completed = CachedRequest.Completed(snapshot, updates);
                                    requests.Add(snapshot.RequestId, completed);
                                    terminal = true;
                                    await AppendOutcomeAuditAsync(
                                            update.FinalStatus.Value,
                                            update.Usage,
                                            snapshot.RequestId,
                                            AssistantRequestMode.Streaming,
                                            requestAudit)
                                        .ConfigureAwait(false);
                                    ThrowIfDisposed();
                                    yield return completed.ToStream(snapshot.RequestId)[^1];
                                    yield break;
                                }

                                ThrowIfDisposed();
                                yield return CloneUpdate(update);
                            }

                            var missingFinal = new InvalidOperationException(
                                "The assistant provider stream ended without a final update.");
                            CacheFault(
                                snapshot,
                                AssistantRequestMode.Streaming,
                                missingFinal);
                            terminal = true;
                            await AppendRequestAuditAsync(
                                AssistantSessionLifecycleEvent.RequestFailed,
                                snapshot.RequestId,
                                AssistantRequestMode.Streaming,
                                AssistantResponseStatus.Failed,
                                null,
                                requestAudit,
                                CancellationToken.None).ConfigureAwait(false);
                            throw missingFinal;
                        }
                        finally
                        {
                            if (!terminal)
                            {
                                CacheCancellation(
                                    snapshot,
                                    AssistantRequestMode.Streaming,
                                    new OperationCanceledException(
                                        "The assistant stream was abandoned."));
                                await AppendRequestAuditAsync(
                                    AssistantSessionLifecycleEvent.RequestCancelled,
                                    snapshot.RequestId,
                                    AssistantRequestMode.Streaming,
                                    AssistantResponseStatus.Cancelled,
                                    null,
                                    requestAudit,
                                    CancellationToken.None).ConfigureAwait(false);
                            }
                        }
                    }
                }
            }
            finally
            {
                operationGate.Release();
            }

            if (replay is null)
            {
                yield break;
            }

            foreach (var update in replay.ToStream(snapshot.RequestId))
            {
                operationCancellation.Token.ThrowIfCancellationRequested();
                yield return update;
                operationCancellation.Token.ThrowIfCancellationRequested();
            }
        }

        public async ValueTask CancelAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfDisposed();
            if (Interlocked.Exchange(ref cancelAudited, 1) != 0)
            {
                return;
            }

            Volatile.Write(ref closing, 1);
            sessionCancellation.Cancel();
            await AppendSessionAuditAsync(
                    AssistantSessionLifecycleEvent.Cancelled,
                    CancellationToken.None)
                .ConfigureAwait(false);
            await session.CancelAsync(cancellationToken).ConfigureAwait(false);
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref disposeStarted, 1) != 0)
            {
                return;
            }

            using (sessionCancellation)
            {
                Volatile.Write(ref closing, 1);
                sessionCancellation.Cancel();
                foreach (var active in activeRequests.Values)
                {
                    await AppendRequestAuditAsync(
                            AssistantSessionLifecycleEvent.RequestCancelled,
                            active.Snapshot.RequestId,
                            active.Mode,
                            AssistantResponseStatus.Cancelled,
                            null,
                            active.Reservation,
                            CancellationToken.None)
                        .ConfigureAwait(false);
                }

                Volatile.Write(ref disposed, 1);
                try
                {
                    try
                    {
                        await session.CancelAsync(CancellationToken.None).ConfigureAwait(false);
                    }
                    finally
                    {
                        await session.DisposeAsync().ConfigureAwait(false);
                    }
                }
                finally
                {
                    try
                    {
                        await AppendSessionAuditAsync(
                                AssistantSessionLifecycleEvent.Disposed,
                                CancellationToken.None)
                            .ConfigureAwait(false);
                    }
                    finally
                    {
                        await sessionAuditReservation.DisposeAsync().ConfigureAwait(false);
                    }
                }
            }
        }

        private async ValueTask<bool> BeginRequestAsync(
            RequestSnapshot snapshot,
            AssistantRequestMode mode,
            IAssistantSessionAuditReservation reservation,
            CancellationToken cancellationToken)
        {
            await auditGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (Volatile.Read(ref closing) != 0
                    || Volatile.Read(ref disposed) != 0)
                {
                    return false;
                }

                await reservation.AppendAsync(
                    Audit(
                        sessionRequest.SessionId,
                        sessionRequest.Context,
                        snapshot.RequestId,
                        AssistantSessionLifecycleEvent.RequestStarted,
                        mode,
                        timeProvider: timeProvider),
                    cancellationToken).ConfigureAwait(false);
                if (!activeRequests.TryAdd(
                        snapshot.RequestId,
                        new(snapshot, mode, reservation)))
                {
                    throw new InvalidOperationException(
                        "The assistant request is already active.");
                }

                return true;
            }
            finally
            {
                auditGate.Release();
            }
        }

        private async ValueTask<bool> AppendRequestAuditAsync(
            AssistantSessionLifecycleEvent lifecycleEvent,
            Guid? requestId,
            AssistantRequestMode? requestMode,
            AssistantResponseStatus? status,
            AssistantUsage? usage,
            IAssistantSessionAuditReservation reservation,
            CancellationToken cancellationToken)
        {
            ActiveRequest? active = null;
            if (requestId is { } id
                && lifecycleEvent
                    is AssistantSessionLifecycleEvent.RequestCompleted
                    or AssistantSessionLifecycleEvent.RequestFailed
                    or AssistantSessionLifecycleEvent.RequestCancelled
                && activeRequests.TryGetValue(id, out active))
            {
                if (!active.TryClaimTerminal())
                {
                    await active.Completion.WaitAsync(cancellationToken)
                        .ConfigureAwait(false);
                    return true;
                }
            }

            try
            {
                await auditGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    if (Volatile.Read(ref disposed) != 0
                        || (Volatile.Read(ref closing) != 0
                            && lifecycleEvent
                                is AssistantSessionLifecycleEvent.RequestStarted
                                or AssistantSessionLifecycleEvent.RequestReplayed))
                    {
                        return false;
                    }

                    await reservation.AppendAsync(
                        Audit(
                            sessionRequest.SessionId,
                            sessionRequest.Context,
                            requestId,
                            lifecycleEvent,
                            requestMode,
                            status,
                            usage,
                            timeProvider),
                        cancellationToken).ConfigureAwait(false);
                    return true;
                }
                finally
                {
                    auditGate.Release();
                }
            }
            finally
            {
                if (active is not null)
                {
                    activeRequests.TryRemove(active.Snapshot.RequestId, out _);
                    active.Complete();
                    if (Volatile.Read(ref closing) != 0)
                    {
                        await active.Reservation.DisposeAsync().ConfigureAwait(false);
                    }
                }
            }
        }

        private async ValueTask CacheAndAuditFaultAsync(
            RequestSnapshot snapshot,
            AssistantRequestMode mode,
            Exception exception,
            IAssistantSessionAuditReservation requestAudit)
        {
            CacheFault(snapshot, mode, exception);
            await AppendRequestAuditAsync(
                    AssistantSessionLifecycleEvent.RequestFailed,
                    snapshot.RequestId,
                    mode,
                    AssistantResponseStatus.Failed,
                    null,
                    requestAudit,
                    CancellationToken.None)
                .ConfigureAwait(false);
        }

        private async IAsyncEnumerable<ProviderStreamItem> ObserveStreamAsync(
            AssistantRequest request,
            [System.Runtime.CompilerServices.EnumeratorCancellation]
            CancellationToken cancellationToken)
        {
            IAsyncEnumerator<AssistantStreamUpdate>? enumerator = null;
            ExceptionDispatchInfo? error = null;
            try
            {
                try
                {
                    enumerator = session
                        .CompleteStreamingAsync(request, cancellationToken)
                        .GetAsyncEnumerator(cancellationToken);
                }
                catch (Exception exception) when (IsNonFatalProviderException(exception))
                {
                    error = ExceptionDispatchInfo.Capture(exception);
                }

                while (error is null && enumerator is not null)
                {
                    bool moved;
                    try
                    {
                        moved = await enumerator.MoveNextAsync().ConfigureAwait(false);
                    }
                    catch (Exception exception) when (IsNonFatalProviderException(exception))
                    {
                        error = ExceptionDispatchInfo.Capture(exception);
                        break;
                    }

                    if (!moved)
                    {
                        yield break;
                    }

                    var current = enumerator.Current;
                    if (current.IsFinal)
                    {
                        try
                        {
                            await enumerator.DisposeAsync().ConfigureAwait(false);
                            enumerator = null;
                        }
                        catch (Exception exception) when (
                            IsNonFatalProviderException(exception))
                        {
                            error = ExceptionDispatchInfo.Capture(exception);
                            break;
                        }
                    }

                    yield return new(current, null);
                }
            }
            finally
            {
                if (enumerator is not null)
                {
                    try
                    {
                        await enumerator.DisposeAsync().ConfigureAwait(false);
                    }
                    catch (Exception exception) when (IsNonFatalProviderException(exception))
                    {
                        error = ExceptionDispatchInfo.Capture(exception);
                    }
                }
            }

            if (error is not null)
            {
                yield return new(null, error);
            }
        }

        private RequestSnapshot ValidateRequest(AssistantRequest request)
        {
            ThrowIfDisposed();
            ArgumentNullException.ThrowIfNull(request);
            if (request.RequestId == Guid.Empty)
            {
                throw new ArgumentException("A request ID is required.", nameof(request));
            }

            return RequestSnapshot.Create(request);
        }

        private void ThrowIfDisposed()
        {
            ObjectDisposedException.ThrowIf(
                Volatile.Read(ref closing) != 0
                    || Volatile.Read(ref disposed) != 0,
                this);
        }

        private void EnsureRequestCapacity()
        {
            if (requests.Count >= MaximumCachedRequests)
            {
                throw new InvalidOperationException(
                    "The assistant session request limit has been reached.");
            }
        }

        private bool TryGetCached(RequestSnapshot snapshot, out CachedRequest cached)
        {
            if (!requests.TryGetValue(snapshot.RequestId, out cached!))
            {
                return false;
            }

            if (!cached.Snapshot.Matches(snapshot))
            {
                throw new InvalidOperationException(
                    "The assistant request ID was reused with a different payload.");
            }

            return true;
        }

        private void CacheCancellation(
            RequestSnapshot snapshot,
            AssistantRequestMode mode,
            Exception exception) =>
            requests.TryAdd(
                snapshot.RequestId,
                CachedRequest.Cancelled(
                    snapshot,
                    mode,
                    ExceptionDispatchInfo.Capture(exception)));

        private void CacheFault(
            RequestSnapshot snapshot,
            AssistantRequestMode mode,
            Exception exception) =>
            requests.TryAdd(
                snapshot.RequestId,
                CachedRequest.Failed(
                    snapshot,
                    mode,
                    ExceptionDispatchInfo.Capture(exception)));

        private ValueTask<bool> AppendReplayAuditAsync(
            CachedRequest cached,
            IAssistantSessionAuditReservation reservation,
            CancellationToken cancellationToken) =>
            AppendRequestAuditAsync(
                AssistantSessionLifecycleEvent.RequestReplayed,
                cached.RequestId,
                cached.Mode,
                cached.Status,
                cached.Usage,
                reservation,
                cancellationToken);

        private async ValueTask AppendOutcomeAuditAsync(
            AssistantResponseStatus status,
            AssistantUsage? usage,
            Guid requestId,
            AssistantRequestMode mode,
            IAssistantSessionAuditReservation reservation)
        {
            await AppendRequestAuditAsync(
                status switch
                {
                    AssistantResponseStatus.Completed =>
                        AssistantSessionLifecycleEvent.RequestCompleted,
                    AssistantResponseStatus.Cancelled =>
                        AssistantSessionLifecycleEvent.RequestCancelled,
                    _ => AssistantSessionLifecycleEvent.RequestFailed,
                },
                requestId,
                mode,
                status,
                usage,
                reservation,
                CancellationToken.None).ConfigureAwait(false);
        }

        private async ValueTask AppendSessionAuditAsync(
            AssistantSessionLifecycleEvent lifecycleEvent,
            CancellationToken cancellationToken)
        {
            await auditGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await sessionAuditReservation.AppendAsync(
                    Audit(
                        sessionRequest.SessionId,
                        sessionRequest.Context,
                        null,
                        lifecycleEvent,
                        timeProvider: timeProvider),
                    cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                auditGate.Release();
            }
        }
    }

    private static AssistantSessionAuditEntry Audit(
        Guid sessionId,
        AssistantExecutionContext context,
        Guid? requestId,
        AssistantSessionLifecycleEvent lifecycleEvent,
        AssistantRequestMode? requestMode = null,
        AssistantResponseStatus? status = null,
        AssistantUsage? usage = null,
        TimeProvider? timeProvider = null) =>
        new(
            Guid.CreateVersion7(),
            sessionId,
            context,
            requestId,
            lifecycleEvent,
            requestMode,
            status,
            usage?.InputUnits,
            usage?.OutputUnits,
            usage?.ToolCount,
            (timeProvider ?? TimeProvider.System).GetUtcNow());

    private static bool IsNonFatalProviderException(Exception exception) =>
        exception is not (
            OutOfMemoryException
            or StackOverflowException
            or AccessViolationException
            or AppDomainUnloadedException
            or BadImageFormatException
            or CannotUnloadAppDomainException);

    private static AssistantSessionRequest FreezeSessionRequest(
        AssistantSessionRequest request) =>
        request with
        {
            AllowedTools = request.AllowedTools
                .Select(tool => tool with
                {
                    InputSchema = tool.InputSchema
                        .Select(field => field with { })
                        .ToArray()
                        .AsReadOnly(),
                    RequiredCapabilities = tool.RequiredCapabilities
                        .ToArray()
                        .AsReadOnly(),
                    AllowedPurposes = tool.AllowedPurposes
                        .ToArray()
                        .AsReadOnly(),
                })
                .ToArray()
                .AsReadOnly(),
        };

    private sealed record RequestSnapshot(
        Guid RequestId,
        string Content,
        string[] AllowedToolNames,
        AssistantMessage[] History)
    {
        public static RequestSnapshot Create(AssistantRequest request) =>
            new(
                request.RequestId,
                request.Content,
                request.AllowedToolNames.ToArray(),
                request.History?.Select(message => message with { }).ToArray() ?? []);

        public AssistantRequest ToRequest() =>
            new(
                RequestId,
                Content,
                AllowedToolNames.ToArray(),
                History.Select(message => message with { }).ToArray());

        public bool Matches(RequestSnapshot other) =>
            RequestId == other.RequestId
            && string.Equals(Content, other.Content, StringComparison.Ordinal)
            && AllowedToolNames.SequenceEqual(
                other.AllowedToolNames,
                StringComparer.Ordinal)
            && History.SequenceEqual(other.History, AssistantMessageComparer.Instance);
    }

    private sealed class AssistantMessageComparer : IEqualityComparer<AssistantMessage>
    {
        public static AssistantMessageComparer Instance { get; } = new();

        public bool Equals(AssistantMessage? x, AssistantMessage? y) =>
            x is not null
            && y is not null
            && x.Role == y.Role
            && string.Equals(x.Content, y.Content, StringComparison.Ordinal);

        public int GetHashCode(AssistantMessage obj) =>
            HashCode.Combine(obj.Role, obj.Content);
    }

    private sealed record CachedRequest(
        RequestSnapshot Snapshot,
        AssistantRequestMode Mode,
        AssistantResponse? Response,
        IReadOnlyList<AssistantStreamUpdate>? StreamUpdates,
        ExceptionDispatchInfo? Fault)
    {
        public Guid RequestId => Snapshot.RequestId;

        public AssistantResponseStatus? Status =>
            Fault?.SourceException is OperationCanceledException
                ? AssistantResponseStatus.Cancelled
                : Fault is not null
                    ? AssistantResponseStatus.Failed
                    : Response?.Status
                        ?? StreamUpdates?.LastOrDefault(
                            static update => update.IsFinal)?.FinalStatus;

        public AssistantUsage? Usage =>
            Response?.Usage
            ?? StreamUpdates?.LastOrDefault(static update => update.IsFinal)?.Usage;

        public static CachedRequest Completed(
            RequestSnapshot snapshot,
            AssistantResponse response) =>
            new(
                snapshot,
                AssistantRequestMode.Completion,
                response,
                null,
                null);

        public static CachedRequest Completed(
            RequestSnapshot snapshot,
            List<AssistantStreamUpdate> updates) =>
            new(
                snapshot,
                AssistantRequestMode.Streaming,
                null,
                updates.ToArray(),
                null);

        public static CachedRequest Cancelled(
            RequestSnapshot snapshot,
            AssistantRequestMode mode,
            ExceptionDispatchInfo fault) =>
            new(snapshot, mode, null, null, fault);

        public static CachedRequest Failed(
            RequestSnapshot snapshot,
            AssistantRequestMode mode,
            ExceptionDispatchInfo fault) =>
            new(snapshot, mode, null, null, fault);

        public AssistantResponse ToResponse(Guid requestId)
        {
            Fault?.Throw();
            if (Response is not null)
            {
                return FreezeResponse(Response with { RequestId = requestId });
            }

            var final = StreamUpdates?.LastOrDefault(static update => update.IsFinal)
                ?? throw new InvalidOperationException(
                    "The cached assistant stream has no final update.");
            var toolCalls = final.ToolCalls.Count > 0
                ? final.ToolCalls
                : StreamUpdates!
                    .Where(static update => !update.IsFinal)
                    .SelectMany(static update => update.ToolCalls)
                    .ToArray();
            return new(
                requestId,
                final.FinalStatus!.Value,
                string.Concat(StreamUpdates!.Select(update => update.ContentDelta)),
                FreezeToolCalls(toolCalls),
                final.Usage
                    ?? throw new InvalidOperationException(
                        "The final assistant stream update has no usage."),
                final.Failure);
        }

        public AssistantStreamUpdate[] ToStream(Guid requestId)
        {
            Fault?.Throw();
            if (StreamUpdates is not null)
            {
                return StreamUpdates
                    .Select(update => CloneUpdate(update) with { RequestId = requestId })
                    .ToArray();
            }

            return
            [
                CloneUpdate(new(
                    requestId,
                    Response!.Content,
                    Response.ToolCalls,
                    true,
                    Response.Status,
                    Response.Usage,
                    Response.Failure)),
            ];
        }
    }

    private sealed record ProviderStreamItem(
        AssistantStreamUpdate? Update,
        ExceptionDispatchInfo? Error);

    private sealed class ActiveRequest(
        RequestSnapshot snapshot,
        AssistantRequestMode mode,
        IAssistantSessionAuditReservation reservation)
    {
        private readonly TaskCompletionSource completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int terminalClaimed;

        public RequestSnapshot Snapshot { get; } = snapshot;

        public AssistantRequestMode Mode { get; } = mode;

        public IAssistantSessionAuditReservation Reservation { get; } = reservation;

        public Task Completion => completion.Task;

        public bool TryClaimTerminal() =>
            Interlocked.Exchange(ref terminalClaimed, 1) == 0;

        public void Complete() => completion.TrySetResult();
    }

    private static AssistantResponse FreezeResponse(AssistantResponse response) =>
        response with
        {
            ToolCalls = FreezeToolCalls(response.ToolCalls),
        };

    private static AssistantStreamUpdate FreezeUpdate(AssistantStreamUpdate update) =>
        update with
        {
            ToolCalls = FreezeToolCalls(update.ToolCalls),
        };

    private static AssistantStreamUpdate CloneUpdate(AssistantStreamUpdate update) =>
        FreezeUpdate(update);

    private static ReadOnlyCollection<AssistantToolCall> FreezeToolCalls(
        IReadOnlyList<AssistantToolCall> toolCalls) =>
        toolCalls
            .Select(call => call with
            {
                Arguments = new ReadOnlyDictionary<string, JsonElement>(
                    call.Arguments.ToDictionary(
                        pair => pair.Key,
                        pair => pair.Value.Clone(),
                        StringComparer.Ordinal)),
            })
            .ToArray()
            .AsReadOnly();

    private static int StreamUpdateSize(AssistantStreamUpdate update)
    {
        var bytes = Encoding.UTF8.GetByteCount(update.ContentDelta ?? string.Empty);
        foreach (var call in update.ToolCalls)
        {
            bytes = checked(bytes + Encoding.UTF8.GetByteCount(call.ToolName));
            foreach (var argument in call.Arguments)
            {
                bytes = checked(
                    bytes
                    + Encoding.UTF8.GetByteCount(argument.Key)
                    + Encoding.UTF8.GetByteCount(argument.Value.GetRawText()));
            }
        }

        if (update.Failure is { } failure)
        {
            bytes = checked(
                bytes
                + Encoding.UTF8.GetByteCount(failure.Code)
                + Encoding.UTF8.GetByteCount(failure.Message));
        }

        if (update.Usage is { } usage)
        {
            bytes = checked(
                bytes
                + Encoding.UTF8.GetByteCount(usage.Provider)
                + Encoding.UTF8.GetByteCount(usage.Model)
                + Encoding.UTF8.GetByteCount(usage.ResultClass));
        }

        return bytes;
    }

    private static int AssistantResponseSize(AssistantResponse response) =>
        StreamUpdateSize(new(
            response.RequestId,
            response.Content,
            response.ToolCalls,
            true,
            response.Status,
            response.Usage,
            response.Failure));

    private static AssistantResponse CompletionLimitFailure(Guid requestId) =>
        new(
            requestId,
            AssistantResponseStatus.Failed,
            null,
            [],
            new(
                "assistant-runtime",
                "bounded-completion",
                null,
                null,
                TimeSpan.Zero,
                "provider-response-limit-exceeded",
                0,
                0),
            new(
                "provider-response-limit-exceeded",
                "The assistant provider response exceeded the runtime retention limit.",
                false));

    private static AssistantStreamUpdate StreamLimitFailure(Guid requestId) =>
        new(
            requestId,
            null,
            [],
            true,
            AssistantResponseStatus.Failed,
            new(
                "assistant-runtime",
                "bounded-stream",
                null,
                null,
                TimeSpan.Zero,
                "provider-stream-limit-exceeded",
                0,
                0),
            new(
                "provider-stream-limit-exceeded",
                "The assistant provider stream exceeded the runtime size or update limit.",
                false));
}
