using Andreja.Adapters.Assistant.ExtensionsAi;
using Andreja.Adapters.Assistant.OpenAiCompatible;
using Andreja.Adapters.OpenTelemetry;
using Andreja.AppHost.OpenLoops;
using Andreja.Platform.Contracts.Assistant;
using Andreja.Platform.Contracts.Sharing;
using Andreja.Platform.Contracts.Skills;
using Microsoft.Extensions.AI;
using System.Diagnostics.Metrics;

namespace Andreja.UnitTests;

[TestClass]
public sealed class ExtensionsAiAssistantAdapterTests
{
    [TestMethod]
    public async Task SessionMapsPromptToolsAndFunctionCallsWithoutExecutingThem()
    {
        using var client = new RecordingChatClient();
        var adapter = new ExtensionsAiAssistantAdapter(Profile(), client);
        await using var session = await adapter.CreateSessionAsync(SessionRequest(), CancellationToken.None);

        var response = await session.CompleteAsync(Request(), CancellationToken.None);

        Assert.AreEqual(AssistantResponseStatus.Completed, response.Status);
        Assert.AreEqual("proposed", response.Content);
        Assert.HasCount(1, response.ToolCalls);
        Assert.AreEqual("open-loops.propose-task", response.ToolCalls[0].ToolName);
        Assert.AreEqual("Review task", response.ToolCalls[0].Arguments["title"].GetString());
        var messages = client.Messages;
        var options = client.Options;
        Assert.IsNotNull(messages);
        Assert.IsNotNull(options);
        Assert.AreEqual(ChatRole.User, messages[0].Role);
        Assert.AreEqual("Create a task.", messages[0].Text);
        var tools = options.Tools;
        Assert.IsNotNull(tools);
        Assert.HasCount(1, tools);
        Assert.AreEqual(
            ExtensionsAiAssistantAdapter.ProviderToolName("open-loops.propose-task"),
            tools[0].Name);
        Assert.AreEqual(1, client.ProviderCalls);
    }

    [TestMethod]
    public async Task SessionCancellationReturnsCancelledWithoutProviderCompletion()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var client = new RecordingChatClient(
            async token =>
            {
                started.SetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return new ChatResponse();
            });
        var adapter = new ExtensionsAiAssistantAdapter(Profile(), client);
        await using var session = await adapter.CreateSessionAsync(SessionRequest(), CancellationToken.None);

        var completion = session.CompleteAsync(Request(), CancellationToken.None).AsTask();
        await started.Task;
        await session.CancelAsync(CancellationToken.None);
        var response = await completion;

