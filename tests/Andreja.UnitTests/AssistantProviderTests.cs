using Andreja.Adapters.Assistant.OpenAiCompatible;
using Andreja.Modules.Assistant;
using Andreja.Platform.Contracts.Assistant;
using Andreja.Platform.Contracts.Sharing;
using Andreja.Platform.Contracts.Skills;
using System.Text.Json;

namespace Andreja.UnitTests;

[TestClass]
public sealed class AssistantProviderTests
{
    [TestMethod]
    public async Task DeterministicProviderReturnsStructuredFailure()
    {
        var expected = Response(
            AssistantResponseStatus.Failed,
            new("provider-unavailable", "Provider is unavailable.", true));
        var provider = new DeterministicAssistantProvider(Capabilities(), (_, _) => ValueTask.FromResult(expected));
        await using var session = await provider.CreateSessionAsync(SessionRequest(), CancellationToken.None);

        var actual = await session.CompleteAsync(Request(), CancellationToken.None);

        Assert.AreEqual(expected, actual);
        Assert.AreEqual("provider-unavailable", actual.Failure?.Code);
    }

    [TestMethod]
    public async Task SessionCancellationStopsInFlightRequest()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new DeterministicAssistantProvider(
            Capabilities(),
            async (_, token) =>
            {
                started.SetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return Response(AssistantResponseStatus.Completed, null);
            });
        await using var session = await provider.CreateSessionAsync(SessionRequest(), CancellationToken.None);

        var completion = session.CompleteAsync(Request(), CancellationToken.None).AsTask();
        await started.Task;
        await session.CancelAsync(CancellationToken.None);

