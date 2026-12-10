namespace Andreja.Platform.Contracts.OpenLoops;

public interface IRecurringTaskScheduler
{
    DateTimeOffset? GetNextOccurrence(
        string recurrenceRule,
        DateTimeOffset dueAt,
        CancellationToken cancellationToken = default);

    RecurringTaskPlan? PlanNextOccurrence(
        RecurringTaskSchedule schedule,
        DateTimeOffset completedDueAt,
        CancellationToken cancellationToken = default) =>
        GetNextOccurrence(
            schedule.RecurrenceRule,
            completedDueAt,
            cancellationToken) is { } nextDueAt
            ? new(nextDueAt, schedule)
            : null;

    void ValidateRecurrence(
        RecurringTaskSchedule schedule,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentException.ThrowIfNullOrWhiteSpace(schedule.RecurrenceRule);
        _ = GetNextOccurrence(
            schedule.RecurrenceRule,
            schedule.SeriesStartAt,
            cancellationToken);
    }
}

public sealed record RecurringTaskSchedule(
    string RecurrenceRule,
    DateTimeOffset SeriesStartAt,
    string? TimeZoneId = null);

public sealed record RecurringTaskPlan(
    DateTimeOffset NextDueAt,
    RecurringTaskSchedule Schedule);
