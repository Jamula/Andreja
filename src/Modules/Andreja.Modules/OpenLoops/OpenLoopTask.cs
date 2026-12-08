using Andreja.Modules.Identity;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text;
using System.Text.Json;

namespace Andreja.Modules.OpenLoops;

public sealed class OpenLoopTask
{
    private const string MetadataPrefix = "[andreja-task:";
    private static readonly JsonSerializerOptions MetadataJson =
        new(JsonSerializerDefaults.Web);

    private OpenLoopTask()
    {
    }

    public OpenLoopTask(
        Guid id,
        TenantId tenantId,
        PrincipalId ownerPrincipalId,
        string title,
        string? details,
        DateTimeOffset? dueAt,
        string sourceKind,
        string sourceReference,
        DateTimeOffset createdAt)
    {
        if (id == Guid.Empty
            || tenantId.Value == Guid.Empty
            || ownerPrincipalId.Value == Guid.Empty)
        {
            throw new ArgumentException("Task, tenant, and owner IDs are required.");
        }

        Id = id;
        TenantId = tenantId;
        OwnerPrincipalId = ownerPrincipalId;
        Title = NormalizeRequired(title, nameof(title), 200);
        Details = NormalizeOptional(details, nameof(details), 4000);
        DueAt = dueAt;
        SourceKind = NormalizeRequired(sourceKind, nameof(sourceKind), 32);
        SourceReference = NormalizeRequired(sourceReference, nameof(sourceReference), 200);
        CreatedAt = createdAt == default
            ? throw new ArgumentException("A creation time is required.", nameof(createdAt))
            : createdAt;
        Status = OpenLoopTaskStatus.Open;
        Version = 1;
    }

    public Guid Id { get; private set; }

    public long Version { get; private set; }

    public TenantId TenantId { get; private set; }

    public PrincipalId OwnerPrincipalId { get; private set; }

    public string Title { get; private set; } = string.Empty;

    public string? Details { get; private set; }

    public DateTimeOffset? DueAt { get; private set; }

    public OpenLoopTaskStatus Status { get; private set; }

    public string SourceKind { get; private set; } = string.Empty;

    public string SourceReference { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    [NotMapped]
    public IReadOnlyList<string> Tags => ReadMetadata(Details).Tags;

    [NotMapped]
    public string? DisplayDetails => ReadVisibleDetails(Details);

    [NotMapped]
    public string? RecurrenceRule => ReadMetadata(Details).RecurrenceRule;

    public void Complete(DateTimeOffset occurredAt)
    {
        if (Status is not (OpenLoopTaskStatus.Open or OpenLoopTaskStatus.WaitingFor))
        {
            throw new InvalidOperationException(
                "Only an open or waiting task can be completed.");
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(occurredAt, CreatedAt);

        Status = OpenLoopTaskStatus.Completed;
        CompletedAt = occurredAt;
        Version++;
    }

    public void Reopen()
    {
        if (Status == OpenLoopTaskStatus.Open)
        {
            throw new InvalidOperationException("Only a completed or waiting task can be reopened.");
        }

        Status = OpenLoopTaskStatus.Open;
        CompletedAt = null;
        Version++;
    }

    public void WaitFor()
    {
        if (Status != OpenLoopTaskStatus.Open)
        {
            throw new InvalidOperationException("Only an open task can move to waiting for.");
        }

        Status = OpenLoopTaskStatus.WaitingFor;
        CompletedAt = null;
        Version++;
    }

    public void Update(TaskEditInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (Status == OpenLoopTaskStatus.Completed)
        {
            throw new InvalidOperationException("A completed task must be reopened before editing.");
        }

        Title = NormalizeRequired(input.Title, nameof(input.Title), 200);
        Details = EncodeDetails(
            input.Details,
            input.Tags,
            input.RecurrenceRule);
        DueAt = input.DueAt;
        Version++;
    }

    public OpenLoopTaskHorizon GetHorizon(DateTimeOffset now)
    {
        if (Status == OpenLoopTaskStatus.Completed)
        {
            return OpenLoopTaskHorizon.Completed;
        }

        if (Status == OpenLoopTaskStatus.WaitingFor)
        {
            return OpenLoopTaskHorizon.WaitingFor;
        }

        if (DueAt is null)
        {
            return OpenLoopTaskHorizon.Inbox;
        }

        return DueAt.Value.ToUniversalTime().Date <= now.ToUniversalTime().Date
            ? OpenLoopTaskHorizon.Today
            : OpenLoopTaskHorizon.Upcoming;
    }

    public static string? EncodeDetails(
        string? details,
        IReadOnlyList<string>? tags,
        string? recurrenceRule)
    {
        var normalizedDetails = NormalizeOptional(details, nameof(details), 3600);
        var normalizedTags = NormalizeTags(tags);
        var normalizedRecurrence = string.IsNullOrWhiteSpace(recurrenceRule)
            ? null
            : recurrenceRule.Trim();
        if (normalizedRecurrence is not null
            && normalizedRecurrence.Length > 512)
        {
            throw new ArgumentOutOfRangeException(
                nameof(recurrenceRule),
                "Recurrence metadata cannot exceed 512 characters.");
        }

        if (normalizedTags.Length == 0 && normalizedRecurrence is null)
        {
            return normalizedDetails;
        }

        var metadata = Convert.ToBase64String(
            Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
                new TaskMetadata(normalizedTags, normalizedRecurrence),
                MetadataJson)));
        var encoded = string.IsNullOrEmpty(normalizedDetails)
            ? $"{MetadataPrefix}{metadata}]"
            : $"{normalizedDetails}\n{MetadataPrefix}{metadata}]";
        return encoded.Length <= 4000
            ? encoded
            : throw new ArgumentOutOfRangeException(
                nameof(details),
                "Task details and metadata exceed the maximum length.");
    }

