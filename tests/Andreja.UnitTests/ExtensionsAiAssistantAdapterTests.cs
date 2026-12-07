using Andreja.Adapters.Assistant.ExtensionsAi;
using Andreja.Platform.Contracts.Assistant;
using Andreja.Platform.Contracts.Sharing;
using Andreja.Platform.Contracts.Skills;
using Microsoft.Extensions.AI;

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
        Assert.AreEqual("open-loops.propose-task", tools[0].Name);
        Assert.AreEqual(0, client.Executions);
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
        Func<CancellationToken, Task<ChatResponse>>? responseFactory = null) : IChatClient
    {
        public ChatMessage[]? Messages { get; private set; }
        public ChatOptions? Options { get; private set; }
        public int Executions { get; private set; }

        public async Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Messages = messages.ToArray();
            Options = options;
            if (responseFactory is not null)
            {
                return await responseFactory(cancellationToken);
            }

            var functionCall = new FunctionCallContent(
                "call-1",
                "open-loops.propose-task",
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
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) =>
            serviceType.IsInstanceOfType(this) ? this : null;

        public void Dispose()
        {
        }
    }
}
