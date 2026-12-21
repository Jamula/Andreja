namespace Andreja.Adapters.PostgreSql;

internal interface IProposalCreationFaultInjector
{
    ValueTask OnCheckpointAsync(
        ProposalCreationCheckpoint checkpoint,
        CancellationToken cancellationToken);
}