        Assert.AreEqual(AssistantResponseStatus.Cancelled, response.Status);
        Assert.AreEqual("cancelled", response.Usage.ResultClass);
    }

    [TestMethod]
    public async Task AdapterExposesCapabilitiesAndRejectsWidenedToolList()
    {
        using var client = new RecordingChatClient();
        var adapter = new ExtensionsAiAssistantAdapter(Profile(), client);

        var capabilities = await adapter.GetCapabilitiesAsync(CancellationToken.None);

        Assert.AreEqual("microsoft-extensions-ai", capabilities.Provider);
        Assert.AreEqual("local-model", capabilities.Model);
        Assert.IsTrue(capabilities.Capabilities.HasFlag(AssistantCapability.TypedTools));
        await using var session = await adapter.CreateSessionAsync(SessionRequest(), CancellationToken.None);
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(async () =>
            await session.CompleteAsync(
                Request() with { AllowedToolNames = ["unapproved-tool"] },
                CancellationToken.None));
    }

    [TestMethod]
    public async Task ExternalProviderIsHardStoppedBeforeCallWhenBudgetIsExhausted()
    {
        using var client = new RecordingChatClient();
        var profile = Profile() with
        {
            Endpoint = new("https://assistant.example.test/v1"),
        };
        var adapter = new ExtensionsAiAssistantAdapter(
            profile,
            client,
            approvedExternalTotalUnits: 16);
        await using var session = await adapter.CreateSessionAsync(
            SessionRequest(),
            CancellationToken.None);

        var response = await session.CompleteAsync(Request(), CancellationToken.None);

        Assert.AreEqual(AssistantResponseStatus.Failed, response.Status);
        Assert.AreEqual(
            "external-usage-budget-exhausted",
            response.Failure!.Code);
        Assert.AreEqual(0, client.ProviderCalls);
    }

    [TestMethod]
    public async Task ExternalProviderMustReturnUsageBeforeTheReservationCanComplete()
    {
        using var client = new RecordingChatClient(_ => Task.FromResult(
            new ChatResponse(new ChatMessage(ChatRole.Assistant, "complete"))));
        var profile = Profile() with
        {
            Endpoint = new("https://assistant.example.test/v1"),
        };
        var adapter = new ExtensionsAiAssistantAdapter(
            profile,
            client,
            approvedExternalTotalUnits: 10_000);
        await using var session = await adapter.CreateSessionAsync(
            SessionRequest(),
            CancellationToken.None);

        var response = await session.CompleteAsync(Request(), CancellationToken.None);

        Assert.AreEqual(AssistantResponseStatus.Failed, response.Status);
        Assert.AreEqual("usage-unavailable", response.Failure!.Code);

        var second = await session.CompleteAsync(
            Request() with { RequestId = Guid.CreateVersion7() },
            CancellationToken.None);
        Assert.AreEqual(
            "external-usage-budget-exhausted",
            second.Failure?.Code);
        Assert.AreEqual(1, client.ProviderCalls);
    }

    [TestMethod]
    public async Task ResponseUsageCannotExceedConfiguredLimits()
    {
        using var client = new RecordingChatClient(_ => Task.FromResult(
            new ChatResponse(new ChatMessage(ChatRole.Assistant, "too-large"))
            {
                Usage = new()
                {
                    InputTokenCount = 5000,
                    OutputTokenCount = 1,
                },
            }));
        var adapter = new ExtensionsAiAssistantAdapter(Profile(), client);
        await using var session = await adapter.CreateSessionAsync(
            SessionRequest(),
            CancellationToken.None);

        var response = await session.CompleteAsync(Request(), CancellationToken.None);

        Assert.AreEqual(AssistantResponseStatus.Failed, response.Status);
        Assert.AreEqual("usage-limit-exceeded", response.Failure!.Code);
        Assert.IsNull(response.Content);
    }

    [TestMethod]
    public async Task EstimatedInputCannotExceedConfiguredLimitBeforeProviderCall()
    {
        using var client = new RecordingChatClient();
        var adapter = new ExtensionsAiAssistantAdapter(
            Profile() with { MaximumInputUnits = 1 },
            client);
        await using var session = await adapter.CreateSessionAsync(
            SessionRequest(),
            CancellationToken.None);

        var response = await session.CompleteAsync(
            Request() with { Content = new string('x', 2048) },
            CancellationToken.None);

        Assert.AreEqual(AssistantResponseStatus.Failed, response.Status);
        Assert.AreEqual("input-limit-exceeded", response.Failure!.Code);
        Assert.AreEqual(0, client.ProviderCalls);
    }

    [TestMethod]
    public async Task ProviderCannotReturnAFunctionCallOutsideTheSessionAllowlist()
    {
        using var client = new RecordingChatClient(_ => Task.FromResult(
            new ChatResponse(new ChatMessage(
                ChatRole.Assistant,
                [new FunctionCallContent(
                    "call-1",
                    "unapproved-tool",
                    new Dictionary<string, object?>())]))));
        var adapter = new ExtensionsAiAssistantAdapter(Profile(), client);
        await using var session = await adapter.CreateSessionAsync(
            SessionRequest(),
            CancellationToken.None);

        var response = await session.CompleteAsync(Request(), CancellationToken.None);

        Assert.AreEqual(AssistantResponseStatus.Failed, response.Status);
        Assert.AreEqual("tool-call-not-authorized", response.Failure!.Code);
        Assert.IsEmpty(response.ToolCalls);
    }

    [TestMethod]
    public async Task ProviderFunctionCallArgumentsMustMatchTheAllowedSchema()
    {
        using var client = new RecordingChatClient(_ => Task.FromResult(
            new ChatResponse(new ChatMessage(
                ChatRole.Assistant,
                [new FunctionCallContent(
                    "call-1",
                    ExtensionsAiAssistantAdapter.ProviderToolName(
                        "open-loops.propose-task"),
                    new Dictionary<string, object?>
                    {
                        ["title"] = 42,
                    })]))));
        var adapter = new ExtensionsAiAssistantAdapter(Profile(), client);
        await using var session = await adapter.CreateSessionAsync(
            SessionRequest(),
            CancellationToken.None);

        var response = await session.CompleteAsync(
            Request(),
            CancellationToken.None);

        Assert.AreEqual(AssistantResponseStatus.Failed, response.Status);
        Assert.AreEqual("tool-call-not-authorized", response.Failure!.Code);
        Assert.IsEmpty(response.ToolCalls);
    }

    [TestMethod]
    public void LocalTransportHandlerRejectsRedirectsAndCredentialDefaults()
    {
        using var handler = ExtensionsAiAssistantAdapter.CreateNoRedirectHandler(Profile());

        Assert.IsFalse(handler.AllowAutoRedirect);
        Assert.IsFalse(handler.UseCookies);
        Assert.IsFalse(handler.UseDefaultCredentials);
    }

    [TestMethod]
    public void LocalInferenceProfilePreservesZeroExternalBudgetWhileExternalNeedsApproval()
    {
        var local = new ExtensionsAiProviderOptions
        {
            Model = "local-model",
            ProviderDisclosure = "Local loopback provider.",
            RetentionDisclosure = "Content remains local.",
            ApprovedExternalTotalUnits = 0,
        };
        var external = new ExtensionsAiProviderOptions
        {
            Endpoint = "https://assistant.example.test/v1",
            Model = "local-model",
            ProviderDisclosure =
                "The configured external provider receives the submitted request.",
            RetentionDisclosure =
                "Review the configured provider retention policy before use.",
            ApprovedExternalTotalUnits = 0,
        };

        Assert.IsTrue(
            OpenLoopsServiceCollectionExtensions.IsValidExtensionsAiConfiguration(local));
        Assert.IsFalse(
            OpenLoopsServiceCollectionExtensions.IsValidExtensionsAiConfiguration(external));
        Assert.IsTrue(
            OpenLoopsServiceCollectionExtensions.IsValidExtensionsAiConfiguration(
                new()
                {
                    Endpoint = external.Endpoint,
                    Model = external.Model,
                    ProviderDisclosure =
                        "The configured external provider receives the submitted request.",
                    RetentionDisclosure =
                        "Review the configured provider retention policy before use.",
                    ApprovedExternalTotalUnits =
                        external.MaximumInputUnits + external.MaximumOutputUnits,
                }));
    }

    [TestMethod]
    public void ConcreteLocalClientFactoryAllowsOnlyLoopbackHttp()
    {
        using var client = ExtensionsAiAssistantAdapter.CreateLocalChatClient(Profile());
        Assert.IsNotNull(client);

        Assert.ThrowsExactly<ArgumentException>(() =>
            ExtensionsAiAssistantAdapter.CreateLocalChatClient(
                Profile() with { Endpoint = new("https://assistant.example.test/v1") }));
    }

    [TestMethod]
    public async Task SessionStreamsDeltasAndFinalProposalWithConversationHistory()
    {
        using var client = new RecordingChatClient();
        var adapter = new ExtensionsAiAssistantAdapter(Profile(), client);
        await using var session = await adapter.CreateSessionAsync(
            SessionRequest(),
            CancellationToken.None);
        var request = Request() with
        {
            History =
            [
                new(AssistantMessageRole.User, "Earlier request"),
                new(AssistantMessageRole.Assistant, "Earlier response"),
            ],
        };
        var updates = new List<AssistantStreamUpdate>();

        await foreach (var update in session.CompleteStreamingAsync(
            request,
            CancellationToken.None))
        {
            updates.Add(update);
        }

        Assert.IsTrue(updates.Count >= 3);
        Assert.AreEqual(
            "proposed",
            string.Concat(updates.Where(update => !update.IsFinal)
                .Select(update => update.ContentDelta)));
        var final = updates[^1];
        Assert.IsTrue(final.IsFinal);
        Assert.AreEqual(AssistantResponseStatus.Completed, final.FinalStatus);
        Assert.HasCount(1, final.ToolCalls);
        Assert.AreEqual("Earlier request", client.Messages![0].Text);
        Assert.AreEqual(ChatRole.User, client.Messages[0].Role);
        Assert.AreEqual("Earlier response", client.Messages[1].Text);
        Assert.AreEqual(ChatRole.Assistant, client.Messages[1].Role);
        Assert.AreEqual("Create a task.", client.Messages[2].Text);
    }

    [TestMethod]
    public async Task TelemetryEmitsUsageWithoutPromptOrCompletionContent()
    {
        const string prompt = "private prompt must not enter telemetry";
        const string completion = "private completion must not enter telemetry";
        using var client = new RecordingChatClient(_ => Task.FromResult(
            new ChatResponse(new ChatMessage(ChatRole.Assistant, completion))
            {
                ModelId = "local-model",
                Usage = new()
                {
                    InputTokenCount = 3,
                    OutputTokenCount = 4,
                },
            }));
        var tagValues = new List<string>();
        using var listener = new MeterListener
        {
            InstrumentPublished = (instrument, meterListener) =>
            {
                if (instrument.Meter.Name is
                    OpenAiCompatibleMetrics.MeterName or AndrejaTelemetry.GenAiMeterName)
                {
                    meterListener.EnableMeasurementEvents(instrument);
                }
            },
        };
        listener.SetMeasurementEventCallback<long>((_, _, tags, _) =>
            CaptureTagValues(tags, tagValues));
        listener.SetMeasurementEventCallback<double>((_, _, tags, _) =>
            CaptureTagValues(tags, tagValues));
        listener.Start();
        var adapter = new ExtensionsAiAssistantAdapter(Profile(), client);
        await using var session = await adapter.CreateSessionAsync(
            SessionRequest(),
            CancellationToken.None);

        var response = await session.CompleteAsync(
            Request() with { Content = prompt },
            CancellationToken.None);

        Assert.AreEqual(AssistantResponseStatus.Completed, response.Status);
        Assert.IsNotEmpty(tagValues);
        Assert.IsFalse(tagValues.Any(value =>
            value.Contains(prompt, StringComparison.Ordinal)
            || value.Contains(completion, StringComparison.Ordinal)));
        Assert.IsFalse(tagValues.Any(value =>
            value.Contains("content", StringComparison.OrdinalIgnoreCase)));
    }

    private static AssistantSessionRequest SessionRequest() =>
        new(
            Guid.CreateVersion7(),
            new(
                Guid.CreateVersion7(),
                Guid.CreateVersion7(),
                Guid.CreateVersion7(),
                "task.capture"),
            [new ToolDefinition(
                "open-loops.propose-task",
                "1.0.0",
                "Propose a task.",
                "propose",
                "tasks",
                DisclosureLevel.Summary,
                [new("title", ToolValueKind.Text, true)],
                ["tasks.propose"],
                ["task.capture"])]);

    private static AssistantRequest Request() =>
        new(Guid.CreateVersion7(), "Create a task.", ["open-loops.propose-task"]);

    private static void CaptureTagValues(
        ReadOnlySpan<KeyValuePair<string, object?>> tags,
        List<string> values)
    {
        foreach (var tag in tags)
        {
            if (tag.Value is not null)
            {
                values.Add($"{tag.Key}={tag.Value}");
            }
        }
    }

    private static AssistantProviderProfile Profile() =>
        new(
            new("http://127.0.0.1:11434/v1"),
            "local-model",
            "credential://assistant/local",
            TimeSpan.FromSeconds(2),
            "Local loopback inference only.",
            "Content remains local.",
            4096,
            1024);

    private sealed class RecordingChatClient(
        Func<CancellationToken, Task<ChatResponse>>? responseFactory = null,
        Func<CancellationToken, IAsyncEnumerable<ChatResponseUpdate>>? streamFactory = null)
        : IChatClient
    {
        public ChatMessage[]? Messages { get; private set; }
        public ChatOptions? Options { get; private set; }
        public int ProviderCalls { get; private set; }

        public async Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Messages = messages.ToArray();
            Options = options;
            ProviderCalls++;
            if (responseFactory is not null)
            {
                return await responseFactory(cancellationToken);
            }

            var functionCall = new FunctionCallContent(
                "call-1",
                ExtensionsAiAssistantAdapter.ProviderToolName(
                    "open-loops.propose-task"),
                new Dictionary<string, object?> { ["title"] = "Review task" });
            return new(new ChatMessage(
                ChatRole.Assistant,
                new List<AIContent>
                {
                    new TextContent("proposed"),
                    functionCall,
                }))
            {
                ModelId = "local-model",
                Usage = new()
                {
                    InputTokenCount = 3,
                    OutputTokenCount = 2,
                },
            };
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Messages = messages.ToArray();
            Options = options;
            ProviderCalls++;
            return streamFactory?.Invoke(cancellationToken)
                ?? DefaultStreamAsync(cancellationToken);
        }

        private static async IAsyncEnumerable<ChatResponseUpdate> DefaultStreamAsync(
            [System.Runtime.CompilerServices.EnumeratorCancellation]
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return new(ChatRole.Assistant, "pro");
            yield return new(ChatRole.Assistant, "posed");
            yield return new(
                ChatRole.Assistant,
                new List<AIContent>
                {
                    new FunctionCallContent(
                        "call-1",
                        ExtensionsAiAssistantAdapter.ProviderToolName(
                            "open-loops.propose-task"),
                        new Dictionary<string, object?>
                        {
                            ["title"] = "Review task",
                        }),
                    new UsageContent(new()
                    {
                        InputTokenCount = 3,
                        OutputTokenCount = 2,
                    }),
                });
            await Task.CompletedTask;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) =>
            serviceType.IsInstanceOfType(this) ? this : null;

        public void Dispose()
        {
        }
    }
}
