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

        Assert.AreSame(first, replay);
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
        CollectionAssert.AreEqual(first, replay);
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
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(
            () => session.CompleteAsync(request, CancellationToken.None).AsTask());
        await session.DisposeAsync();

        Assert.AreEqual(1, providerCalls);
        Assert.AreEqual(1, sink.Entries.Count(entry =>
            entry.Event == AssistantSessionLifecycleEvent.Cancelled));
        Assert.AreEqual(1, sink.Entries.Count(entry =>
            entry.Event == AssistantSessionLifecycleEvent.RequestCancelled));
        Assert.AreEqual(1, sink.Entries.Count(entry =>
            entry.Event == AssistantSessionLifecycleEvent.RequestReplayed
            && entry.Status == AssistantResponseStatus.Cancelled));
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
