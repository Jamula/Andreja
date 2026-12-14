namespace Andreja.Adapters.PostgreSql;

internal interface IOpenLoopsTaskDeletionFaultInjector
{
    ValueTask OnCheckpointAsync(
        OpenLoopsTaskDeletionCheckpoint checkpoint,
        CancellationToken cancellationToken);
}
