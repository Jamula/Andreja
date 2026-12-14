using Andreja.Platform.Contracts.Assistant;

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
        var session = await provider
            .CreateSessionAsync(request, cancellationToken)
            .ConfigureAwait(false);
        try
        {
            await auditSink.AppendAsync(
                Audit(
                    request.SessionId,
                    request.Context,
                    null,
                    AssistantSessionLifecycleEvent.Created,
                    timeProvider: timeProvider),
                cancellationToken).ConfigureAwait(false);
            return new RuntimeSession(request, session, auditSink, timeProvider);
        }
        catch
        {
            await session.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private sealed class RuntimeSession(
        AssistantSessionRequest sessionRequest,
        IAssistantSession session,
        IAssistantSessionAuditSink auditSink,
        TimeProvider timeProvider) : IAssistantSession
    {
        private readonly SemaphoreSlim operationGate = new(1, 1);
        private readonly Dictionary<Guid, CachedRequest> requests = [];
        private const int MaximumCachedRequests = 100;
        private bool disposed;

        public async ValueTask<AssistantResponse> CompleteAsync(
            AssistantRequest request,
            CancellationToken cancellationToken)
        {
            ValidateRequest(request);
            await operationGate
                .WaitAsync(cancellationToken)
                .ConfigureAwait(false);
            try
            {
                if (TryGetCached(request, out var cached))
                {
                    await AppendReplayAsync(cached).ConfigureAwait(false);
                    return cached.AsResponse(request.RequestId);
                }

                EnsureRequestCapacity();
                await AppendAsync(
                    AssistantSessionLifecycleEvent.RequestStarted,
                    request.RequestId,
                    AssistantRequestMode.Completion,
                    null,
                    null,
                    CancellationToken.None).ConfigureAwait(false);
                try
                {
                    var response = await session
                        .CompleteAsync(request, cancellationToken)
                        .ConfigureAwait(false);
                    if (response.RequestId != request.RequestId)
                    {
                        throw new InvalidOperationException(
                            "The assistant provider returned a different request ID.");
                    }

                    var cache = CachedRequest.Completed(
                        RequestSnapshot.Create(request),
                        response);
                    requests.Add(request.RequestId, cache);
                    await AppendOutcomeAsync(
                            response.Status,
                            response.Usage,
                            request.RequestId,
                            AssistantRequestMode.Completion)
                        .ConfigureAwait(false);
                    return response;
                }
                catch (OperationCanceledException)
                {
                    requests.TryAdd(
                        request.RequestId,
                        CachedRequest.Cancelled(
                            RequestSnapshot.Create(request),
                            request.RequestId,
                            AssistantRequestMode.Completion));
                    await AppendAsync(
                        AssistantSessionLifecycleEvent.RequestCancelled,
                        request.RequestId,
                        AssistantRequestMode.Completion,
                        AssistantResponseStatus.Cancelled,
                        null,
                        CancellationToken.None).ConfigureAwait(false);
                    throw;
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
            ValidateRequest(request);
            await operationGate
                .WaitAsync(cancellationToken)
                .ConfigureAwait(false);
            var cacheRecorded = false;
            try
            {
                if (TryGetCached(request, out var cached))
                {
                    await AppendReplayAsync(cached).ConfigureAwait(false);
                    foreach (var replay in cached.AsStream(request.RequestId))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        yield return replay;
                    }

                    yield break;
                }

                EnsureRequestCapacity();
                await AppendAsync(
                    AssistantSessionLifecycleEvent.RequestStarted,
                    request.RequestId,
                    AssistantRequestMode.Streaming,
                    null,
                    null,
                    CancellationToken.None).ConfigureAwait(false);
                var updates = new List<AssistantStreamUpdate>();
                try
                {
                    await foreach (var update in session
                        .CompleteStreamingAsync(request, cancellationToken)
                        .ConfigureAwait(false))
                    {
                        if (update.RequestId != request.RequestId)
                        {
                            throw new InvalidOperationException(
                                "The assistant provider returned a different request ID.");
                        }

                        updates.Add(update);
                        if (update.IsFinal)
                        {
                            if (update.FinalStatus is null)
                            {
                                throw new InvalidOperationException(
                                    "The final assistant stream update has no status.");
                            }

                            requests.Add(
                                request.RequestId,
                                CachedRequest.Completed(
                                    RequestSnapshot.Create(request),
                                    updates));
                            cacheRecorded = true;
                            await AppendOutcomeAsync(
                                    update.FinalStatus.Value,
                                    update.Usage,
                                    request.RequestId,
                                    AssistantRequestMode.Streaming)
                                .ConfigureAwait(false);
                            yield return update;
                            yield break;
                        }

                        yield return update;
                    }

                    throw new InvalidOperationException(
                        "The assistant provider stream ended without a final update.");
                }
                finally
                {
                    if (!cacheRecorded)
                    {
                        CacheCancellation(request, AssistantRequestMode.Streaming);
                        await AppendAsync(
                            AssistantSessionLifecycleEvent.RequestCancelled,
                            request.RequestId,
                            AssistantRequestMode.Streaming,
                            AssistantResponseStatus.Cancelled,
                            null,
                            CancellationToken.None).ConfigureAwait(false);
                    }
                }
            }
            finally
            {
                operationGate.Release();
            }
        }

        public async ValueTask CancelAsync(CancellationToken cancellationToken)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            await session.CancelAsync(cancellationToken).ConfigureAwait(false);
            await AppendAsync(
                AssistantSessionLifecycleEvent.Cancelled,
                null,
                null,
                null,
                null,
                CancellationToken.None).ConfigureAwait(false);
        }

        public async ValueTask DisposeAsync()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            try
            {
                await session.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                await AppendAsync(
                    AssistantSessionLifecycleEvent.Disposed,
                    null,
                    null,
                    null,
                    null,
                    CancellationToken.None).ConfigureAwait(false);
            }
        }

        private void ValidateRequest(AssistantRequest request)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentNullException.ThrowIfNull(request);
            if (request.RequestId == Guid.Empty)
            {
                throw new ArgumentException("A request ID is required.", nameof(request));
            }
        }

        private void EnsureRequestCapacity()
        {
            if (requests.Count >= MaximumCachedRequests)
            {
                throw new InvalidOperationException(
                    "The assistant session request limit has been reached.");
            }
        }

        private bool TryGetCached(AssistantRequest request, out CachedRequest cached)
        {
            if (!requests.TryGetValue(request.RequestId, out cached!))
            {
                return false;
            }

            if (!cached.Snapshot.Matches(request))
            {
                throw new InvalidOperationException(
                    "The assistant request ID was reused with a different payload.");
            }

            return true;
        }

        private void CacheCancellation(
            AssistantRequest request,
            AssistantRequestMode mode) =>
            requests.TryAdd(
                request.RequestId,
                CachedRequest.Cancelled(
                    RequestSnapshot.Create(request),
                    request.RequestId,
                    mode));

        private ValueTask AppendReplayAsync(CachedRequest cached) =>
            AppendAsync(
                AssistantSessionLifecycleEvent.RequestReplayed,
                cached.RequestId,
                cached.Mode,
                cached.IsCancelled
                    ? AssistantResponseStatus.Cancelled
                    : cached.Response?.Status ?? cached.FinalUpdate?.FinalStatus,
                cached.Response?.Usage ?? cached.FinalUpdate?.Usage,
                CancellationToken.None);

        private async ValueTask AppendOutcomeAsync(
            AssistantResponseStatus status,
            AssistantUsage? usage,
            Guid requestId,
            AssistantRequestMode mode)
        {
            await AppendAsync(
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
                CancellationToken.None).ConfigureAwait(false);
        }

        private ValueTask AppendAsync(
            AssistantSessionLifecycleEvent lifecycleEvent,
            Guid? requestId,
            AssistantRequestMode? requestMode,
            AssistantResponseStatus? status,
            AssistantUsage? usage,
            CancellationToken cancellationToken) =>
            auditSink.AppendAsync(
                Audit(
                    sessionRequest.SessionId,
                    sessionRequest.Context,
                    requestId,
                    lifecycleEvent,
                    requestMode,
                    status,
                    usage,
                    timeProvider),
                cancellationToken);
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

    private sealed record RequestSnapshot(
        string Content,
        string[] AllowedToolNames,
        AssistantMessage[] History)
    {
        public static RequestSnapshot Create(AssistantRequest request) =>
            new(
                request.Content,
                request.AllowedToolNames.ToArray(),
                request.History?.ToArray() ?? []);

        public bool Matches(AssistantRequest request) =>
            string.Equals(Content, request.Content, StringComparison.Ordinal)
            && AllowedToolNames.SequenceEqual(
                request.AllowedToolNames,
                StringComparer.Ordinal)
            && History.SequenceEqual(
                request.History ?? [],
                AssistantMessageComparer.Instance);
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
        Guid RequestId,
        RequestSnapshot Snapshot,
        AssistantRequestMode Mode,
        AssistantResponse? Response,
        IReadOnlyList<AssistantStreamUpdate>? StreamUpdates,
        bool IsCancelled)
    {
        public AssistantStreamUpdate? FinalUpdate =>
            StreamUpdates?.LastOrDefault(static update => update.IsFinal);

        public static CachedRequest Completed(
            RequestSnapshot snapshot,
            AssistantResponse response) =>
            new(
                response.RequestId,
                snapshot,
                AssistantRequestMode.Completion,
                response,
                null,
                false);

        public static CachedRequest Completed(
            RequestSnapshot snapshot,
            List<AssistantStreamUpdate> updates) =>
            new(
                updates[0].RequestId,
                snapshot,
                AssistantRequestMode.Streaming,
                null,
                updates.ToArray(),
                false);

        public static CachedRequest Cancelled(
            RequestSnapshot snapshot,
            Guid requestId,
            AssistantRequestMode mode) =>
            new(requestId, snapshot, mode, null, null, true);

        public AssistantResponse AsResponse(Guid requestId)
        {
            if (IsCancelled)
            {
                throw new OperationCanceledException();
            }

            if (Response is not null)
            {
                return Response;
            }

            var final = FinalUpdate
                ?? throw new InvalidOperationException(
                    "The cached assistant stream has no final update.");
            return new(
                requestId,
                final.FinalStatus!.Value,
                string.Concat(StreamUpdates!.Select(update => update.ContentDelta)),
                final.ToolCalls,
                final.Usage
                    ?? throw new InvalidOperationException(
                        "The final assistant stream update has no usage."),
                final.Failure);
        }

        public IReadOnlyList<AssistantStreamUpdate> AsStream(Guid requestId)
        {
            if (IsCancelled)
            {
                return
                [
                    new(
                        requestId,
                        null,
                        [],
                        true,
                        AssistantResponseStatus.Cancelled,
                        null,
                        null),
                ];
            }

            if (StreamUpdates is not null)
            {
                return StreamUpdates;
            }

            return
            [
                new(
                    requestId,
                    Response!.Content,
                    Response.ToolCalls,
                    true,
                    Response.Status,
                    Response.Usage,
                    Response.Failure),
            ];
        }
    }
}
