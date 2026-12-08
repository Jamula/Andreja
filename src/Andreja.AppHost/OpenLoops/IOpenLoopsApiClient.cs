using Andreja.Api.Contracts.OpenLoops;

namespace Andreja.AppHost.OpenLoops;

public interface IOpenLoopsApiClient
{
    Task<IReadOnlyList<TaskDto>> ListAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TaskDto>> ListAsync(
        string timeZoneId,
        CancellationToken cancellationToken = default) =>
        ListAsync(cancellationToken);

    Task<AssistantProviderDto> GetProviderAsync(CancellationToken cancellationToken = default);

    Task<AssistantTaskResponse> ProposeAsync(
        string message,
        CancellationToken cancellationToken = default);

    Task<AssistantTaskResponse> ProposeAsync(
        string message,
        IReadOnlyList<AssistantTurnDto> history,
        CancellationToken cancellationToken = default) =>
        ProposeAsync(message, cancellationToken);

    async IAsyncEnumerable<AssistantTaskStreamDto> ProposeStreamingAsync(
        string message,
        IReadOnlyList<AssistantTurnDto> history,
        [System.Runtime.CompilerServices.EnumeratorCancellation]
        CancellationToken cancellationToken = default)
    {
        var response = await ProposeAsync(
            message,
            history,
            cancellationToken).ConfigureAwait(false);
        yield return new(
            response.Message,
            response.Proposal,
            true,
            response.ErrorCode);
    }

    Task<LocalImportResponse> ImportLocalAsync(
        string fileName,
        string contentType,
        ReadOnlyMemory<byte> content,
        CancellationToken cancellationToken = default);

    Task<ProposalOutcomeDto> ConfirmAsync(
        Guid proposalId,
        long expectedVersion,
        string idempotencyKey,
        CancellationToken cancellationToken = default);

    Task<TaskMutationOutcomeDto> CompleteAsync(
        Guid taskId,
        long expectedVersion,
        string idempotencyKey,
        CancellationToken cancellationToken = default);

    Task<TaskMutationOutcomeDto> CreateManualAsync(
        ManualTaskRequest request,
        CancellationToken cancellationToken = default);

    Task<TaskMutationOutcomeDto> UpdateAsync(
        Guid taskId,
        UpdateTaskRequest request,
        CancellationToken cancellationToken = default);

    Task<TaskMutationOutcomeDto> ReopenAsync(
        Guid taskId,
        long expectedVersion,
        string idempotencyKey,
        CancellationToken cancellationToken = default);

    Task<TaskMutationOutcomeDto> WaitAsync(
        Guid taskId,
        long expectedVersion,
        string idempotencyKey,
        CancellationToken cancellationToken = default);

    Task<TaskMutationOutcomeDto> DeleteAsync(
        Guid taskId,
        long expectedVersion,
        string idempotencyKey,
        CancellationToken cancellationToken = default);

    Task<TaskExportDto> ExportAsync(CancellationToken cancellationToken = default);
}
