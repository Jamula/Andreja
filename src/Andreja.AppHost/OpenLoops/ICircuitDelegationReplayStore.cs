namespace Andreja.AppHost.OpenLoops;

public enum CircuitDelegationReplayClaimResult
{
    Acquired,
    Replayed,
    Unavailable,
}

public interface ICircuitDelegationReplayStore
{
    // The claim must be atomic across every token-service instance sharing the store.
    CircuitDelegationReplayClaimResult TryClaim(
        Guid nonce,
        DateTimeOffset issuedAt,
        DateTimeOffset expiresAt,
        DateTimeOffset now);
}
