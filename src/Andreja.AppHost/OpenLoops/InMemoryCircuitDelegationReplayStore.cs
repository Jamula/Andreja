using System.Collections.Concurrent;

namespace Andreja.AppHost.OpenLoops;

public sealed class InMemoryCircuitDelegationReplayStore
    : ICircuitDelegationReplayStore
{
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> consumedNonces = [];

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

        foreach (var consumed in consumedNonces.Where(entry => entry.Value <= now))
        {
            consumedNonces.TryRemove(consumed.Key, out _);
        }

        return consumedNonces.TryAdd(nonce, expiresAt)
            ? CircuitDelegationReplayClaimResult.Acquired
            : CircuitDelegationReplayClaimResult.Replayed;
    }
}
