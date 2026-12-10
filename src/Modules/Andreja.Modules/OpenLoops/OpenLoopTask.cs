using Andreja.Modules.Identity;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Andreja.Modules.OpenLoops;

public sealed class OpenLoopTask
{
    public const int MaximumEncodedDetailsLength = 40000;
    private const string LegacyMetadataPrefix = "[andreja-task:";
    private const string MetadataPrefix = "[andreja-task.v2:";
    private const string MetadataFormat = "andreja-task.v2";
    private static readonly JsonSerializerOptions MetadataJson =
        new(JsonSerializerDefaults.Web);
    private const long CanonicalTimestampResolutionTicks = TimeSpan.TicksPerMicrosecond;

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
        Details = NormalizeOptional(
            details,
            nameof(details),
            MaximumEncodedDetailsLength);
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

    public IReadOnlyList<string> Tags => ReadMetadata(Details).Tags;

    public string? DisplayDetails => ReadVisibleDetails(Details);

    public string? RecurrenceRule => ReadMetadata(Details).RecurrenceRule;

    public TaskRecurrenceSnapshot? Recurrence => ReadMetadata(Details).Recurrence;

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
        if (Status == OpenLoopTaskStatus.Completed)
        {
            throw new InvalidOperationException("A completed task must be reopened before editing.");
        }

        var canonicalInput = CanonicalizeEditInput(input);
        var title = NormalizeRequired(canonicalInput.Title, nameof(input.Title), 200);
        var details = EncodeDetails(
            canonicalInput.Details,
            canonicalInput.Tags,
            canonicalInput.RecurrenceRule,
            canonicalInput.Recurrence);

