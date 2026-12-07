using Andreja.Platform.Contracts.Assistant;
using Andreja.Platform.Contracts.Composition;
using Andreja.Platform.Contracts.Skills;
using Microsoft.Extensions.AI;
using System.Diagnostics;
using System.Text.Json;

namespace Andreja.Adapters.Assistant.ExtensionsAi;

public sealed class ExtensionsAiAssistantAdapter(
    AssistantProviderProfile profile,
    IChatClient client) : IAdapterBoundary, IAssistantProvider
{
    private readonly AssistantProviderProfile profile =
        OpenAiCompatible.OpenAiCompatibleAssistantAdapter.Validate(profile);
    private readonly IChatClient client =
        client ?? throw new ArgumentNullException(nameof(client));

    public ValueTask<AssistantProviderCapabilities> GetCapabilitiesAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(new AssistantProviderCapabilities(
            "microsoft-extensions-ai",
            profile.Model,
            AssistantCapability.TextCompletion
                | AssistantCapability.TypedTools
                | AssistantCapability.UsageReporting
                | AssistantCapability.Cancellation));
    }

    public ValueTask<IAssistantSession> CreateSessionAsync(
        AssistantSessionRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        if (request.SessionId == Guid.Empty)
        {
            throw new ArgumentException("A session ID is required.", nameof(request));
        }

        IAssistantSession session = new Session(profile, request, client);
        return ValueTask.FromResult(session);
    }

    private sealed class Session(
        AssistantProviderProfile profile,
        AssistantSessionRequest sessionRequest,
        IChatClient client) : IAssistantSession
    {
        private readonly CancellationTokenSource sessionCancellation = new();
        private bool disposed;

        public async ValueTask<AssistantResponse> CompleteAsync(
            AssistantRequest request,
            CancellationToken cancellationToken)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentNullException.ThrowIfNull(request);
            cancellationToken.ThrowIfCancellationRequested();

            if (request.RequestId == Guid.Empty)
            {
                throw new ArgumentException("A request ID is required.", nameof(request));
            }

            var tools = ResolveTools(sessionRequest, request);
            var options = new ChatOptions
            {
                ModelId = profile.Model,
                Tools = tools.Select(CreateToolDeclaration).Cast<AITool>().ToList(),
            };
            using var timeout = new CancellationTokenSource(profile.Timeout);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                sessionCancellation.Token,
                timeout.Token);
            var stopwatch = Stopwatch.StartNew();
            try
            {
                var response = await client.GetResponseAsync(
                    [new ChatMessage(ChatRole.User, request.Content)],
                    options,
                    linked.Token).ConfigureAwait(false);
                stopwatch.Stop();

                var usage = new AssistantUsage(
                    "microsoft-extensions-ai",
                    response.ModelId ?? profile.Model,
                    response.Usage?.InputTokenCount,
                    response.Usage?.OutputTokenCount,
                    stopwatch.Elapsed,
                    "completed",
                    0,
                    response.Messages.SelectMany(message => message.Contents)
                        .Count(content => content is FunctionCallContent));
                OpenAiCompatible.OpenAiCompatibleMetrics.Record(usage);
                var toolCalls = response.Messages
                    .SelectMany(message => message.Contents)
                    .OfType<FunctionCallContent>()
                    .Select(call => new AssistantToolCall(
                        call.Name,
                        (call.Arguments ?? new Dictionary<string, object?>()).ToDictionary(
                            pair => pair.Key,
                            pair => JsonSerializer.SerializeToElement(pair.Value),
                            StringComparer.Ordinal)))
                    .ToArray();
                return new(
                    request.RequestId,
                    AssistantResponseStatus.Completed,
                    response.Text,
                    toolCalls,
                    usage,
                    null);
            }
            catch (OperationCanceledException) when (
                timeout.IsCancellationRequested
                && !cancellationToken.IsCancellationRequested
                && !sessionCancellation.IsCancellationRequested)
            {
                var usage = Usage("provider-timeout", stopwatch.Elapsed);
                OpenAiCompatible.OpenAiCompatibleMetrics.Record(usage);
                return new(
                    request.RequestId,
                    AssistantResponseStatus.Failed,
                    null,
                    [],
                    usage,
                    new("provider-timeout", "The assistant provider timed out.", true));
            }
            catch (OperationCanceledException)
            {
                var usage = Usage("cancelled", stopwatch.Elapsed);
                OpenAiCompatible.OpenAiCompatibleMetrics.Record(usage);
                return new(
                    request.RequestId,
                    AssistantResponseStatus.Cancelled,
                    null,
                    [],
                    usage,
                    null);
            }
        }

        public ValueTask CancelAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            sessionCancellation.Cancel();
            return ValueTask.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            if (!disposed)
            {
                disposed = true;
                sessionCancellation.Cancel();
                sessionCancellation.Dispose();
            }

            return ValueTask.CompletedTask;
        }

        private AssistantUsage Usage(string resultClass, TimeSpan duration) =>
            new(
                "microsoft-extensions-ai",
                profile.Model,
                null,
                null,
                duration,
                resultClass,
                0,
                0);

        private static ToolDefinition[] ResolveTools(
            AssistantSessionRequest session,
            AssistantRequest request)
        {
            var allowedNames = session.AllowedTools
                .ToDictionary(tool => tool.Name, StringComparer.Ordinal);
            if (request.AllowedToolNames.Any(name => !allowedNames.ContainsKey(name)))
            {
                throw new InvalidOperationException("The request widened the session tool allowlist.");
            }

            return request.AllowedToolNames
                .Select(name => allowedNames[name])
                .ToArray();
        }

        private static AIFunctionDeclaration CreateToolDeclaration(ToolDefinition tool)
        {
            var properties = tool.InputSchema.ToDictionary(
                field => field.Name,
                field => new Dictionary<string, object?>
                {
                    ["type"] = field.Kind switch
                    {
                        ToolValueKind.Numeric => "number",
                        ToolValueKind.Logical => "boolean",
                        ToolValueKind.Structured => "object",
                        ToolValueKind.Sequence => "array",
                        _ => "string",
                    },
                },
                StringComparer.Ordinal);
            var schema = JsonSerializer.SerializeToElement(new Dictionary<string, object?>
            {
                ["type"] = "object",
                ["properties"] = properties,
                ["required"] = tool.InputSchema
                    .Where(field => field.Required)
                    .Select(field => field.Name)
                    .ToArray(),
                ["additionalProperties"] = false,
            });
            return AIFunctionFactory.CreateDeclaration(tool.Name, tool.Description, schema);
        }
    }
}
