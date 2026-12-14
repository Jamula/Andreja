using Andreja.Platform.Contracts.Assistant;
using Andreja.Platform.Contracts.Composition;
using Andreja.Platform.Contracts.Skills;
using Microsoft.Extensions.AI;
using OpenAI;
using System.ClientModel;
using System.ClientModel.Primitives;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OpenAIChatClient = OpenAI.Chat.ChatClient;

namespace Andreja.Adapters.Assistant.ExtensionsAi;

public sealed partial class ExtensionsAiAssistantAdapter(
    AssistantProviderProfile profile,
    IChatClient client,
    long approvedExternalTotalUnits = 0) : IAdapterBoundary, IAssistantProvider
{
    private readonly AssistantProviderProfile profile =
        OpenAiCompatible.OpenAiCompatibleAssistantAdapter.Validate(profile);
    private readonly IChatClient client =
        client ?? throw new ArgumentNullException(nameof(client));
    private readonly OpenAiCompatible.AssistantUsageBudget externalUsageBudget =
        new(ValidateApprovedExternalTotalUnits(approvedExternalTotalUnits));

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
                | AssistantCapability.Cancellation
                | AssistantCapability.Streaming));
    }

    public ValueTask<IAssistantSession> CreateSessionAsync(
        AssistantSessionRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        AssistantExecutionContextContract.RequireBoundContext(request);
        if (request.SessionId == Guid.Empty)
        {
            throw new ArgumentException("A session ID is required.", nameof(request));
        }

        IAssistantSession session = new Session(
            profile,
            request,
            client,
            externalUsageBudget);
        return ValueTask.FromResult(session);
    }

    public HttpClientHandler CreateNoRedirectHandler()
    {
        OpenAiCompatible.OpenAiCompatibleAssistantAdapter.Validate(profile);
        return new()
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseDefaultCredentials = false,
            UseProxy = false,
        };
    }

    public static HttpClientHandler CreateNoRedirectHandler(
        AssistantProviderProfile profile) =>
        new ExtensionsAiAssistantAdapter(profile, new DisabledChatClient())
            .CreateNoRedirectHandler();

    public static IChatClient CreateLocalChatClient(
        AssistantProviderProfile profile)
    {
        OpenAiCompatible.OpenAiCompatibleAssistantAdapter.Validate(profile);
        if (!profile.Endpoint.IsLoopback
            || profile.Endpoint.Scheme != Uri.UriSchemeHttp)
        {
            throw new ArgumentException(
                "The concrete local profile requires a loopback HTTP endpoint.",
                nameof(profile));
        }

        var httpClient = new HttpClient(CreateNoRedirectHandler(profile))
        {
            Timeout = profile.Timeout,
        };
        try
        {
            var options = new OpenAIClientOptions
            {
                Endpoint = profile.Endpoint,
                Transport = new HttpClientPipelineTransport(httpClient),
            };
            var chatClient = new OpenAIChatClient(
                profile.Model,
                new ApiKeyCredential("local-loopback-only"),
                options).AsIChatClient();
            return new OwnedChatClient(chatClient, httpClient);
        }
        catch (Exception exception) when (
            exception is ArgumentException or InvalidOperationException)
        {
            httpClient.Dispose();
            throw;
        }
    }

    public static AssistantProviderProfile ValidateProfile(
        AssistantProviderProfile profile) =>
        OpenAiCompatible.OpenAiCompatibleAssistantAdapter.Validate(profile);

    internal static string ProviderToolName(string toolName) =>
        Session.ProviderToolName(toolName);

    private sealed class Session(
        AssistantProviderProfile profile,
        AssistantSessionRequest sessionRequest,
        IChatClient client,
        OpenAiCompatible.AssistantUsageBudget externalUsageBudget) : IAssistantSession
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
            var options = CreateChatOptions(profile, tools);
            var messages = BuildMessages(request);
            var estimatedInputUnits = EstimateInputUnits(messages, tools);
            if (profile.MaximumInputUnits is { } maximumInputUnits
                && estimatedInputUnits > maximumInputUnits)
            {
                return Failure(
                    request.RequestId,
                    "input-limit-exceeded",
                    "The assistant request exceeds the configured input limit.",
                    false,
                    profile,
                    estimatedInputUnits);
            }

            using var reservation = profile.Endpoint.IsLoopback
                ? OpenAiCompatible.AssistantUsageReservation.Unmetered
                : externalUsageBudget.TryReserve(MaximumReservedUnits(profile));
            if (reservation is null)
            {
                return Failure(
                    request.RequestId,
                    "external-usage-budget-exhausted",
                    "The approved external assistant budget has no remaining capacity.",
                    false,
                    profile);
            }

            using var timeout = new CancellationTokenSource(profile.Timeout);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                sessionCancellation.Token,
                timeout.Token);
            var stopwatch = Stopwatch.StartNew();
            try
            {
                reservation.MarkRequestStarted();
                var response = await client.GetResponseAsync(
                    messages,
                    options,
                    linked.Token).ConfigureAwait(false);
                stopwatch.Stop();

                var inputUnits = response.Usage?.InputTokenCount;
                var outputUnits = response.Usage?.OutputTokenCount;
                if (!profile.Endpoint.IsLoopback
                    && (inputUnits is null || outputUnits is null))
                {
                    var missingUsage = new AssistantUsage(
                        "microsoft-extensions-ai",
                        response.ModelId ?? profile.Model,
                        inputUnits,
                        outputUnits,
                        stopwatch.Elapsed,
                        "usage-unavailable",
                        0,
                        0);
                    OpenAiCompatible.OpenAiCompatibleMetrics.Record(missingUsage);
                    return new(
                        request.RequestId,
                        AssistantResponseStatus.Failed,
                        null,
                        [],
                        missingUsage,
                        new(
                            "usage-unavailable",
                            "The external assistant did not report reconcilable usage.",
                            false));
                }

                if (InputOrOutputLimitExceeded(profile, inputUnits, outputUnits))
                {
                    var exceededUsage = new AssistantUsage(
                        "microsoft-extensions-ai",
                        response.ModelId ?? profile.Model,
                        inputUnits,
                        outputUnits,
                        stopwatch.Elapsed,
                        "usage-limit-exceeded",
                        0,
                        0);
                    OpenAiCompatible.OpenAiCompatibleMetrics.Record(exceededUsage);
                    return new(
                        request.RequestId,
                        AssistantResponseStatus.Failed,
                        null,
                        [],
                        exceededUsage,
                        new(
                            "usage-limit-exceeded",
                            "The assistant response exceeded the configured input or output limit.",
                            false));
                }

                var functionCalls = response.Messages
                    .SelectMany(message => message.Contents)
                    .OfType<FunctionCallContent>()
                    .ToArray();
                if (!TryMapToolCalls(tools, functionCalls, out var toolCalls))
                {
                    var deniedUsage = Usage(
                        "tool-call-not-authorized",
                        stopwatch.Elapsed,
                        inputUnits,
                        outputUnits);
                    OpenAiCompatible.OpenAiCompatibleMetrics.Record(deniedUsage);
                    return new(
                        request.RequestId,
                        AssistantResponseStatus.Failed,
                        null,
                        [],
                        deniedUsage,
                        new(
                            "tool-call-not-authorized",
                            "The assistant returned a tool call outside the request allowlist.",
                            false));
                }

                reservation.Commit(SumUnits(inputUnits, outputUnits));
                var completedUsage = new AssistantUsage(
                    "microsoft-extensions-ai",
                    response.ModelId ?? profile.Model,
                    inputUnits,
                    outputUnits,
                    stopwatch.Elapsed,
                    "completed",
                    0,
                    functionCalls.Length);
                OpenAiCompatible.OpenAiCompatibleMetrics.Record(completedUsage);
                return new(
                    request.RequestId,
                    AssistantResponseStatus.Completed,
                    response.Text,
                    toolCalls,
                    completedUsage,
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
            catch (Exception exception) when (
                exception is HttpRequestException or IOException)
            {
                var usage = Usage("provider-unavailable", stopwatch.Elapsed);
                OpenAiCompatible.OpenAiCompatibleMetrics.Record(usage);
                return new(
                    request.RequestId,
                    AssistantResponseStatus.Failed,
                    null,
                    [],
                    usage,
                    new(
                        "provider-unavailable",
                        "The assistant provider could not be reached.",
                        true));
            }
        }

        public async IAsyncEnumerable<AssistantStreamUpdate> CompleteStreamingAsync(
            AssistantRequest request,
            [System.Runtime.CompilerServices.EnumeratorCancellation]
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
            var options = CreateChatOptions(profile, tools);
            var messages = BuildMessages(request);
            var estimatedInputUnits = EstimateInputUnits(messages, tools);
            if (profile.MaximumInputUnits is { } maximumInputUnits
                && estimatedInputUnits > maximumInputUnits)
            {
                var failure = Failure(
                    request.RequestId,
                    "input-limit-exceeded",
                    "The assistant request exceeds the configured input limit.",
                    false,
                    profile,
                    estimatedInputUnits);
                yield return new(
                    failure.RequestId,
                    null,
                    [],
                    true,
                    failure.Status,
                    failure.Usage,
                    failure.Failure);
                yield break;
            }
            using var timeout = new CancellationTokenSource(profile.Timeout);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                sessionCancellation.Token,
                timeout.Token);
            using var reservation = profile.Endpoint.IsLoopback
                ? OpenAiCompatible.AssistantUsageReservation.Unmetered
                : externalUsageBudget.TryReserve(MaximumReservedUnits(profile));
            if (reservation is null)
            {
                var failure = Failure(
                    request.RequestId,
                    "external-usage-budget-exhausted",
                    "The approved external assistant budget has no remaining capacity.",
                    false,
                    profile);
                yield return new(
                    failure.RequestId,
                    null,
                    [],
                    true,
                    failure.Status,
                    failure.Usage,
                    failure.Failure);
                yield break;
            }

            var stopwatch = Stopwatch.StartNew();
            var toolCalls = new List<AssistantToolCall>();
            long? inputUnits = null;
            long? outputUnits = null;
            reservation.MarkRequestStarted();
            await foreach (var item in GetProviderStreamingUpdatesAsync(
                messages,
                options,
                linked.Token).ConfigureAwait(false))
            {
                if (item.Error is not null)
                {
                    stopwatch.Stop();
                    if (item.Error is OperationCanceledException)
                    {
                        var timedOut = timeout.IsCancellationRequested
                            && !cancellationToken.IsCancellationRequested
                            && !sessionCancellation.IsCancellationRequested;
                        var usage = Usage(
                            timedOut ? "provider-timeout" : "cancelled",
                            stopwatch.Elapsed);
                        OpenAiCompatible.OpenAiCompatibleMetrics.Record(usage);
                        yield return new(
                            request.RequestId,
                            null,
                            [],
                            true,
                            timedOut
                                ? AssistantResponseStatus.Failed
                                : AssistantResponseStatus.Cancelled,
                            usage,
                            timedOut
                                ? new(
                                    "provider-timeout",
                                    "The assistant provider timed out.",
                                    true)
                                : null);
                        yield break;
                    }

                    if (item.Error is HttpRequestException or IOException)
                    {
                        var usage = Usage("provider-unavailable", stopwatch.Elapsed);
                        OpenAiCompatible.OpenAiCompatibleMetrics.Record(usage);
                        yield return new(
                            request.RequestId,
                            null,
                            [],
                            true,
                            AssistantResponseStatus.Failed,
                            usage,
                            new(
                                "provider-unavailable",
                                "The assistant provider could not be reached.",
                                true));
                        yield break;
                    }

                    throw new UnreachableException();
                }

                var update = item.Update
                    ?? throw new InvalidOperationException(
                        "The provider stream returned an empty update.");
                foreach (var usage in update.Contents.OfType<UsageContent>())
                {
                    inputUnits = usage.Details.InputTokenCount;
                    outputUnits = usage.Details.OutputTokenCount;
                }

                var functionCalls = update.Contents.OfType<FunctionCallContent>().ToArray();
                if (!TryMapToolCalls(tools, functionCalls, out var updateCalls))
                {
                    var denied = Failure(
                        request.RequestId,
                        "tool-call-not-authorized",
                        "The assistant returned a tool call outside the request allowlist.",
                        false,
                        profile);
                    yield return new(
                        denied.RequestId,
                        null,
                        [],
                        true,
                        denied.Status,
                        denied.Usage,
                        denied.Failure);
                    yield break;
                }

                toolCalls.AddRange(updateCalls);
                if (!string.IsNullOrEmpty(update.Text) || updateCalls.Length > 0)
                {
                    yield return new(
                        request.RequestId,
                        update.Text,
                        updateCalls,
                        false,
                        null,
                        null,
                        null);
                }
            }

            stopwatch.Stop();
            if (!profile.Endpoint.IsLoopback
                && (inputUnits is null || outputUnits is null))
            {
                var missingUsage = Failure(
                    request.RequestId,
                    "usage-unavailable",
                    "The external assistant did not report reconcilable usage.",
                    false,
                    profile);
                yield return new(
                    missingUsage.RequestId,
                    null,
                    toolCalls,
                    true,
                    missingUsage.Status,
                    missingUsage.Usage,
                    missingUsage.Failure);
                yield break;
            }

            if (InputOrOutputLimitExceeded(profile, inputUnits, outputUnits))
            {
                var exceededUsage = Usage(
                    "usage-limit-exceeded",
                    stopwatch.Elapsed,
                    inputUnits,
                    outputUnits);
                OpenAiCompatible.OpenAiCompatibleMetrics.Record(exceededUsage);
                yield return new(
                    request.RequestId,
                    null,
                    [],
                    true,
                    AssistantResponseStatus.Failed,
                    exceededUsage,
                    new(
                        "usage-limit-exceeded",
                        "The assistant response exceeded the configured input or output limit.",
                        false));
                yield break;
            }

            reservation.Commit(SumUnits(inputUnits, outputUnits));
            var finalUsage = Usage(
                "completed",
                stopwatch.Elapsed,
                inputUnits,
                outputUnits,
                toolCalls.Count);
            OpenAiCompatible.OpenAiCompatibleMetrics.Record(finalUsage);
            yield return new(
                request.RequestId,
                null,
                toolCalls,
                true,
                AssistantResponseStatus.Completed,
                finalUsage,
                null);
        }

        private async IAsyncEnumerable<ProviderStreamItem> GetProviderStreamingUpdatesAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions options,
            [System.Runtime.CompilerServices.EnumeratorCancellation]
            CancellationToken cancellationToken)
        {
            IAsyncEnumerator<ChatResponseUpdate>? enumerator = null;
            Exception? startError = null;
            try
            {
                enumerator = client.GetStreamingResponseAsync(
                        messages,
                        options,
                        cancellationToken)
                    .GetAsyncEnumerator(cancellationToken);
            }
            catch (Exception exception) when (
                exception is OperationCanceledException
                    or HttpRequestException
                    or IOException)
            {
                startError = exception;
            }

            if (startError is not null)
            {
                yield return new(null, startError);
                yield break;
            }

            var activeEnumerator = enumerator!;
            try
            {
                while (true)
                {
                    var hasUpdate = false;
                    Exception? moveError = null;
                    try
                    {
                        hasUpdate = await activeEnumerator.MoveNextAsync()
                            .ConfigureAwait(false);
                    }
                    catch (Exception exception) when (
                        exception is OperationCanceledException
                            or HttpRequestException
                            or IOException)
                    {
                        moveError = exception;
                    }

                    if (moveError is not null)
                    {
                        yield return new(null, moveError);
                        yield break;
                    }

                    if (!hasUpdate)
                    {
                        yield break;
                    }

                    yield return new(activeEnumerator.Current, null);
                }
            }
            finally
            {
                await activeEnumerator.DisposeAsync().ConfigureAwait(false);
            }
        }

        private sealed record ProviderStreamItem(
            ChatResponseUpdate? Update,
            Exception? Error);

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

        private AssistantUsage Usage(
            string resultClass,
            TimeSpan duration,
            long? inputUnits = null,
            long? outputUnits = null,
            int toolCount = 0) =>
            new(
                "microsoft-extensions-ai",
                profile.Model,
                inputUnits,
                outputUnits,
                duration,
                resultClass,
                0,
                toolCount);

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
            return AIFunctionFactory.CreateDeclaration(
                ProviderToolName(tool.Name),
                tool.Description,
                schema);
        }

        private static ChatOptions CreateChatOptions(
            AssistantProviderProfile profile,
            IReadOnlyList<ToolDefinition> tools) =>
            new()
            {
                ModelId = profile.Model,
                Tools = tools.Select(CreateToolDeclaration).Cast<AITool>().ToList(),
                MaxOutputTokens =
                    profile.MaximumOutputUnits is { } units
                        ? (int)Math.Min(units, int.MaxValue)
                        : null,
            };

        private static List<ChatMessage> BuildMessages(
            AssistantRequest request)
        {
            var messages = new List<ChatMessage>();
            foreach (var message in request.History ?? [])
            {
                messages.Add(new(
                    message.Role switch
                    {
                        AssistantMessageRole.System => ChatRole.System,
                        AssistantMessageRole.Assistant => ChatRole.Assistant,
                        _ => ChatRole.User,
                    },
                    message.Content));
            }

            messages.Add(new(ChatRole.User, request.Content));
            return messages;
        }

        private static bool TryMapToolCalls(
            IReadOnlyList<ToolDefinition> tools,
            IEnumerable<FunctionCallContent> calls,
            out AssistantToolCall[] mapped)
        {
            var byName = tools.ToDictionary(
                tool => ProviderToolName(tool.Name),
                tool => tool,
                StringComparer.Ordinal);
            var result = new List<AssistantToolCall>();
            foreach (var call in calls)
            {
                if (!byName.TryGetValue(call.Name, out var tool))
                {
                    mapped = [];
                    return false;
                }

                var arguments = (call.Arguments ?? new Dictionary<string, object?>())
                    .ToDictionary(
                        pair => pair.Key,
                        pair => JsonSerializer.SerializeToElement(pair.Value),
                        StringComparer.Ordinal);
                if (!ValidateArguments(tool, arguments))
                {
                    mapped = [];
                    return false;
                }

                result.Add(new(tool.Name, arguments));
            }

            mapped = result.ToArray();
            return true;
        }

        internal static string ProviderToolName(string toolName)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(toolName);
            var digest = Convert.ToHexStringLower(
                SHA256.HashData(Encoding.UTF8.GetBytes(toolName)));
            return $"a_{digest[..62]}";
        }

        private static bool ValidateArguments(
            ToolDefinition tool,
            IReadOnlyDictionary<string, JsonElement> arguments)
        {
            if (arguments.Keys.Any(name =>
                    !tool.InputSchema.Any(field =>
                        string.Equals(field.Name, name, StringComparison.Ordinal))))
            {
                return false;
            }

            foreach (var field in tool.InputSchema)
            {
                if (!arguments.TryGetValue(field.Name, out var value))
                {
                    if (field.Required)
                    {
                        return false;
                    }

                    continue;
                }

                var matches = field.Kind switch
                {
                    ToolValueKind.Text => value.ValueKind == JsonValueKind.String,
                    ToolValueKind.Numeric => value.ValueKind == JsonValueKind.Number,
                    ToolValueKind.Logical =>
                        value.ValueKind is JsonValueKind.True or JsonValueKind.False,
                    ToolValueKind.Structured => value.ValueKind == JsonValueKind.Object,
                    ToolValueKind.Sequence => value.ValueKind == JsonValueKind.Array,
                    _ => false,
                };
                if (!matches)
                {
                    return false;
                }
            }

            return true;
        }

        private static long EstimateInputUnits(
            IEnumerable<ChatMessage> messages,
            IReadOnlyList<ToolDefinition> tools)
        {
            var serializedMessages = JsonSerializer.Serialize(
                messages.Select(message => new
                {
                    role = message.Role.ToString(),
                    content = message.Text,
                }));
            var serializedTools = JsonSerializer.Serialize(
                tools.Select(tool =>
                    new
                    {
                        Name = ProviderToolName(tool.Name),
                        tool.Description,
                        tool.InputSchema,
                    }));
            var bytes = Encoding.UTF8.GetByteCount(serializedTools)
                + Encoding.UTF8.GetByteCount(serializedMessages)
                + 1024L;
            return Math.Max(1, (bytes + 3L) / 4L);
        }

    }

    private static long ValidateApprovedExternalTotalUnits(long units) =>
        units >= 0
            ? units
            : throw new ArgumentOutOfRangeException(
                nameof(units),
                "Approved external units cannot be negative.");

    private static long MaximumReservedUnits(AssistantProviderProfile profile)
    {
        if (profile.MaximumInputUnits is not { } input
            || profile.MaximumOutputUnits is not { } output
            || input <= 0
            || output <= 0)
        {
            return 0;
        }

        return checked(input + output);
    }

    private static bool InputOrOutputLimitExceeded(
        AssistantProviderProfile profile,
        long? inputUnits,
        long? outputUnits)
    {
        if (inputUnits is < 0 || outputUnits is < 0)
        {
            return true;
        }

        return inputUnits > profile.MaximumInputUnits
            || outputUnits > profile.MaximumOutputUnits;
    }

    private static long SumUnits(long? inputUnits, long? outputUnits) =>
        checked((inputUnits ?? 0) + (outputUnits ?? 0));

    private static AssistantResponse Failure(
        Guid requestId,
        string code,
        string message,
        bool isTransient,
        AssistantProviderProfile profile,
        long? inputUnits = null)
    {
        var usage = new AssistantUsage(
            "microsoft-extensions-ai",
            profile.Model,
            inputUnits,
            null,
            TimeSpan.Zero,
            code,
            0,
            0);
        OpenAiCompatible.OpenAiCompatibleMetrics.Record(usage);
        return new(
            requestId,
            AssistantResponseStatus.Failed,
            null,
            [],
            usage,
            new(code, message, isTransient));
    }

    private sealed class DisabledChatClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }

    private sealed class OwnedChatClient(
        IChatClient inner,
        HttpClient httpClient) : IChatClient
    {
        private int disposed;

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            inner.GetResponseAsync(messages, options, cancellationToken);

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            inner.GetStreamingResponseAsync(messages, options, cancellationToken);

        public object? GetService(Type serviceType, object? serviceKey = null) =>
            inner.GetService(serviceType, serviceKey);

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) == 0)
            {
                inner.Dispose();
                httpClient.Dispose();
            }
        }
    }
}
