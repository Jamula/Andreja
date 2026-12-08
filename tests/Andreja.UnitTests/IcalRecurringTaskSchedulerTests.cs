using Andreja.Adapters.OpenLoops;
using Andreja.Platform.Contracts.OpenLoops;

namespace Andreja.UnitTests;

[TestClass]
public sealed class IcalRecurringTaskSchedulerTests
{
    private readonly IcalRecurringTaskScheduler scheduler = new();

    [TestMethod]
    public void CountIsAnchoredToSeriesStartAndExhausts()
    {
        var series = new RecurringTaskSchedule(
            "FREQ=MONTHLY;COUNT=2",
            new DateTimeOffset(2026, 8, 24, 4, 30, 0, TimeSpan.Zero));

        var second = scheduler.PlanNextOccurrence(
            series,
            series.SeriesStartAt);
        var exhausted = scheduler.PlanNextOccurrence(
            series,
            second!.NextDueAt);

        Assert.IsNotNull(second);
        Assert.AreEqual(
            new DateTimeOffset(2026, 9, 24, 4, 30, 0, TimeSpan.Zero),
            second.NextDueAt);
        Assert.AreSame(series, second.Schedule);
        Assert.IsNull(exhausted);
    }

    [TestMethod]
    public void SourceTimezoneIsUsedAcrossDaylightSavingTransition()
    {
        var series = new RecurringTaskSchedule(
            "FREQ=WEEKLY;COUNT=2",
            new DateTimeOffset(2026, 3, 1, 17, 0, 0, TimeSpan.Zero),
            "America/Los_Angeles");

        var next = scheduler.PlanNextOccurrence(
            series,
            series.SeriesStartAt);

        Assert.IsNotNull(next);
        Assert.AreEqual(
            new DateTimeOffset(2026, 3, 8, 16, 0, 0, TimeSpan.Zero),
            next.NextDueAt);
        Assert.AreEqual(TimeSpan.Zero, next.NextDueAt.Offset);
    }

    [TestMethod]
    public void ValidationRejectsInvalidRulesAndTimezones()
    {
        var invalidRule = new RecurringTaskSchedule(
            "FREQ=NEVER",
            DateTimeOffset.UtcNow);
        var invalidZone = new RecurringTaskSchedule(
            "FREQ=DAILY;COUNT=2",
            DateTimeOffset.UtcNow,
            "Not/A_Real_Zone");
        var missingCount = new RecurringTaskSchedule(
            "FREQ=DAILY",
            DateTimeOffset.UtcNow);
        var oversizedCount = new RecurringTaskSchedule(
            "FREQ=DAILY;COUNT=5001",
            DateTimeOffset.UtcNow);

        Assert.ThrowsExactly<ArgumentException>(
            () => scheduler.ValidateRecurrence(invalidRule));
        Assert.ThrowsExactly<ArgumentException>(
            () => scheduler.ValidateRecurrence(invalidZone));
        Assert.ThrowsExactly<ArgumentException>(
            () => scheduler.ValidateRecurrence(missingCount));
        Assert.ThrowsExactly<ArgumentException>(
            () => scheduler.ValidateRecurrence(oversizedCount));
    }

    [TestMethod]
    public void ValidationRejectsGeneratedAmbiguousAndSkippedLocalTimes()
    {
        var ambiguous = new RecurringTaskSchedule(
            "FREQ=DAILY;COUNT=2",
            new DateTimeOffset(2026, 10, 31, 8, 30, 0, TimeSpan.Zero),
            "America/Los_Angeles");
        var skipped = new RecurringTaskSchedule(
            "FREQ=DAILY;COUNT=2",
            new DateTimeOffset(2026, 3, 7, 10, 30, 0, TimeSpan.Zero),
            "America/Los_Angeles");

        Assert.ThrowsExactly<ArgumentException>(
            () => scheduler.ValidateRecurrence(
                ambiguous,
                CancellationToken.None));
        Assert.ThrowsExactly<ArgumentException>(
            () => scheduler.ValidateRecurrence(
                skipped,
                CancellationToken.None));
    }

    [TestMethod]
    [DataRow("HOURLY")]
    [DataRow("MINUTELY")]
    [DataRow("SECONDLY")]
    public void SubdailyRecurrencesMayChangeTimeOfDay(string frequency)
    {
        var series = new RecurringTaskSchedule(
            $"FREQ={frequency};COUNT=2",
            new DateTimeOffset(2026, 3, 1, 17, 30, 0, TimeSpan.Zero),
            "America/Los_Angeles");

        scheduler.ValidateRecurrence(series);
        var next = scheduler.PlanNextOccurrence(
            series,
            series.SeriesStartAt);

        Assert.IsNotNull(next);
    }
}
