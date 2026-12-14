using Andreja.Platform.Contracts.Skills;

namespace Andreja.Platform.Contracts.Assistant;

[Flags]
public enum AssistantCapability
{
    None = 0,
    TextCompletion = 1,
    TypedTools = 2,
    UsageReporting = 4,
    Cancellation = 8,
    Streaming = 16,
}

public enum AssistantResponseStatus
{
    Completed,
    Failed,
    Cancelled,
}

public sealed record AssistantProviderCapabilities(
    string Provider,
    string Model,
    AssistantCapability Capabilities);

public enum AssistantRequestMode
{
    Completion,
    Streaming,
}

public enum AssistantSessionLifecycleEvent
{
    Created,
    RequestStarted,
    RequestCompleted,
    RequestFailed,
    RequestCancelled,
    RequestReplayed,
    Cancelled,
    Disposed,
}

public sealed record AssistantExecutionContext(
    Guid TenantId,
    Guid AppUserId,
    Guid PrincipalId,
    string Purpose);

public sealed record AssistantSessionAuditEntry(
    Guid AuditId,
    Guid SessionId,
    AssistantExecutionContext Context,
    Guid? RequestId,
    AssistantSessionLifecycleEvent Event,
    AssistantRequestMode? RequestMode,
    AssistantResponseStatus? Status,
    long? InputUnits,
    long? OutputUnits,
    int? ToolCount,
    DateTimeOffset OccurredAt);

public interface IAssistantSessionAuditSink
{
    ValueTask<IAssistantSessionAuditReservation> ReserveAsync(
        int entryCount,
        CancellationToken cancellationToken);

    ValueTask AppendAsync(
        AssistantSessionAuditEntry entry,
        CancellationToken cancellationToken);

    ValueTask<IReadOnlyList<AssistantSessionAuditEntry>> DrainAsync(
        Guid tenantId,
        Guid appUserId,
        Guid principalId,
        int maximumEntries,
        CancellationToken cancellationToken);
}

public interface IAssistantSessionAuditReservation : IAsyncDisposable
{
    ValueTask AppendAsync(
        AssistantSessionAuditEntry entry,
        CancellationToken cancellationToken);
}

public sealed record AssistantSessionRequest(
    Guid SessionId,
    AssistantExecutionContext Context,
    IReadOnlyList<ToolDefinition> AllowedTools);

public sealed record AssistantRequest(
    Guid RequestId,
    string Content,
    IReadOnlyList<string> AllowedToolNames,
    IReadOnlyList<AssistantMessage>? History = null);

public enum AssistantMessageRole
{
    System,
    User,
    Assistant,
}

public sealed record AssistantMessage(
    AssistantMessageRole Role,
    string Content);

public sealed record AssistantToolCall(
    string ToolName,
    IReadOnlyDictionary<string, System.Text.Json.JsonElement> Arguments);

public sealed record AssistantUsage(
    string Provider,
    string Model,
    long? InputUnits,
    long? OutputUnits,
    TimeSpan Duration,
    string ResultClass,
    int RetryCount,
    int ToolCount);

public sealed record AssistantFailure(string Code, string Message, bool IsTransient);

public sealed record AssistantResponse(
    Guid RequestId,
    AssistantResponseStatus Status,
    string? Content,
    IReadOnlyList<AssistantToolCall> ToolCalls,
    AssistantUsage Usage,
    AssistantFailure? Failure);

public sealed record AssistantStreamUpdate(
    Guid RequestId,
    string? ContentDelta,
    IReadOnlyList<AssistantToolCall> ToolCalls,
    bool IsFinal,
    AssistantResponseStatus? FinalStatus,
    AssistantUsage? Usage,
    AssistantFailure? Failure);

public interface IAssistantProvider
{
    ValueTask<AssistantProviderCapabilities> GetCapabilitiesAsync(
        CancellationToken cancellationToken);

    ValueTask<IAssistantSession> CreateSessionAsync(
        AssistantSessionRequest request,
        CancellationToken cancellationToken);
}

public interface IAssistantSession : IAsyncDisposable
{
    ValueTask<AssistantResponse> CompleteAsync(
        AssistantRequest request,
        CancellationToken cancellationToken);

    async IAsyncEnumerable<AssistantStreamUpdate> CompleteStreamingAsync(
        AssistantRequest request,
        [System.Runtime.CompilerServices.EnumeratorCancellation]
        CancellationToken cancellationToken)
    {
        var response = await CompleteAsync(
            request,
            cancellationToken).ConfigureAwait(false);
        yield return new(
            response.RequestId,
            response.Content,
            response.ToolCalls,
            true,
            response.Status,
            response.Usage,
            response.Failure);
    }

    ValueTask CancelAsync(CancellationToken cancellationToken);
}

public sealed record AssistantProviderProfile(
    Uri Endpoint,
    string Model,
    string CredentialHandle,
    TimeSpan Timeout,
    string ProviderDisclosure,
    string RetentionDisclosure,
    long? MaximumInputUnits,
    long? MaximumOutputUnits);
