using Andreja.Adapters.Assistant.ExtensionsAi;
using Andreja.Adapters.Assistant.OpenAiCompatible;
using Andreja.Modules.Assistant;
using Andreja.Platform.Contracts.Assistant;
using Microsoft.Extensions.AI;

namespace Andreja.UnitTests;

[TestClass]
public sealed class AssistantExecutionContextTests
{
    [TestMethod]
    public async Task SessionCreationRejectsUnboundContextForEveryProvider()
    {
        using var client = new NeverCalledChatClient();
        IAssistantProvider[] providers =
        [
            new OpenAiCompatibleAssistantAdapter(),
            new ExtensionsAiAssistantAdapter(
                new AssistantProviderProfile(
                    new Uri("http://localhost/v1"),
                    "local-model",
                    "credential://assistant/local",
                    TimeSpan.FromSeconds(5),
                    "The local provider receives submitted task content.",
                    "The local provider retention policy was reviewed.",
                    1_000,
                    100),
                client),
            new DeterministicAssistantProvider(
                new(
                    "deterministic",
                    "synthetic",
                    AssistantCapability.TextCompletion),
                (_, _) => throw new InvalidOperationException(
                    "The responder must not be called.")),
        ];
        var complete = new AssistantExecutionContext(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            "task.capture");
        AssistantExecutionContext?[] invalidContexts =
        [
            complete with { TenantId = Guid.Empty },
            complete with { AppUserId = Guid.Empty },
            complete with { PrincipalId = Guid.Empty },
            complete with { Purpose = " " },
            null,
        ];

        foreach (var provider in providers)
        {
            foreach (var context in invalidContexts)
            {
                await Assert.ThrowsExactlyAsync<ArgumentException>(async () =>
                    await provider.CreateSessionAsync(
                        new(Guid.CreateVersion7(), context!, []),
                        CancellationToken.None));
            }
        }

        Assert.AreEqual(0, client.ProviderCalls);
    }

    private sealed class NeverCalledChatClient : IChatClient
    {
        public int ProviderCalls { get; private set; }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            ProviderCalls++;
            throw new InvalidOperationException("The provider must not be called.");
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            ProviderCalls++;
            throw new InvalidOperationException("The provider must not be called.");
        }

        public object? GetService(Type serviceType, object? serviceKey = null) =>
            serviceType.IsInstanceOfType(this) ? this : null;

        public void Dispose()
        {
        }
    }
}
