namespace Andreja.AppHost.OpenLoops;

public sealed class InMemoryCircuitDelegationReplayStore
    : ICircuitDelegationReplayStore
{
    private readonly object sync = new();
    private readonly Dictionary<Guid, DateTimeOffset> consumedNonces = [];
    private readonly PriorityQueue<Guid, DateTimeOffset> expirations = new();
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
            var effectiveNow = now > latestObservedNow ? now : latestObservedNow;
            if (expiresAt <= effectiveNow)
            {
                return CircuitDelegationReplayClaimResult.Unavailable;
            }

            latestObservedNow = effectiveNow;
            while (expirations.TryPeek(out var expiredNonce, out var expires)
                   && expires <= effectiveNow)
            {
                expirations.Dequeue();
                if (consumedNonces.TryGetValue(expiredNonce, out var retained)
                    && retained == expires)
                {
                    consumedNonces.Remove(expiredNonce);
                }
            }

            if (!consumedNonces.TryAdd(nonce, expiresAt))
            {
                return CircuitDelegationReplayClaimResult.Replayed;
            }

            expirations.Enqueue(nonce, expiresAt);
            return CircuitDelegationReplayClaimResult.Acquired;
        }
    }
}
