using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Andreja.Api.Contracts.OpenLoops;

public static class OpenLoopsApi
{
    public const string RoutePrefix = "/api/v1/open-loops";
    public const string AntiforgeryRoute = "/api/v1/security/antiforgery";
    public const string AntiforgeryHeader = "X-CSRF-TOKEN";
}

public sealed record AssistantTaskRequest
{
    [Required]
    [StringLength(500, MinimumLength = 1)]
    public required string Message { get; init; }

    [MaxLength(20)]
    public IReadOnlyList<AssistantTurnDto> History { get; init; } = [];
}

public sealed record AssistantTurnDto(
    string Role,
    [property: StringLength(2000)] string Content);

public sealed record ConfirmProposalRequest
{
    [Range(1, long.MaxValue)]
    public required long ExpectedVersion { get; init; }

    [Required]
    [StringLength(128, MinimumLength = 8)]
    public required string IdempotencyKey { get; init; }
}

public sealed record CompleteTaskRequest
{
    [Range(1, long.MaxValue)]
    public required long ExpectedVersion { get; init; }

    [Required]
    [StringLength(128, MinimumLength = 8)]
    public required string IdempotencyKey { get; init; }
}

public sealed record ManualTaskRequest
{
    public required Guid TaskId { get; init; }

    [Required]
    [StringLength(200, MinimumLength = 1)]
    public required string Title { get; init; }

    [StringLength(3600)]
    public string? Details { get; init; }

    public DateTimeOffset? DueAt { get; init; }

    [MaxLength(12)]
    public string[] Tags { get; init; } = [];

    [StringLength(512)]
    public string? RecurrenceRule { get; init; }

    [Required]
    [StringLength(128, MinimumLength = 8)]
    public required string IdempotencyKey { get; init; }
}

public sealed record UpdateTaskRequest
{
    [Range(1, long.MaxValue)]
    public required long ExpectedVersion { get; init; }

    [Required]
    [StringLength(200, MinimumLength = 1)]
    public required string Title { get; init; }

    [StringLength(3600)]
    public string? Details { get; init; }

    public DateTimeOffset? DueAt { get; init; }

    [MaxLength(12)]
    public string[] Tags { get; init; } = [];

    [StringLength(512)]
    public string? RecurrenceRule { get; init; }

    [Required]
    [StringLength(128, MinimumLength = 8)]
    public required string IdempotencyKey { get; init; }
}

[JsonConverter(typeof(JsonStringEnumConverter<TaskStatusDto>))]
public enum TaskStatusDto
{
    Open,
    Completed,
    WaitingFor,
}

[JsonConverter(typeof(JsonStringEnumConverter<TaskHorizonDto>))]
public enum TaskHorizonDto
{
    Inbox,
    Today,
    Upcoming,
    WaitingFor,
    Completed,
}

public sealed record TaskDto(
    Guid Id,
    long Version,
    string Title,
    string? Details,
    DateTimeOffset? DueAt,
    TaskStatusDto Status,
    string SourceKind,
    string SourceReference,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt,
    IReadOnlyList<string> Tags,
    string? RecurrenceRule,
    TaskHorizonDto Horizon);

public sealed record ProposalPolicyDto(
    string Purpose,
    string RequiredCapability,
    bool ConfirmationRequired,
    string Explanation);

public sealed record TaskProposalDto(
    Guid Id,
    long Version,
    string State,
    string Operation,
    string ResourceReference,
    string BeforeCanonical,
    string AfterCanonical,
    string PayloadDigest,
    string SourceKind,
    string SourceReference,
    DateTimeOffset ExpiresAt,
    ProposalPolicyDto Policy);

public sealed record ManualSkillProposalRequest(
    IReadOnlyDictionary<string, JsonElement> Arguments);

public sealed record ManualSkillProposalResponse(
    TaskProposalDto Proposal,
    JsonElement Review);

public sealed record AssistantTaskResponse(
    TaskProposalDto? Proposal,
    string? Message,
    string? ErrorCode);

public sealed record AssistantTaskStreamDto(
    string? ContentDelta,
    TaskProposalDto? Proposal,
    bool IsFinal,
    string? ErrorCode);

public sealed record LocalImportResponse(
    IReadOnlyList<TaskProposalDto> Proposals,
    string Message);

public sealed record AssistantProviderDto(
    string Provider,
    string Model,
    string Selection,
    bool Ready,
    string Disclosure);

public sealed record AssistantAuditDrainRequest
{
    [Range(1, 1000)]
    public int MaximumEntries { get; init; } = 1000;
}

public sealed record AssistantAuditEntryDto(
    Guid AuditId,
    Guid SessionId,
    Guid? RequestId,
    string Event,
    string? RequestMode,
    string? Status,
    long? InputUnits,
    long? OutputUnits,
    int? ToolCount,
    DateTimeOffset OccurredAt);

public sealed record ProposalOutcomeDto(
    string Outcome,
    TaskDto? Task,
    TaskProposalDto? Proposal);

public sealed record TaskMutationOutcomeDto(
    string Outcome,
    TaskDto? Task);

public sealed record TaskExportDto(
    string SchemaVersion,
    DateTimeOffset CreatedAtUtc,
    IReadOnlyList<TaskDto> Tasks,
    IReadOnlyList<string> Exclusions);

public sealed record ApiErrorDto(string Code, string Message);

public sealed record AntiforgeryTokenDto(string Token);
