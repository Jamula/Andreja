namespace Andreja.AppHost.OpenLoops;

public sealed class InMemoryCircuitDelegationReplayStore
    : ICircuitDelegationReplayStore
{
    private readonly object sync = new();
    private readonly Dictionary<Guid, DateTimeOffset> consumedNonces = [];
    private DateTimeOffset latestObservedNow = DateTimeOffset.MinValue;

    public CircuitDelegationReplayClaimResult TryClaim(
        Guid nonce,
        DateTimeOffset issuedAt,
        DateTimeOffset expiresAt,
        DateTimeOffset now)
    {
        if (nonce == Guid.Empty || issuedAt >= expiresAt || expiresAt <= now)
        {
            return CircuitDelegationReplayClaimResult.Unavailable;
        }

        lock (sync)
        {
            if (now < latestObservedNow)
            {
                return CircuitDelegationReplayClaimResult.Unavailable;
            }

            latestObservedNow = now;
            foreach (var expired in consumedNonces
                         .Where(entry => entry.Value <= now)
                         .Select(entry => entry.Key)
                         .ToArray())
            {
                consumedNonces.Remove(expired);
            }

            return consumedNonces.TryAdd(nonce, expiresAt)
                ? CircuitDelegationReplayClaimResult.Acquired
                : CircuitDelegationReplayClaimResult.Replayed;
        }
    }
}
