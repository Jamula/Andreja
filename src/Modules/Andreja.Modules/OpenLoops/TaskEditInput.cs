namespace Andreja.Modules.OpenLoops;

public sealed record TaskEditInput(
    string Title,
    string? Details,
    DateTimeOffset? DueAt,
    IReadOnlyList<string>? Tags,
    string? RecurrenceRule,
    TaskRecurrenceSnapshot? Recurrence = null);