        Title = title;
        Details = details;
        DueAt = canonicalInput.DueAt;
        Version++;
    }

    public OpenLoopTaskHorizon GetHorizon(
        DateTimeOffset now,
        TimeZoneInfo? timeZone = null)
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

        var selectedTimeZone = timeZone ?? TimeZoneInfo.Utc;
        return TimeZoneInfo.ConvertTime(DueAt.Value, selectedTimeZone).Date
                <= TimeZoneInfo.ConvertTime(now, selectedTimeZone).Date
            ? OpenLoopTaskHorizon.Today
            : OpenLoopTaskHorizon.Upcoming;
    }

    public static string? EncodeDetails(
        string? details,
        IReadOnlyList<string>? tags,
        string? recurrenceRule,
        TaskRecurrenceSnapshot? recurrence = null)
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

        if (normalizedDetails is null
            && normalizedTags.Length == 0
            && normalizedRecurrence is null
            && recurrence is null)
        {
            return null;
        }

        var metadata = Convert.ToBase64String(
            Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
                new TaskMetadataEnvelope(
                    MetadataFormat,
                    normalizedDetails,
                    normalizedTags,
                    normalizedRecurrence,
                    recurrence),
                MetadataJson)));
        var encoded = $"{MetadataPrefix}{metadata}]";
        return encoded.Length <= MaximumEncodedDetailsLength
            ? encoded
            : throw new ArgumentOutOfRangeException(
                nameof(details),
                "Task details and metadata exceed the maximum length.");
    }

    public static TaskEditInput CanonicalizeEditInput(TaskEditInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return new(
            NormalizeRequired(input.Title, nameof(input.Title), 200),
            NormalizeOptional(input.Details, nameof(input.Details), 3600),
            input.DueAt is { } dueAt ? CanonicalizeTimestamp(dueAt) : null,
            NormalizeTags(input.Tags),
            NormalizeRecurrenceRule(input.RecurrenceRule),
            input.Recurrence);
    }

    public static string GetEditPayloadDigest(TaskEditInput input)
    {
        var canonical = CanonicalizeEditInput(input);
        return Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(
                JsonSerializer.Serialize(canonical, MetadataJson))));
    }

    public static string GetCreatePayloadDigest(OpenLoopTask task)
    {
        ArgumentNullException.ThrowIfNull(task);
        var payload = new TaskCreatePayload(
            task.Id,
            task.Title,
            task.Details,
            task.DueAt,
            task.SourceKind,
            task.SourceReference);
        return Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(
                JsonSerializer.Serialize(payload, MetadataJson))));
    }

    public static string GetCompletionIntent(Guid taskId, long expectedVersion) =>
        $"complete:{taskId:D}:{expectedVersion}";

    public static TaskSuccessorIdentity? GetNextSuccessorIdentity(OpenLoopTask task)
    {
        ArgumentNullException.ThrowIfNull(task);
        if (string.IsNullOrWhiteSpace(task.RecurrenceRule))
        {
            return null;
        }

        var seriesId = task.Recurrence?.SeriesId
            ?? StableGuid(
                $"series:{task.TenantId.Value:D}:{task.Id:D}:"
                + $"{task.RecurrenceRule.Trim()}:"
                + $"{task.DueAt?.UtcTicks.ToString(System.Globalization.CultureInfo.InvariantCulture)}")
                .ToString("D");
        var occurrenceNumber = (task.Recurrence?.OccurrenceNumber ?? 1) + 1;
        var occurrenceId = $"{seriesId}:{occurrenceNumber}";
        return new(
            StableGuid($"occurrence:{occurrenceId}"),
            $"recurrence:{occurrenceId}");
    }

    public static bool IsUnchangedSuccessor(
        OpenLoopTask source,
        OpenLoopTask successor,
        TaskSuccessorIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(successor);
        ArgumentNullException.ThrowIfNull(identity);
        return successor.Id == identity.TaskId
            && successor.TenantId == source.TenantId
            && successor.OwnerPrincipalId == source.OwnerPrincipalId
            && successor.Version == GetSuccessorVersion(source)
            && successor.Status == OpenLoopTaskStatus.Open
            && string.Equals(
                successor.SourceKind,
                "recurrence",
                StringComparison.Ordinal)
            && string.Equals(
                successor.SourceReference,
                identity.SourceReference,
                StringComparison.Ordinal);
    }

    public static long GetSuccessorVersion(OpenLoopTask completedSource)
    {
        ArgumentNullException.ThrowIfNull(completedSource);
        return completedSource.Version == 2 ? 1 : completedSource.Version;
    }

    public static bool HasSameCreationContent(OpenLoopTask left, OpenLoopTask right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return left.Id == right.Id
            && left.TenantId == right.TenantId
            && left.OwnerPrincipalId == right.OwnerPrincipalId
            && string.Equals(left.Title, right.Title, StringComparison.Ordinal)
            && string.Equals(left.Details, right.Details, StringComparison.Ordinal)
            && left.DueAt == right.DueAt
            && string.Equals(left.SourceKind, right.SourceKind, StringComparison.Ordinal)
            && string.Equals(
                left.SourceReference,
                right.SourceReference,
                StringComparison.Ordinal);
    }

    public static string? GetVisibleDetails(string? encodedDetails) =>
        ReadVisibleDetails(encodedDetails);

    public OpenLoopTaskSnapshot Snapshot() =>
        new(
            Id,
            Version,
            TenantId,
            OwnerPrincipalId,
            Title,
            Details,
            DueAt,
            Status,
            SourceKind,
            SourceReference,
            CreatedAt,
            CompletedAt);

    public static OpenLoopTask FromSnapshot(OpenLoopTaskSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var task = new OpenLoopTask(
            snapshot.Id,
            snapshot.TenantId,
            snapshot.OwnerPrincipalId,
            snapshot.Title,
            snapshot.Details,
            snapshot.DueAt,
            snapshot.SourceKind,
            snapshot.SourceReference,
            snapshot.CreatedAt)
        {
            Version = snapshot.Version,
            Status = snapshot.Status,
            CompletedAt = snapshot.CompletedAt,
        };
        return task;
    }

    private static TaskMetadata ReadMetadata(string? details)
    {
        if (string.IsNullOrWhiteSpace(details))
        {
            return TaskMetadata.Empty;
        }

        var marker = details.Trim();
        if (TryReadEnvelope(marker, out var envelope))
        {
            return envelope;
        }

        var finalLine = details.Split('\n').Last().Trim();
        if (!finalLine.StartsWith(
                LegacyMetadataPrefix,
                StringComparison.Ordinal)
            || !finalLine.EndsWith(']'))
        {
            return new([], null, null, details, false);
        }

        try
        {
            var bytes = Convert.FromBase64String(
                finalLine[LegacyMetadataPrefix.Length..^1]);
            using var document = JsonDocument.Parse(bytes);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !TryReadTags(root, out var tags)
                || !TryReadNullableString(root, "recurrenceRule", out var recurrenceRule))
            {
                return new([], null, null, details, false);
            }

            var markerIndex = details.LastIndexOf('\n');
            var visible = markerIndex < 0 ? null : details[..markerIndex].TrimEnd();
            return new(tags, recurrenceRule, null, visible, true);
        }
        catch (Exception exception) when (
            exception is FormatException
                or JsonException
                or DecoderFallbackException
                or InvalidOperationException)
        {
            return new([], null, null, details, false);
        }
    }

    private static bool TryReadEnvelope(
        string details,
        out TaskMetadata metadata)
    {
        metadata = TaskMetadata.Empty;
        if (!details.StartsWith(MetadataPrefix, StringComparison.Ordinal)
            || !details.EndsWith(']'))
        {
            return false;
        }

        try
        {
            var bytes = Convert.FromBase64String(
                details[MetadataPrefix.Length..^1]);
            using var document = JsonDocument.Parse(bytes);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("format", out var format)
                || format.ValueKind != JsonValueKind.String
                || !string.Equals(
                    format.GetString(),
                    MetadataFormat,
                    StringComparison.Ordinal)
                || !TryReadNullableString(root, "details", out var visibleDetails)
                || !TryReadTags(root, out var tags)
                || !TryReadNullableString(
                    root,
                    "recurrenceRule",
                    out var recurrenceRule)
                || !TryReadRecurrence(root, out var recurrence))
            {
                return false;
            }

            metadata = new(
                tags,
                recurrenceRule,
                recurrence,
                visibleDetails,
                true);
            return true;
        }
        catch (Exception exception) when (
            exception is FormatException
                or JsonException
                or DecoderFallbackException
                or InvalidOperationException)
        {
            return false;
        }
    }

    private static string? ReadVisibleDetails(string? details) =>
        ReadMetadata(details).VisibleDetails;

    private static bool TryReadTags(
        JsonElement root,
        out IReadOnlyList<string> tags)
    {
        tags = [];
        if (!root.TryGetProperty("tags", out var tagsElement)
            || tagsElement.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        var values = new List<string>();
        foreach (var element in tagsElement.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.String
                || element.GetString() is not { } value)
            {
                return false;
            }

            values.Add(value);
        }

        tags = values.ToArray();
        return true;
    }

    private static bool TryReadNullableString(
        JsonElement root,
        string propertyName,
        out string? value)
    {
        value = null;
        if (!root.TryGetProperty(propertyName, out var element))
        {
            return propertyName is "recurrenceRule" or "details";
        }

        if (element.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (element.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = element.GetString();
        return true;
    }

    private static bool TryReadRecurrence(
        JsonElement root,
        out TaskRecurrenceSnapshot? recurrence)
    {
        recurrence = null;
        if (!root.TryGetProperty("recurrence", out var element)
            || element.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        try
        {
            recurrence = element.Deserialize<TaskRecurrenceSnapshot>(MetadataJson);
            return recurrence is not null;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static string[] NormalizeTags(IEnumerable<string>? tags)
    {
        if (tags is null)
        {
            return [];
        }

        var values = tags.ToArray();
        if (values.Length > 12)
        {
            throw new ArgumentOutOfRangeException(
                nameof(tags),
                "At most 12 tags can be stored on a task.");
        }

        return values
            .Select(tag =>
            {
                if (tag is null)
                {
                    throw new ArgumentException("Tags cannot be null.", nameof(tags));
                }

                var normalized = tag.Trim().TrimStart('#').ToLowerInvariant();
                if (normalized.Length is < 1 or > 32)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(tags),
                        "Tags must contain between 1 and 32 characters.");
                }

                return normalized;
            })
            .Distinct(StringComparer.Ordinal)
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

    private static string? NormalizeRecurrenceRule(string? recurrenceRule)
    {
        if (string.IsNullOrWhiteSpace(recurrenceRule))
        {
            return null;
        }

        var normalized = recurrenceRule.Trim();
        return normalized.Length > 512
            ? throw new ArgumentOutOfRangeException(
                nameof(recurrenceRule),
                "Recurrence metadata cannot exceed 512 characters.")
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

    private static DateTimeOffset CanonicalizeTimestamp(DateTimeOffset value)
    {
        var utc = value.ToUniversalTime();
        return new(
            utc.Ticks - (utc.Ticks % CanonicalTimestampResolutionTicks),
            TimeSpan.Zero);
    }

    private static Guid StableGuid(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return new(bytes[..16]);
    }

    private sealed record TaskMetadataEnvelope(
        string Format,
        string? Details,
        IReadOnlyList<string> Tags,
        string? RecurrenceRule,
        TaskRecurrenceSnapshot? Recurrence);

    private sealed record TaskMetadata(
        IReadOnlyList<string> Tags,
        string? RecurrenceRule,
        TaskRecurrenceSnapshot? Recurrence,
        string? VisibleDetails,
        bool IsEnvelope)
    {
        public static TaskMetadata Empty { get; } = new([], null, null, null, false);
    }
}

public sealed record TaskRecurrenceSnapshot(
    string SeriesId,
    DateTimeOffset OriginalDtStart,
    string TimeZoneId,
    string RecurrenceRule,
    string? OccurrenceId,
    int? OccurrenceNumber);

public sealed record TaskSuccessorIdentity(
    Guid TaskId,
    string SourceReference);

public sealed record OpenLoopTaskSnapshot(
    Guid Id,
    long Version,
    TenantId TenantId,
    PrincipalId OwnerPrincipalId,
    string Title,
    string? Details,
    DateTimeOffset? DueAt,
    OpenLoopTaskStatus Status,
    string SourceKind,
    string SourceReference,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt);

public sealed record TaskCreatePayload(
    Guid Id,
    string Title,
    string? Details,
    DateTimeOffset? DueAt,
    string SourceKind,
    string SourceReference);
