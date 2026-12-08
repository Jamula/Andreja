using Andreja.Platform.Contracts.OpenLoops;
using Ical.Net;
using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;
using Ical.Net.Evaluation;
using NodaTime;

namespace Andreja.Adapters.OpenLoops;

public sealed class IcalRecurringTaskScheduler : IRecurringTaskScheduler
{
    private const int MaximumOccurrenceCount = 5000;

    public DateTimeOffset? GetNextOccurrence(
        string recurrenceRule,
        DateTimeOffset dueAt,
        CancellationToken cancellationToken = default) =>
        PlanNextOccurrence(
            new(recurrenceRule, dueAt),
            dueAt,
            cancellationToken)?.NextDueAt;

    public RecurringTaskPlan? PlanNextOccurrence(
        RecurringTaskSchedule schedule,
        DateTimeOffset completedDueAt,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        cancellationToken.ThrowIfCancellationRequested();
        var rule = ParseRecurrenceRule(schedule.RecurrenceRule);
        var zone = ResolveTimeZone(schedule.TimeZoneId);
        var start = ToCalendarDateTime(schedule.SeriesStartAt, zone);
        var after = ToCalendarDateTime(
            completedDueAt.ToUniversalTime().AddTicks(1),
            zone);

        var calendarEvent = new CalendarEvent
        {
            DtStart = start,
            RecurrenceRule = rule,
        };
        var options = new EvaluationOptions
        {
            MaxUnmatchedIncrementsLimit = 5000,
        };
        var completedUtc = completedDueAt.ToUniversalTime().UtcDateTime;
        var expectedLocalTimeTicks = zone is null
            ? (long?)null
            : Instant.FromDateTimeOffset(schedule.SeriesStartAt)
                .InZone(zone)
                .LocalDateTime
                .TimeOfDay
                .TickOfDay;
        var preservesSourceWallTime =
            zone is not null
            && rule.Frequency >= FrequencyType.Daily
            && rule.ByHour.Count == 0
            && rule.ByMinute.Count == 0
            && rule.BySecond.Count == 0;
        foreach (var occurrence in calendarEvent.GetOccurrences(after, options))
        {
            if (preservesSourceWallTime
                && occurrence.Period.StartTime.Value.TimeOfDay.Ticks
                    != expectedLocalTimeTicks)
            {
                throw new ArgumentException(
                    "The recurrence produces a nonexistent or shifted local time.");
            }

            var candidate = ConvertOccurrence(
                occurrence.Period.StartTime,
                zone);
            if (candidate.UtcDateTime > completedUtc)
            {
                return new(candidate, schedule);
            }
        }

        return null;
    }

    public void ValidateRecurrence(
        RecurringTaskSchedule schedule,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        cancellationToken.ThrowIfCancellationRequested();
        var rule = ParseRecurrenceRule(schedule.RecurrenceRule);
        var zone = ResolveTimeZone(schedule.TimeZoneId);
        var start = ToCalendarDateTime(schedule.SeriesStartAt, zone);
        if (zone is null || zone.Id == "UTC")
        {
            return;
        }

        var calendarEvent = new CalendarEvent
        {
            DtStart = start,
            RecurrenceRule = rule,
        };
        var expectedLocalTimeTicks = zone is null
            ? (long?)null
            : Instant.FromDateTimeOffset(schedule.SeriesStartAt)
                .InZone(zone)
                .LocalDateTime
                .TimeOfDay
                .TickOfDay;
        var preservesSourceWallTime =
            zone is not null
            && rule.Frequency >= FrequencyType.Daily
            && rule.ByHour.Count == 0
            && rule.ByMinute.Count == 0
            && rule.BySecond.Count == 0;
        foreach (var occurrence in calendarEvent.GetOccurrences(
            start,
            new() { MaxUnmatchedIncrementsLimit = MaximumOccurrenceCount }))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (preservesSourceWallTime
                && occurrence.Period.StartTime.Value.TimeOfDay.Ticks
                    != expectedLocalTimeTicks)
            {
                throw new ArgumentException(
                    "The recurrence produces a nonexistent or shifted local time; "
                    + "choose a different start time or timezone.",
                    nameof(schedule));
            }

            try
            {
                _ = ConvertOccurrence(occurrence.Period.StartTime, zone);
            }
            catch (ArgumentException exception)
            {
                throw new ArgumentException(
                    "The recurrence produces an ambiguous or nonexistent local time; "
                    + "choose a different start time or timezone.",
                    nameof(schedule),
                    exception);
            }
        }
    }

    internal static RecurrencePattern ParseRecurrenceRule(string recurrenceRule)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(recurrenceRule);
        if (recurrenceRule.Trim().Length > 512)
        {
            throw new ArgumentOutOfRangeException(
                nameof(recurrenceRule),
                "The recurrence rule cannot exceed 512 characters.");
        }

        try
        {
            var parsed = new RecurrencePattern(recurrenceRule.Trim());
            if (parsed.Count is null
                || parsed.Count <= 0
                || parsed.Count > MaximumOccurrenceCount
                || parsed.Until is not null)
            {
                throw new ArgumentException(
                    $"Recurring tasks require a COUNT from 1 to {MaximumOccurrenceCount} "
                    + "and do not support UNTIL.");
            }

            return parsed;
        }
        catch (Exception exception) when (
            exception is ArgumentException or FormatException)
        {
            throw new ArgumentException(
                "The task recurrence rule is not a valid RFC 5545 RRULE.",
                nameof(recurrenceRule),
                exception);
        }
    }

    private static DateTimeZone? ResolveTimeZone(string? timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId))
        {
            return null;
        }

        return DateTimeZoneProviders.Tzdb.GetZoneOrNull(timeZoneId.Trim())
            ?? throw new ArgumentException(
                "The task recurrence timezone must be a known IANA timezone.",
                nameof(timeZoneId));
    }

    private static CalDateTime ToCalendarDateTime(
        DateTimeOffset instant,
        DateTimeZone? zone)
    {
        var utc = instant.ToUniversalTime();
        if (zone is null)
        {
            return new(utc.UtcDateTime, true);
        }

        var local = Instant.FromDateTimeOffset(utc).InZone(zone).LocalDateTime;
        return new(local.ToDateTimeUnspecified(), zone.Id);
    }

    private static DateTimeOffset ConvertOccurrence(
        CalDateTime occurrence,
        DateTimeZone? zone)
    {
        if (zone is null)
        {
            return new(occurrence.AsUtc, TimeSpan.Zero);
        }

        try
        {
            return zone.AtStrictly(
                    LocalDateTime.FromDateTime(occurrence.Value))
                .ToDateTimeOffset()
                .ToUniversalTime();
        }
        catch (Exception exception) when (
            exception is SkippedTimeException or AmbiguousTimeException)
        {
            throw new ArgumentException(
                "The recurrence produces an ambiguous or nonexistent local time.",
                exception);
        }
    }
}