    private static TaskMetadata ReadMetadata(string? details)
    {
        if (string.IsNullOrWhiteSpace(details))
        {
            return TaskMetadata.Empty;
        }

        var finalLine = details.Split('\n').Last().Trim();
        if (!finalLine.StartsWith(MetadataPrefix, StringComparison.Ordinal)
            || !finalLine.EndsWith(']'))
        {
            return TaskMetadata.Empty;
        }

        try
        {
            var bytes = Convert.FromBase64String(finalLine[MetadataPrefix.Length..^1]);
            using var document = JsonDocument.Parse(bytes);
            var root = document.RootElement;
            var tags = root.TryGetProperty("tags", out var tagsElement)
                ? tagsElement.EnumerateArray()
                    .Select(element => element.GetString())
                    .OfType<string>()
                    .ToArray()
                : [];
            var recurrenceRule = root.TryGetProperty(
                    "recurrenceRule",
                    out var recurrenceElement)
                && recurrenceElement.ValueKind == JsonValueKind.String
                    ? recurrenceElement.GetString()
                    : null;
            return new(tags, recurrenceRule);
        }
        catch (Exception exception) when (
            exception is FormatException or JsonException or DecoderFallbackException)
        {
            return TaskMetadata.Empty;
        }
    }

    private static string? ReadVisibleDetails(string? details)
    {
        var metadata = ReadMetadata(details);
        if (metadata.Tags.Count == 0 && metadata.RecurrenceRule is null)
        {
            return details;
        }

        var markerIndex = details!.LastIndexOf('\n');
        return markerIndex < 0 ? null : details[..markerIndex].TrimEnd();
    }

    private static string[] NormalizeTags(IEnumerable<string>? tags)
    {
        if (tags is null)
        {
            return [];
        }

        return tags
            .Where(tag => !string.IsNullOrWhiteSpace(tag))
            .Select(tag => tag.Trim().TrimStart('#').ToLowerInvariant())
            .Where(tag => tag.Length is >= 1 and <= 32
                && tag.All(character =>
                    char.IsAsciiLetterOrDigit(character)
                    || character is '-' or '_'))
            .Distinct(StringComparer.Ordinal)
            .Take(12)
            .ToArray();
    }

    private static string NormalizeRequired(string value, string name, int maximumLength)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, name);
        var normalized = value.Trim();
        return normalized.Length > maximumLength
            ? throw new ArgumentOutOfRangeException(name, $"Maximum length is {maximumLength}.")
            : normalized;
    }

    private static string? NormalizeOptional(string? value, string name, int maximumLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var normalized = value.Trim();
        return normalized.Length > maximumLength
            ? throw new ArgumentOutOfRangeException(name, $"Maximum length is {maximumLength}.")
            : normalized;
    }

    private sealed record TaskMetadata(
        IReadOnlyList<string> Tags,
        string? RecurrenceRule)
    {
        public static TaskMetadata Empty { get; } = new([], null);
    }
}
