namespace Andreja.Adapters.Assistant.OpenAiCompatible;

internal sealed class AssistantUsageReservation : IDisposable
{
    public static AssistantUsageReservation Unmetered { get; } = new();
    private AssistantUsageBudget? budget;
    private readonly long reservedUnits;
    private long consumedUnits;
    private bool requestStarted;
    private bool committed;

    private AssistantUsageReservation()
    {
    }

    public AssistantUsageReservation(AssistantUsageBudget budget, long reservedUnits)
    {
        this.budget = budget;
        this.reservedUnits = reservedUnits;
    }

    public void Commit(long units)
    {
        committed = true;
        consumedUnits = units;
    }

    public void MarkRequestStarted()
    {
        requestStarted = true;
    }

    public void Dispose()
    {
        var chargedUnits = committed
            ? consumedUnits
            : requestStarted
                ? reservedUnits
                : 0;
        Interlocked.Exchange(ref budget, null)?.Complete(reservedUnits, chargedUnits);
    }
}
