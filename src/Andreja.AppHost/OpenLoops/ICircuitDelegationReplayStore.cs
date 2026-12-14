namespace Andreja.AppHost.OpenLoops;

public enum CircuitDelegationReplayClaimResult
{
    Acquired,
    Replayed,
    Unavailable,
}

public interface ICircuitDelegationReplayStore
{
    /// <summary>
    /// Atomically claims a nonce for every token-service instance sharing the store.
    /// Implementations must translate operational backend failures to
    /// <see cref="CircuitDelegationReplayClaimResult.Unavailable"/>; programming
    /// errors may propagate.
    /// </summary>
    CircuitDelegationReplayClaimResult TryClaim(
        Guid nonce,
        DateTimeOffset issuedAt,
        DateTimeOffset expiresAt,
        DateTimeOffset now);
}
