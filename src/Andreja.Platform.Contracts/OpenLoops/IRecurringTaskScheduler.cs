namespace Andreja.Platform.Contracts.OpenLoops;

public interface IRecurringTaskScheduler
{
    DateTimeOffset? GetNextOccurrence(
        string recurrenceRule,
        DateTimeOffset dueAt,
        CancellationToken cancellationToken = default);
}
