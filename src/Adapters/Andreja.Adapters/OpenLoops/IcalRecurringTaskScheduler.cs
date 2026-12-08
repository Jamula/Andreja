using Andreja.Platform.Contracts.OpenLoops;
using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;
using Ical.Net.Evaluation;

namespace Andreja.Adapters.OpenLoops;

public sealed class IcalRecurringTaskScheduler : IRecurringTaskScheduler
{
    public DateTimeOffset? GetNextOccurrence(
        string recurrenceRule,
        DateTimeOffset dueAt,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(recurrenceRule);
        cancellationToken.ThrowIfCancellationRequested();

        RecurrencePattern rule;
        try
        {
            rule = new(recurrenceRule.Trim());
        }
        catch (Exception exception) when (
            exception is ArgumentException or FormatException)
        {
            throw new ArgumentException(
                "The task recurrence rule is not a valid RFC 5545 RRULE.",
                nameof(recurrenceRule),
                exception);
        }

        var utcDue = dueAt.ToUniversalTime();
        if (rule.Count is null && rule.Until is null)
        {
            rule.Until = new(utcDue.UtcDateTime.AddYears(10), true);
        }

        var calendarEvent = new CalendarEvent
        {
            DtStart = new(utcDue.UtcDateTime, true),
            RecurrenceRule = rule,
        };
        var afterDue = new CalDateTime(utcDue.UtcDateTime.AddTicks(1), true);
        var options = new EvaluationOptions
        {
            MaxUnmatchedIncrementsLimit = 5000,
        };
        var next = calendarEvent
            .GetOccurrences(afterDue, options)
            .Select(occurrence => occurrence.Period.StartTime.AsUtc)
            .FirstOrDefault(candidate => candidate > utcDue.UtcDateTime);
        return next == default
            ? null
            : new(next, TimeSpan.Zero);
    }
}