        await Assert.ThrowsAsync<OperationCanceledException>(() => completion);
    }

    [TestMethod]
    public void OpenAiProfileRejectsUnsafeEndpointAndSecretInsteadOfHandle()
    {
        var unsafeEndpoint = Profile() with { Endpoint = new("http://api.example.test/v1") };
        var rawSecret = Profile() with { CredentialHandle = "sk-not-a-handle" };

        Assert.ThrowsExactly<ArgumentException>(() => OpenAiCompatibleAssistantAdapter.Validate(unsafeEndpoint));
        Assert.ThrowsExactly<ArgumentException>(() => OpenAiCompatibleAssistantAdapter.Validate(rawSecret));
        Assert.AreEqual(Profile(), OpenAiCompatibleAssistantAdapter.Validate(Profile()));
    }

    [TestMethod]
    public async Task RuntimeReplaysCompletionAndAuditsLifecycleWithoutContent()
    {
        const string prompt = "private prompt must not enter audit";
        const string completion = "private completion must not enter audit";
        var providerCalls = 0;
        var sink = new InMemoryAssistantSessionAuditSink();
        var provider = new AssistantRuntimeProvider(
            new DeterministicAssistantProvider(
                Capabilities(),
                (request, cancellationToken) =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    Interlocked.Increment(ref providerCalls);
                    return ValueTask.FromResult(new AssistantResponse(
                        request.RequestId,
                        AssistantResponseStatus.Completed,
                        completion,
                        [],
                        new(
                            "fake",
                            "deterministic-v1",
                            4,
                            2,
                            TimeSpan.Zero,
                            "completed",
                            0,
                            0),
                        null));
                }),
            sink);
        var session = await provider.CreateSessionAsync(
            SessionRequest(),
            CancellationToken.None);
        var request = Request() with { Content = prompt };

        var first = await session.CompleteAsync(request, CancellationToken.None);
        var replay = await session.CompleteAsync(request, CancellationToken.None);
        await session.DisposeAsync();

        Assert.AreEqual(
            JsonSerializer.Serialize(first),
            JsonSerializer.Serialize(replay));
        Assert.AreEqual(1, providerCalls);
        CollectionAssert.AreEqual(
            new[]
            {
                AssistantSessionLifecycleEvent.Created,
                AssistantSessionLifecycleEvent.RequestStarted,
                AssistantSessionLifecycleEvent.RequestCompleted,
                AssistantSessionLifecycleEvent.RequestReplayed,
                AssistantSessionLifecycleEvent.Disposed,
            },
            sink.Entries.Select(entry => entry.Event).ToArray());
        Assert.AreEqual(4, sink.Entries[2].InputUnits);
        Assert.AreEqual(2, sink.Entries[2].OutputUnits);
        var auditJson = JsonSerializer.Serialize(sink.Entries);
        Assert.DoesNotContain(prompt, auditJson, StringComparison.Ordinal);
        Assert.DoesNotContain(completion, auditJson, StringComparison.Ordinal);
    }

    [TestMethod]
    public async Task RuntimeRejectsConflictingReuseWithoutRepeatingProviderCall()
    {
        var providerCalls = 0;
        var provider = new AssistantRuntimeProvider(
            new DeterministicAssistantProvider(
                Capabilities(),
                (request, _) =>
                {
                    Interlocked.Increment(ref providerCalls);
                    return ValueTask.FromResult(Response(request.RequestId));
                }),
            new InMemoryAssistantSessionAuditSink());
        await using var session = await provider.CreateSessionAsync(
            SessionRequest(),
            CancellationToken.None);
        var request = Request();
        await session.CompleteAsync(request, CancellationToken.None);

        var exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => session.CompleteAsync(
                request with { Content = "Different request payload." },
                CancellationToken.None).AsTask());

        Assert.Contains("different payload", exception.Message, StringComparison.Ordinal);
        Assert.AreEqual(1, providerCalls);
    }

    [TestMethod]
    public async Task RuntimeReplaysStreamingResponseWithoutRepeatingProviderCall()
    {
        var providerCalls = 0;
        var sink = new InMemoryAssistantSessionAuditSink();
        var provider = new AssistantRuntimeProvider(
            new DeterministicAssistantProvider(
                Capabilities(),
                (request, _) =>
                {
                    Interlocked.Increment(ref providerCalls);
                    return ValueTask.FromResult(Response(request.RequestId));
                }),
            sink);
        await using var session = await provider.CreateSessionAsync(
            SessionRequest(),
            CancellationToken.None);
        var request = Request();
        var first = new List<AssistantStreamUpdate>();
        var replay = new List<AssistantStreamUpdate>();

        await foreach (var update in session.CompleteStreamingAsync(
            request,
            CancellationToken.None))
        {
            first.Add(update);
        }

        await foreach (var update in session.CompleteStreamingAsync(
            request,
            CancellationToken.None))
        {
            replay.Add(update);
        }

        Assert.AreEqual(1, providerCalls);
        Assert.AreEqual(
            JsonSerializer.Serialize(first),
            JsonSerializer.Serialize(replay));
        CollectionAssert.AreEqual(
            new[]
            {
                AssistantSessionLifecycleEvent.Created,
                AssistantSessionLifecycleEvent.RequestStarted,
                AssistantSessionLifecycleEvent.RequestCompleted,
                AssistantSessionLifecycleEvent.RequestReplayed,
            },
            sink.Entries.Select(entry => entry.Event).ToArray());
    }

    [TestMethod]
    public async Task RuntimeCancelsInFlightRequestAndReplaysCancellationWithoutProviderRetry()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var providerCalls = 0;
        var sink = new InMemoryAssistantSessionAuditSink();
        var provider = new AssistantRuntimeProvider(
            new DeterministicAssistantProvider(
                Capabilities(),
                async (request, token) =>
                {
                    Interlocked.Increment(ref providerCalls);
                    started.TrySetResult();
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                    return Response(request.RequestId);
                }),
            sink);
        var session = await provider.CreateSessionAsync(
            SessionRequest(),
            CancellationToken.None);
        var request = Request();

        var completion = session.CompleteAsync(request, CancellationToken.None).AsTask();
        await started.Task;
        await session.CancelAsync(CancellationToken.None);
        await Assert.ThrowsExactlyAsync<TaskCanceledException>(() => completion);
        await Assert.ThrowsExactlyAsync<ObjectDisposedException>(
            () => session.CompleteAsync(request, CancellationToken.None).AsTask());
        await session.DisposeAsync();

        Assert.AreEqual(1, providerCalls);
        Assert.AreEqual(1, sink.Entries.Count(entry =>
            entry.Event == AssistantSessionLifecycleEvent.Cancelled));
        Assert.AreEqual(1, sink.Entries.Count(entry =>
            entry.Event == AssistantSessionLifecycleEvent.RequestCancelled));
        Assert.AreEqual(0, sink.Entries.Count(entry =>
            entry.Event == AssistantSessionLifecycleEvent.RequestReplayed
            && entry.Status == AssistantResponseStatus.Cancelled));
    }

    [TestMethod]
    public async Task RuntimeCachesProviderFaultAndReplaysItWithoutRedispatch()
    {
        var providerCalls = 0;
        var expected = new SyntheticProviderException();
        var sink = new InMemoryAssistantSessionAuditSink();
        var provider = new AssistantRuntimeProvider(
            new DeterministicAssistantProvider(
                Capabilities(),
                (_, _) =>
                {
                    Interlocked.Increment(ref providerCalls);
                    throw expected;
                }),
            sink);
        await using var session = await provider.CreateSessionAsync(
            SessionRequest(),
            CancellationToken.None);
        var request = Request();

        var first = await Assert.ThrowsExactlyAsync<SyntheticProviderException>(
            () => session.CompleteAsync(request, CancellationToken.None).AsTask());
        var replay = await Assert.ThrowsExactlyAsync<SyntheticProviderException>(
            () => session.CompleteAsync(request, CancellationToken.None).AsTask());
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => session.CompleteAsync(
                request with { Content = "Different payload." },
                CancellationToken.None).AsTask());

        Assert.AreSame(expected, first);
        Assert.AreSame(expected, replay);
        Assert.AreEqual(1, providerCalls);
        Assert.AreEqual(
            AssistantSessionLifecycleEvent.RequestFailed,
            sink.Entries[2].Event);
        Assert.AreEqual(
            AssistantSessionLifecycleEvent.RequestReplayed,
            sink.Entries[3].Event);
        Assert.AreEqual(
            AssistantResponseStatus.Failed,
            sink.Entries[3].Status);
    }

    [TestMethod]
    public async Task RuntimeStopsOversizedToolArgumentsAndReplaysTerminalFailure()
    {
        var providerCalls = 0;
        var largeArgument = JsonSerializer.SerializeToElement(new string('x', 300_000));
        var sourceArguments = new Dictionary<string, JsonElement>(StringComparer.Ordinal)
        {
            ["title"] = largeArgument,
        };
        var sourceCalls = new List<AssistantToolCall>
        {
            new("open-loops.propose-task", sourceArguments),
        };
        var sink = new InMemoryAssistantSessionAuditSink();
        var provider = new AssistantRuntimeProvider(
            new StreamingAssistantProvider((request, _) =>
            {
                Interlocked.Increment(ref providerCalls);
                return StreamAsync(
                [
                    new(
                        request.RequestId,
                        null,
                        sourceCalls,
                        false,
                        null,
                        null,
                        null),
                ]);
            }),
            sink);
        await using var session = await provider.CreateSessionAsync(
            SessionRequest(),
            CancellationToken.None);
        var request = Request();

        var first = await ReadAllAsync(
            session.CompleteStreamingAsync(request, CancellationToken.None));
        var replay = await ReadAllAsync(
            session.CompleteStreamingAsync(request, CancellationToken.None));

        Assert.AreEqual(1, providerCalls);
        Assert.HasCount(1, first);
        Assert.AreEqual(
            "provider-stream-limit-exceeded",
            first[0].Failure?.Code);
        Assert.AreEqual(
            JsonSerializer.Serialize(first),
            JsonSerializer.Serialize(replay));
        Assert.AreEqual(
            AssistantSessionLifecycleEvent.RequestFailed,
            sink.Entries[2].Event);
    }

    [TestMethod]
    public async Task RuntimeCountsFailureAndUsageMetadataAgainstStreamLimit()
    {
        var provider = new AssistantRuntimeProvider(
            new StreamingAssistantProvider((request, _) =>
            {
                var usage = new AssistantUsage(
                    new string('p', 150_000),
                    new string('m', 100_000),
                    1,
                    1,
                    TimeSpan.Zero,
                    new string('r', 100_000),
                    0,
                    0);
                return StreamAsync(
                [
                    new(
                        request.RequestId,
                        null,
                        [],
                        true,
                        AssistantResponseStatus.Failed,
                        usage,
                        new(
                            "failure",
                            new string('x', 100_000),
                            false)),
                ]);
            }),
            new InMemoryAssistantSessionAuditSink());
        await using var session = await provider.CreateSessionAsync(
            SessionRequest(),
            CancellationToken.None);

        var updates = await ReadAllAsync(
            session.CompleteStreamingAsync(Request(), CancellationToken.None));

        Assert.HasCount(1, updates);
        Assert.AreEqual(
            "provider-stream-limit-exceeded",
            updates[0].Failure?.Code);
    }

    [TestMethod]
    public async Task AuditReservationRejectsOverflowWithoutConsumingCapacity()
    {
        var sink = new InMemoryAssistantSessionAuditSink(3);
        await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(
            async () => await sink.ReserveAsync(
                0,
                CancellationToken.None));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            async () => await sink.ReserveAsync(
                int.MaxValue,
                CancellationToken.None));
        await using var reservation = await sink.ReserveAsync(
            3,
            CancellationToken.None);

        Assert.IsNotNull(reservation);
    }

    [TestMethod]
    public async Task RuntimeStopsExcessiveStreamUpdateCount()
    {
        var providerCalls = 0;
        var provider = new AssistantRuntimeProvider(
            new StreamingAssistantProvider((request, token) =>
            {
                Interlocked.Increment(ref providerCalls);
                if (string.Equals(
                    request.Content,
                    "Subsequent request.",
                    StringComparison.Ordinal))
                {
                    return StreamAsync([FinalUpdate(request.RequestId)]);
                }

                return ExcessiveUpdatesAsync(request.RequestId, token);
            }),
            new InMemoryAssistantSessionAuditSink());
        await using var session = await provider.CreateSessionAsync(
            SessionRequest(),
            CancellationToken.None);

        var updates = await ReadAllAsync(
            session.CompleteStreamingAsync(Request(), CancellationToken.None));
        var replay = await ReadAllAsync(
            session.CompleteStreamingAsync(
                request: new(
                    updates[0].RequestId,
                    "Create a task.",
                    ["open-loops.propose-task"]),
                cancellationToken: CancellationToken.None));

        Assert.AreEqual(1, providerCalls);
        Assert.HasCount(1024, updates);
        Assert.AreEqual(
            "provider-stream-limit-exceeded",
            updates[^1].Failure?.Code);
        Assert.AreEqual(
            JsonSerializer.Serialize(updates),
            JsonSerializer.Serialize(replay));

        var subsequent = await ReadAllAsync(
            session.CompleteStreamingAsync(
                Request() with { Content = "Subsequent request." },
                CancellationToken.None));
        Assert.AreEqual(
            AssistantResponseStatus.Completed,
            subsequent[^1].FinalStatus);
        Assert.AreEqual(2, providerCalls);
    }

    [TestMethod]
    public async Task RuntimeCachesMissingStreamFinalAsProviderFault()
    {
        var providerCalls = 0;
        var sink = new InMemoryAssistantSessionAuditSink();
        var provider = new AssistantRuntimeProvider(
            new StreamingAssistantProvider((request, _) =>
            {
                Interlocked.Increment(ref providerCalls);
                return StreamAsync(
                [
                    new(
                        request.RequestId,
                        "partial",
                        [],
                        false,
                        null,
                        null,
                        null),
                ]);
            }),
            sink);
        await using var session = await provider.CreateSessionAsync(
            SessionRequest(),
            CancellationToken.None);
        var request = Request();
        await using var first = session
            .CompleteStreamingAsync(request, CancellationToken.None)
            .GetAsyncEnumerator();

        Assert.IsTrue(await first.MoveNextAsync());
        var initialFault = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => first.MoveNextAsync().AsTask());
        var replayFault = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            async () =>
            {
                await using var replay = session
                    .CompleteStreamingAsync(request, CancellationToken.None)
                    .GetAsyncEnumerator();
                await replay.MoveNextAsync();
            });

        Assert.AreSame(initialFault, replayFault);
        Assert.AreEqual(1, providerCalls);
        Assert.AreEqual(
            AssistantSessionLifecycleEvent.RequestFailed,
            sink.Entries[2].Event);
        Assert.AreEqual(
            AssistantSessionLifecycleEvent.RequestReplayed,
            sink.Entries[3].Event);
    }

    [TestMethod]
    public async Task RuntimeFreezesMutableRequestAndCompletionCollections()
    {
        var entered = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        AssistantRequest? observed = null;
        var providerCalls = 0;
        var sourceArguments = new Dictionary<string, JsonElement>(StringComparer.Ordinal)
        {
            ["title"] = JsonSerializer.SerializeToElement("Original task"),
        };
        var sourceCalls = new List<AssistantToolCall>
        {
            new("open-loops.propose-task", sourceArguments),
        };
        var provider = new AssistantRuntimeProvider(
            new DeterministicAssistantProvider(
                Capabilities(),
                async (request, token) =>
                {
                    Interlocked.Increment(ref providerCalls);
                    observed = request;
                    entered.TrySetResult();
                    await release.Task.WaitAsync(token);
                    return new(
                        request.RequestId,
                        AssistantResponseStatus.Completed,
                        "Prepared.",
                        sourceCalls,
                        new(
                            "fake",
                            "deterministic-v1",
                            4,
                            2,
                            TimeSpan.Zero,
                            "completed",
                            0,
                            1),
                        null);
                }),
            new InMemoryAssistantSessionAuditSink());
        await using var session = await provider.CreateSessionAsync(
            SessionRequest(),
            CancellationToken.None);
        var allowedTools = new List<string> { "open-loops.propose-task" };
        var history = new List<AssistantMessage>
        {
            new(AssistantMessageRole.User, "Earlier request"),
        };
        var request = new AssistantRequest(
            Guid.CreateVersion7(),
            "Create a task.",
            allowedTools,
            history);

        var completion = session.CompleteAsync(request, CancellationToken.None).AsTask();
        await entered.Task;
        allowedTools.Clear();
        history[0] = history[0] with { Content = "Mutated request" };
        release.TrySetResult();
        var first = await completion;
        sourceArguments["title"] =
            JsonSerializer.SerializeToElement("Mutated task");
        sourceCalls.Clear();

        Assert.HasCount(1, observed!.AllowedToolNames);
        Assert.AreEqual(
            "open-loops.propose-task",
            observed.AllowedToolNames[0]);
        Assert.AreEqual(
            "Earlier request",
            observed.History![0].Content);
        Assert.AreEqual(
            "Original task",
            first.ToolCalls[0].Arguments["title"].GetString());
        Assert.ThrowsExactly<NotSupportedException>(
            () => ((IList<AssistantToolCall>)first.ToolCalls)
                .Add(new("open-loops.propose-task", sourceArguments)));
        Assert.ThrowsExactly<NotSupportedException>(
            () => ((IDictionary<string, JsonElement>)first.ToolCalls[0].Arguments)
                .Add("extra", JsonSerializer.SerializeToElement("value")));

        var replay = await session.CompleteAsync(
            new(
                request.RequestId,
                request.Content,
                ["open-loops.propose-task"],
                [new(AssistantMessageRole.User, "Earlier request")]),
            CancellationToken.None);

        Assert.AreEqual(1, providerCalls);
        Assert.AreEqual(
            JsonSerializer.Serialize(first),
            JsonSerializer.Serialize(replay));
    }

    [TestMethod]
    public async Task RuntimeFreezesSessionToolDefinitionsBeforeProviderCreation()
    {
        var providerCalls = 0;
        var inputSchema = new List<ToolFieldSchema>
        {
            new("title", ToolValueKind.Text, true),
        };
        var capabilities = new List<string> { "tasks.propose" };
        var purposes = new List<string> { "task.capture" };
        var allowedTools = new List<ToolDefinition>
        {
            new(
                "open-loops.propose-task",
                "1.0.0",
                "Propose a task.",
                "propose",
                "tasks",
                DisclosureLevel.Summary,
                inputSchema,
                capabilities,
                purposes),
        };
        var sessionRequest = SessionRequest() with { AllowedTools = allowedTools };
        var provider = new AssistantRuntimeProvider(
            new DeterministicAssistantProvider(
                Capabilities(),
                (request, _) =>
                {
                    Interlocked.Increment(ref providerCalls);
                    return ValueTask.FromResult(Response(request.RequestId));
                }),
            new InMemoryAssistantSessionAuditSink());
        await using var session = await provider.CreateSessionAsync(
            sessionRequest,
            CancellationToken.None);

        allowedTools.Clear();
        inputSchema.Clear();
        capabilities.Clear();
        purposes.Clear();
        var result = await session.CompleteAsync(
            Request(),
            CancellationToken.None);

        Assert.AreEqual(AssistantResponseStatus.Completed, result.Status);
        Assert.AreEqual(1, providerCalls);
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => session.CompleteAsync(
                Request() with { AllowedToolNames = ["unapproved.tool"] },
                CancellationToken.None).AsTask());
        Assert.AreEqual(1, providerCalls);
    }

    [TestMethod]
    public async Task RuntimeBoundsCompletionRetentionAndReplaysFailure()
    {
        var providerCalls = 0;
        var provider = new AssistantRuntimeProvider(
            new DeterministicAssistantProvider(
                Capabilities(),
                (request, _) =>
                {
                    Interlocked.Increment(ref providerCalls);
                    return ValueTask.FromResult(Response(request.RequestId) with
                    {
                        Content = new string('x', 300_000),
                    });
                }),
            new InMemoryAssistantSessionAuditSink());
        await using var session = await provider.CreateSessionAsync(
            SessionRequest(),
            CancellationToken.None);
        var request = Request();

        var first = await session.CompleteAsync(request, CancellationToken.None);
        var replay = await session.CompleteAsync(request, CancellationToken.None);

        Assert.AreEqual(
            "provider-response-limit-exceeded",
            first.Failure?.Code);
        Assert.AreEqual(
            JsonSerializer.Serialize(first),
            JsonSerializer.Serialize(replay));
        Assert.AreEqual(1, providerCalls);
    }

    [TestMethod]
    public async Task RuntimeReplaysStreamToolCallsAsCompletionWithoutDuplicates()
    {
        var providerCalls = 0;
        var call = new AssistantToolCall(
            "open-loops.propose-task",
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["title"] = JsonSerializer.SerializeToElement("Task"),
            });
        var provider = new AssistantRuntimeProvider(
            new StreamingAssistantProvider((request, _) =>
            {
                Interlocked.Increment(ref providerCalls);
                return StreamAsync(
                [
                    new(
                        request.RequestId,
                        "partial",
                        [call],
                        false,
                        null,
                        null,
                        null),
                    FinalUpdate(request.RequestId),
                ]);
            }),
            new InMemoryAssistantSessionAuditSink());
        await using var session = await provider.CreateSessionAsync(
            SessionRequest(),
            CancellationToken.None);
        var request = Request();

        await ReadAllAsync(
            session.CompleteStreamingAsync(request, CancellationToken.None));
        var completion = await session.CompleteAsync(
            request,
            CancellationToken.None);

        Assert.AreEqual(1, providerCalls);
        Assert.HasCount(1, completion.ToolCalls);
        Assert.AreEqual(
            "Task",
            completion.ToolCalls[0].Arguments["title"].GetString());

        var completionCalls = 0;
        var completionProvider = new AssistantRuntimeProvider(
            new DeterministicAssistantProvider(
                Capabilities(),
                (completionRequest, _) =>
                {
                    Interlocked.Increment(ref completionCalls);
                    return ValueTask.FromResult(
                        Response(completionRequest.RequestId) with
                        {
                            ToolCalls = [call],
                        });
                }),
            new InMemoryAssistantSessionAuditSink());
        await using var completionSession =
            await completionProvider.CreateSessionAsync(
                SessionRequest(),
                CancellationToken.None);
        var reverseRequest = Request();
        await completionSession.CompleteAsync(
            reverseRequest,
            CancellationToken.None);
        var reverseStream = await ReadAllAsync(
            completionSession.CompleteStreamingAsync(
                reverseRequest,
                CancellationToken.None));

        Assert.AreEqual(1, completionCalls);
        Assert.HasCount(1, reverseStream[^1].ToolCalls);
    }

    [TestMethod]
    public async Task RuntimeDeepCopiesStreamedToolCallsBeforeExposureAndReplay()
    {
        var sourceArguments = new Dictionary<string, JsonElement>(StringComparer.Ordinal)
        {
            ["title"] = JsonSerializer.SerializeToElement("Original task"),
        };
        var sourceCalls = new List<AssistantToolCall>
        {
            new("open-loops.propose-task", sourceArguments),
        };
        var providerCalls = 0;
        var provider = new AssistantRuntimeProvider(
            new StreamingAssistantProvider((request, _) =>
            {
                Interlocked.Increment(ref providerCalls);
                return StreamAsync(
                [
                    new(
                        request.RequestId,
                        "partial",
                        sourceCalls,
                        false,
                        null,
                        null,
                        null),
                    FinalUpdate(request.RequestId),
                ]);
            }),
            new InMemoryAssistantSessionAuditSink());
        await using var session = await provider.CreateSessionAsync(
            SessionRequest(),
            CancellationToken.None);
        var request = Request();

        var first = await ReadAllAsync(
            session.CompleteStreamingAsync(request, CancellationToken.None));
        sourceArguments["title"] =
            JsonSerializer.SerializeToElement("Mutated task");
        sourceCalls.Clear();
        var replay = await ReadAllAsync(
            session.CompleteStreamingAsync(request, CancellationToken.None));

        Assert.AreEqual(1, providerCalls);
        Assert.AreEqual(
            "Original task",
            first[0].ToolCalls[0].Arguments["title"].GetString());
        Assert.ThrowsExactly<NotSupportedException>(
            () => ((IList<AssistantToolCall>)first[0].ToolCalls).Clear());
        Assert.ThrowsExactly<NotSupportedException>(
            () => ((IDictionary<string, JsonElement>)first[0]
                .ToolCalls[0]
                .Arguments).Clear());
        Assert.AreEqual(
            JsonSerializer.Serialize(first),
            JsonSerializer.Serialize(replay));
    }

    [TestMethod]
    public async Task RuntimeSessionCancellationStopsCachedStreamingReplay()
    {
        var providerCalls = 0;
        var provider = new AssistantRuntimeProvider(
            new StreamingAssistantProvider((request, _) =>
            {
                Interlocked.Increment(ref providerCalls);
                return StreamAsync(
                [
                    new(
                        request.RequestId,
                        "first",
                        [],
                        false,
                        null,
                        null,
                        null),
                    new(
                        request.RequestId,
                        "second",
                        [],
                        false,
                        null,
                        null,
                        null),
                    FinalUpdate(request.RequestId),
                ]);
            }),
            new InMemoryAssistantSessionAuditSink());
        await using var session = await provider.CreateSessionAsync(
            SessionRequest(),
            CancellationToken.None);
        var request = Request();
        await ReadAllAsync(
            session.CompleteStreamingAsync(request, CancellationToken.None));
        await using var replay = session
            .CompleteStreamingAsync(request, CancellationToken.None)
            .GetAsyncEnumerator();

        Assert.IsTrue(await replay.MoveNextAsync());
        await session.CancelAsync(CancellationToken.None);
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(
            () => replay.MoveNextAsync().AsTask());
        Assert.AreEqual(1, providerCalls);
    }

    [TestMethod]
    public async Task RuntimeRecordsCancellationBeforeConcurrentDisposal()
    {
        var cancelEntered = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseCancel = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var sink = new InMemoryAssistantSessionAuditSink();
        var provider = new AssistantRuntimeProvider(
            new StreamingAssistantProvider(
                (request, _) => StreamAsync([FinalUpdate(request.RequestId)]),
                async cancellationToken =>
                {
                    cancelEntered.TrySetResult();
                    await releaseCancel.Task.WaitAsync(cancellationToken);
                }),
            sink);
        var session = await provider.CreateSessionAsync(
            SessionRequest(),
            CancellationToken.None);

        var cancellation = session.CancelAsync(CancellationToken.None).AsTask();
        await cancelEntered.Task;
        var disposal = session.DisposeAsync().AsTask();
        await Task.Yield();
        Assert.IsFalse(disposal.IsCompleted);
        releaseCancel.TrySetResult();
        await cancellation;
        await disposal;

        CollectionAssert.AreEqual(
            new[]
            {
                AssistantSessionLifecycleEvent.Created,
                AssistantSessionLifecycleEvent.Cancelled,
                AssistantSessionLifecycleEvent.Disposed,
            },
            sink.Entries.Select(entry => entry.Event).ToArray());
    }

    [TestMethod]
    public async Task RuntimeDisposalStopsPausedStreamAndQueuedRequest()
    {
        var providerCalls = 0;
        var sink = new InMemoryAssistantSessionAuditSink();
        var provider = new AssistantRuntimeProvider(
            new StreamingAssistantProvider((request, cancellationToken) =>
            {
                Interlocked.Increment(ref providerCalls);
                return PausedStreamAsync(request.RequestId, cancellationToken);
            }),
            sink);
        var session = await provider.CreateSessionAsync(
            SessionRequest(),
            CancellationToken.None);
        await using var active = session
            .CompleteStreamingAsync(Request(), CancellationToken.None)
            .GetAsyncEnumerator();
        Assert.IsTrue(await active.MoveNextAsync());
        var queued = session.CompleteAsync(
            Request() with { Content = "Queued request." },
            CancellationToken.None).AsTask();
        await Task.Yield();

        await session.DisposeAsync();
        await Assert.ThrowsExactlyAsync<ObjectDisposedException>(() => queued);
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(
            () => active.MoveNextAsync().AsTask());
        Assert.AreEqual(1, providerCalls);
        CollectionAssert.AreEqual(
            new[]
            {
                AssistantSessionLifecycleEvent.Created,
                AssistantSessionLifecycleEvent.RequestStarted,
                AssistantSessionLifecycleEvent.RequestCancelled,
                AssistantSessionLifecycleEvent.Disposed,
            },
            sink.Entries.Select(entry => entry.Event).ToArray());
    }

    [TestMethod]
    public async Task AuditReservationPreventsDispatchWithoutTerminalCapacity()
    {
        var providerCalls = 0;
        var sink = new InMemoryAssistantSessionAuditSink(4);
        var provider = new AssistantRuntimeProvider(
            new DeterministicAssistantProvider(
                Capabilities(),
                (request, _) =>
                {
                    Interlocked.Increment(ref providerCalls);
                    return ValueTask.FromResult(Response(request.RequestId));
                }),
            sink);
        var session = await provider.CreateSessionAsync(
            SessionRequest(),
            CancellationToken.None);

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => session.CompleteAsync(Request(), CancellationToken.None).AsTask());
        await session.DisposeAsync();

        Assert.AreEqual(0, providerCalls);
        CollectionAssert.AreEqual(
            new[]
            {
                AssistantSessionLifecycleEvent.Created,
                AssistantSessionLifecycleEvent.Disposed,
            },
            sink.Entries.Select(entry => entry.Event).ToArray());
    }

    [TestMethod]
    public async Task AuditDrainRecoversCapacityAfterExplicitExport()
    {
        var providerCalls = 0;
        var sink = new InMemoryAssistantSessionAuditSink(4);
        var provider = new AssistantRuntimeProvider(
            new DeterministicAssistantProvider(
                Capabilities(),
                (request, _) =>
                {
                    Interlocked.Increment(ref providerCalls);
                    return ValueTask.FromResult(Response(request.RequestId));
                }),
            sink);
        var sessionRequest = SessionRequest();
        await using var session = await provider.CreateSessionAsync(
            sessionRequest,
            CancellationToken.None);

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => session.CompleteAsync(Request(), CancellationToken.None).AsTask());
        var exported = await sink.DrainAsync(
            sessionRequest.Context.TenantId,
            sessionRequest.Context.AppUserId,
            sessionRequest.Context.PrincipalId,
            1,
            CancellationToken.None);
        await session.CompleteAsync(Request(), CancellationToken.None);

        Assert.AreEqual(
            AssistantSessionLifecycleEvent.Created,
            exported[0].Event);
        Assert.AreEqual(1, providerCalls);
        Assert.AreEqual(2, sink.Entries.Count);
    }

    [TestMethod]
    public async Task RuntimeRejectsFinalStreamUpdateWithoutUsageAndReplaysFault()
    {
        var providerCalls = 0;
        var sink = new InMemoryAssistantSessionAuditSink();
        var provider = new AssistantRuntimeProvider(
            new StreamingAssistantProvider((request, _) =>
            {
                Interlocked.Increment(ref providerCalls);
                return StreamAsync(
                [
                    new(
                        request.RequestId,
                        null,
                        [],
                        true,
                        AssistantResponseStatus.Completed,
                        null,
                        null),
                ]);
            }),
            sink);
        await using var session = await provider.CreateSessionAsync(
            SessionRequest(),
            CancellationToken.None);
        var request = Request();

        var first = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            async () => await ReadAllAsync(
                session.CompleteStreamingAsync(request, CancellationToken.None)));
        var replay = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            async () => await ReadAllAsync(
                session.CompleteStreamingAsync(request, CancellationToken.None)));

        Assert.AreSame(first, replay);
        Assert.AreEqual(1, providerCalls);
        Assert.AreEqual(
            AssistantSessionLifecycleEvent.RequestFailed,
            sink.Entries[2].Event);
    }

    [TestMethod]
    public async Task RuntimeCachesUnlistedStreamInitializationFault()
    {
        var expected = new SyntheticProviderException();
        var providerCalls = 0;
        var provider = new AssistantRuntimeProvider(
            new StreamingAssistantProvider((_, _) =>
            {
                Interlocked.Increment(ref providerCalls);
                throw expected;
            }),
            new InMemoryAssistantSessionAuditSink());
        await using var session = await provider.CreateSessionAsync(
            SessionRequest(),
            CancellationToken.None);
        var request = Request();

        var first = await Assert.ThrowsExactlyAsync<SyntheticProviderException>(
            async () => await ReadAllAsync(
                session.CompleteStreamingAsync(request, CancellationToken.None)));
        var replay = await Assert.ThrowsExactlyAsync<SyntheticProviderException>(
            async () => await ReadAllAsync(
                session.CompleteStreamingAsync(request, CancellationToken.None)));

        Assert.AreSame(expected, first);
        Assert.AreSame(expected, replay);
        Assert.AreEqual(1, providerCalls);
    }

    private static AssistantProviderCapabilities Capabilities() =>
        new(
            "fake",
            "deterministic-v1",
            AssistantCapability.TextCompletion
                | AssistantCapability.Cancellation
                | AssistantCapability.Streaming);

    private static AssistantSessionRequest SessionRequest() =>
        new(
            Guid.CreateVersion7(),
            new(
                Guid.CreateVersion7(),
                Guid.CreateVersion7(),
                Guid.CreateVersion7(),
                "task.capture"),
            [Tool()]);

    private static AssistantRequest Request() =>
        new(Guid.CreateVersion7(), "Create a task.", ["open-loops.propose-task"]);

    private static ToolDefinition Tool() =>
        new(
            "open-loops.propose-task",
            "1.0.0",
            "Propose a task.",
            "propose",
            "tasks",
            DisclosureLevel.Summary,
            [],
            ["tasks.propose"],
            ["task.capture"]);

    private static AssistantResponse Response(
        AssistantResponseStatus status,
        AssistantFailure? failure) =>
        new(
            Guid.CreateVersion7(),
            status,
            null,
            [],
            new("fake", "deterministic-v1", 4, 2, TimeSpan.Zero, status.ToString(), 0, 0),
            failure);

    private static AssistantResponse Response(Guid requestId) =>
        Response(AssistantResponseStatus.Completed, null) with
        {
            RequestId = requestId,
        };

    private static AssistantStreamUpdate FinalUpdate(Guid requestId) =>
        new(
            requestId,
            null,
            [],
            true,
            AssistantResponseStatus.Completed,
            new(
                "fake",
                "deterministic-v1",
                4,
                2,
                TimeSpan.Zero,
                "completed",
                0,
                0),
            null);

    private static async IAsyncEnumerable<AssistantStreamUpdate> StreamAsync(
        IEnumerable<AssistantStreamUpdate> updates)
    {
        foreach (var update in updates)
        {
            await Task.Yield();
            yield return update;
        }
    }

    private static async IAsyncEnumerable<AssistantStreamUpdate> ExcessiveUpdatesAsync(
        Guid requestId,
        [System.Runtime.CompilerServices.EnumeratorCancellation]
        CancellationToken cancellationToken)
    {
        for (var index = 0; index < 1025; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return new(
                requestId,
                "x",
                [],
                false,
                null,
                null,
                null);
            await Task.Yield();
        }
    }

    private static async IAsyncEnumerable<AssistantStreamUpdate> PausedStreamAsync(
        Guid requestId,
        [System.Runtime.CompilerServices.EnumeratorCancellation]
        CancellationToken cancellationToken)
    {
        yield return new(
            requestId,
            "first",
            [],
            false,
            null,
            null,
            null);
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
    }

    private static async Task<List<AssistantStreamUpdate>> ReadAllAsync(
        IAsyncEnumerable<AssistantStreamUpdate> updates)
    {
        var result = new List<AssistantStreamUpdate>();
        await foreach (var update in updates)
        {
            result.Add(update);
        }

        return result;
    }

    private sealed class StreamingAssistantProvider(
        Func<AssistantRequest, CancellationToken, IAsyncEnumerable<AssistantStreamUpdate>>
            streamFactory,
        Func<CancellationToken, ValueTask>? cancelFactory = null) : IAssistantProvider
    {
        public ValueTask<AssistantProviderCapabilities> GetCapabilitiesAsync(
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(Capabilities());
        }

        public ValueTask<IAssistantSession> CreateSessionAsync(
            AssistantSessionRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IAssistantSession session = new Session(streamFactory, cancelFactory);
            return ValueTask.FromResult(session);
        }

        private sealed class Session(
            Func<AssistantRequest, CancellationToken, IAsyncEnumerable<AssistantStreamUpdate>>
                streamFactory,
            Func<CancellationToken, ValueTask>? cancelFactory) : IAssistantSession
        {
            public ValueTask<AssistantResponse> CompleteAsync(
                AssistantRequest request,
                CancellationToken cancellationToken) =>
                throw new NotSupportedException();

            public IAsyncEnumerable<AssistantStreamUpdate> CompleteStreamingAsync(
                AssistantRequest request,
                CancellationToken cancellationToken) =>
                streamFactory(request, cancellationToken);

            public ValueTask CancelAsync(CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return cancelFactory?.Invoke(cancellationToken)
                    ?? ValueTask.CompletedTask;
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class SyntheticProviderException()
        : Exception("Synthetic provider fault.");

    private static AssistantProviderProfile Profile() =>
        new(
            new Uri("https://api.example.test/v1"),
            "compatible-model",
            "credential://assistant/byok-primary",
            TimeSpan.FromSeconds(30),
            "Provider receives submitted task content.",
            "Provider retention disclosed.",
            10_000,
            2_000);
}
