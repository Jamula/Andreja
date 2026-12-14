using Andreja.Modules.Identity;
using Andreja.Modules.OpenLoops;
using Andreja.Platform.Contracts.Proposals;
using Microsoft.EntityFrameworkCore;

namespace Andreja.Adapters.PostgreSql;

public sealed class PostgreSqlOpenLoopsTaskStore : IOpenLoopsTaskStore
{
    private readonly AndrejaIdentityDbContext database;
    private readonly ITenantPrincipalContextAccessor contextAccessor;
    private readonly IOpenLoopsTaskDeletionFaultInjector? deletionFaultInjector;

    public PostgreSqlOpenLoopsTaskStore(
        AndrejaIdentityDbContext database,
        ITenantPrincipalContextAccessor contextAccessor)
        : this(database, contextAccessor, null)
    {
    }

    internal PostgreSqlOpenLoopsTaskStore(
        AndrejaIdentityDbContext database,
        ITenantPrincipalContextAccessor contextAccessor,
        IOpenLoopsTaskDeletionFaultInjector? deletionFaultInjector)
    {
        this.database = database;
        this.contextAccessor = contextAccessor;
        this.deletionFaultInjector = deletionFaultInjector;
    }

    public async Task<IReadOnlyList<OpenLoopTask>> ListAsync(
        TenantPrincipalContext context,
        CancellationToken cancellationToken = default)
    {
        EnsureCurrentContext(context);
        return await database.OpenLoopTasks
            .Where(task => task.OwnerPrincipalId == context.PrincipalId)
            .OrderBy(task => task.Status)
            .ThenBy(task => task.DueAt)
            .ThenBy(task => task.CreatedAt)
            .AsNoTracking()
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<TaskMutationResult> CreateAsync(
        TenantPrincipalContext context,
        OpenLoopTask task,
        Guid proposalId,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        EnsureCurrentContext(context);
        ArgumentNullException.ThrowIfNull(task);
        var intent =
            $"create:{proposalId:D}:{OpenLoopTask.GetCreatePayloadDigest(task)}";
        var replay = await FindReplayAsync(context, idempotencyKey, intent, cancellationToken)
            .ConfigureAwait(false);
        if (replay is not null)
        {
            return replay;
        }

        if (task.TenantId != context.TenantId
            || task.OwnerPrincipalId != context.PrincipalId)
        {
            return await SaveReceiptAsync(
                context,
                idempotencyKey,
                intent,
                TaskMutationOutcome.Denied,
                null,
                cancellationToken).ConfigureAwait(false);
        }

        var transaction = await database.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            database.OpenLoopTasks.Add(task);
            database.OpenLoopTaskAudits.Add(new(
                Guid.CreateVersion7(),
                context.TenantId,
                context.PrincipalId,
                task.Id,
                "create",
                "applied",
                task.SourceKind,
                task.SourceReference,
                task.CreatedAt));
            database.OpenLoopTaskReceipts.Add(new(
                context.TenantId,
                context.PrincipalId,
                idempotencyKey,
                intent,
                TaskMutationOutcome.Applied,
                task.Id,
                task.Version));
            try
            {
                await database.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return new(TaskMutationOutcome.Applied, task);
            }
            catch (DbUpdateException)
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                database.ChangeTracker.Clear();
                var concurrent = await FindReplayAsync(
                    context,
                    idempotencyKey,
                    intent,
                    cancellationToken).ConfigureAwait(false);
                return concurrent ?? new(TaskMutationOutcome.Conflict, null);
            }
        }
    }

    public Task<TaskMutationResult> CompleteAsync(
        TenantPrincipalContext context,
        Guid taskId,
        long expectedVersion,
        string idempotencyKey,
        DateTimeOffset occurredAt,
        CancellationToken cancellationToken = default) =>
        CompleteWithSuccessorAsync(
            context,
            taskId,
            expectedVersion,
            idempotencyKey,
            occurredAt,
            null,
            cancellationToken);

    public Task<TaskMutationResult?> GetCompletionReplayAsync(
        TenantPrincipalContext context,
        Guid taskId,
        long expectedVersion,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        EnsureCurrentContext(context);
        return FindReplayAsync(
            context,
            idempotencyKey,
            OpenLoopTask.GetCompletionIntent(taskId, expectedVersion),
            cancellationToken);
    }

    public Task<TaskMutationResult> CompleteWithSuccessorAsync(
        TenantPrincipalContext context,
        Guid taskId,
        long expectedVersion,
        string idempotencyKey,
        DateTimeOffset occurredAt,
        OpenLoopTask? successor,
        CancellationToken cancellationToken = default) =>
        MutateAsync(
            context,
            taskId,
            expectedVersion,
            idempotencyKey,
            occurredAt,
            "complete",
            task => task.Complete(occurredAt),
            false,
            task => task.Status is OpenLoopTaskStatus.Open
                or OpenLoopTaskStatus.WaitingFor,
            cancellationToken,
            successor);

    public Task<TaskMutationResult> UpdateAsync(
        TenantPrincipalContext context,
        Guid taskId,
        long expectedVersion,
        TaskEditInput input,
        string idempotencyKey,
        DateTimeOffset occurredAt,
        CancellationToken cancellationToken = default) =>
        MutateAsync(
            context,
            taskId,
            expectedVersion,
            idempotencyKey,
            occurredAt,
            "update",
            task => task.Update(input),
            false,
            task => task.Status != OpenLoopTaskStatus.Completed,
            cancellationToken,
            intentSuffix: OpenLoopTask.GetEditPayloadDigest(input));

    public Task<TaskMutationResult> ReopenAsync(
        TenantPrincipalContext context,
        Guid taskId,
        long expectedVersion,
        string idempotencyKey,
        DateTimeOffset occurredAt,
        CancellationToken cancellationToken = default) =>
        MutateAsync(
            context,
            taskId,
            expectedVersion,
            idempotencyKey,
            occurredAt,
            "reopen",
            task => task.Reopen(),
            false,
            task => task.Status != OpenLoopTaskStatus.Open,
            cancellationToken,
            reverseRecurringSuccessor: true);

    public Task<TaskMutationResult> WaitAsync(
        TenantPrincipalContext context,
        Guid taskId,
        long expectedVersion,
        string idempotencyKey,
        DateTimeOffset occurredAt,
        CancellationToken cancellationToken = default) =>
        MutateAsync(
            context,
            taskId,
            expectedVersion,
            idempotencyKey,
            occurredAt,
            "wait",
            task => task.WaitFor(),
            false,
            task => task.Status == OpenLoopTaskStatus.Open,
            cancellationToken);

    public Task<TaskMutationResult> DeleteAsync(
        TenantPrincipalContext context,
        Guid taskId,
        long expectedVersion,
        string idempotencyKey,
        DateTimeOffset occurredAt,
        CancellationToken cancellationToken = default) =>
        MutateAsync(
            context,
            taskId,
            expectedVersion,
            idempotencyKey,
            occurredAt,
            "delete",
            _ => { },
            true,
            _ => true,
            cancellationToken);

    private async Task<TaskMutationResult> MutateAsync(
        TenantPrincipalContext context,
        Guid taskId,
        long expectedVersion,
        string idempotencyKey,
        DateTimeOffset occurredAt,
        string operation,
        Action<OpenLoopTask> mutation,
        bool delete,
        Func<OpenLoopTask, bool> isApplicable,
        CancellationToken cancellationToken,
        OpenLoopTask? successor = null,
        string? intentSuffix = null,
        bool reverseRecurringSuccessor = false)
    {
        EnsureCurrentContext(context);
        var intent = operation == "complete"
            ? OpenLoopTask.GetCompletionIntent(taskId, expectedVersion)
            : $"{operation}:{taskId:D}:{expectedVersion}"
                + (intentSuffix is null ? string.Empty : $":{intentSuffix}");
        var replay = await FindReplayAsync(context, idempotencyKey, intent, cancellationToken)
            .ConfigureAwait(false);
        if (replay is not null)
        {
            return replay;
        }

        var task = await database.OpenLoopTasks.SingleOrDefaultAsync(
            candidate => candidate.Id == taskId,
            cancellationToken).ConfigureAwait(false);
        if (task is null)
        {
            return await SaveReceiptAsync(
                context,
                idempotencyKey,
                intent,
                TaskMutationOutcome.NotFound,
                null,
                cancellationToken).ConfigureAwait(false);
        }

        if (task.OwnerPrincipalId != context.PrincipalId)
        {
            return await SaveReceiptAsync(
                context,
                idempotencyKey,
                intent,
                TaskMutationOutcome.Denied,
                null,
                cancellationToken).ConfigureAwait(false);
        }

        if (task.Version != expectedVersion || !isApplicable(task))
        {
            return await SaveReceiptAsync(
                context,
                idempotencyKey,
                intent,
                TaskMutationOutcome.Conflict,
                task,
                cancellationToken).ConfigureAwait(false);
        }

        if (successor is not null
            && (successor.TenantId != context.TenantId
                || successor.OwnerPrincipalId != context.PrincipalId))
        {
            return await SaveReceiptAsync(
                context,
                idempotencyKey,
                intent,
                TaskMutationOutcome.Denied,
                null,
                cancellationToken).ConfigureAwait(false);
        }

        var addSuccessor = false;
        OpenLoopTask? successorToRemove = null;
        if (successor is not null)
        {
            var existing = await database.OpenLoopTasks
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    candidate => candidate.Id == successor.Id,
                    cancellationToken)
                .ConfigureAwait(false);
            if (existing is not null
                && !OpenLoopTask.HasSameCreationContent(existing, successor))
            {
                return await SaveReceiptAsync(
                    context,
                    idempotencyKey,
                    intent,
                    TaskMutationOutcome.Conflict,
                    task,
                    cancellationToken).ConfigureAwait(false);
            }

            addSuccessor = existing is null;
        }

        if (reverseRecurringSuccessor
            && task.Status == OpenLoopTaskStatus.Completed
            && OpenLoopTask.GetNextSuccessorIdentity(task) is { } successorIdentity)
        {
            successorToRemove = await database.OpenLoopTasks
                .SingleOrDefaultAsync(
                    candidate => candidate.Id == successorIdentity.TaskId,
                    cancellationToken)
                .ConfigureAwait(false);
            if (successorToRemove is not null
                && !OpenLoopTask.IsUnchangedSuccessor(
                    task,
                    successorToRemove,
                    successorIdentity))
            {
                return await SaveReceiptAsync(
                    context,
                    idempotencyKey,
                    intent,
                    TaskMutationOutcome.Conflict,
                    task,
                    cancellationToken).ConfigureAwait(false);
            }
        }

        var transaction = await database.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            mutation(task);
            if (successor is not null && addSuccessor)
            {
                successor = OpenLoopTask.FromSnapshot(
                    successor.Snapshot() with
                    {
                        Version = OpenLoopTask.GetSuccessorVersion(task),
                    });
                database.OpenLoopTasks.Add(successor);
                database.OpenLoopTaskAudits.Add(new(
                    Guid.CreateVersion7(),
                    context.TenantId,
                    context.PrincipalId,
                    successor.Id,
                    "create",
                    "applied",
                    successor.SourceKind,
                    successor.SourceReference,
                    successor.CreatedAt));
            }
            if (successorToRemove is not null)
            {
                await DetachTaskReceiptsAsync(
                    successorToRemove.Id,
                    cancellationToken).ConfigureAwait(false);
                database.OpenLoopTasks.Remove(successorToRemove);
                database.OpenLoopTaskAudits.Add(new(
                    Guid.CreateVersion7(),
                    context.TenantId,
                    context.PrincipalId,
                    successorToRemove.Id,
                    "delete",
                    "applied",
                    "undo",
                    context.PrincipalId.Value.ToString("D"),
                    occurredAt));
            }
            database.OpenLoopTaskAudits.Add(new(
                Guid.CreateVersion7(),
                context.TenantId,
                context.PrincipalId,
                task.Id,
                operation,
                "applied",
                "user",
                context.PrincipalId.Value.ToString("D"),
                occurredAt));
            database.OpenLoopTaskReceipts.Add(new(
                context.TenantId,
                context.PrincipalId,
                idempotencyKey,
                intent,
                TaskMutationOutcome.Applied,
                delete ? null : task.Id,
                delete ? null : task.Version));
            if (delete)
            {
                await DetachTaskReceiptsAsync(task.Id, cancellationToken)
                    .ConfigureAwait(false);
                var proposals = await database.Proposals
                    .Where(proposal => proposal.ActiveTaskId == task.Id)
                    .ToArrayAsync(cancellationToken)
                    .ConfigureAwait(false);
                foreach (var proposal in proposals)
                {
                    proposal.DetachTask();
                    if (proposal.TenantId == context.TenantId
                        && proposal.ActorId == context.PrincipalId
                        && proposal.Operation == "open-loops.create-task"
                        && proposal.State == ProposalState.Confirmed)
                    {
                        proposal.RedactTaskContent();
                    }
                    proposal.RedactTaskContent();
                }

                var proposalReceipts = await database.ProposalReceipts
                    .Where(receipt => receipt.TaskId == task.Id)
                    .ToArrayAsync(cancellationToken)
                    .ConfigureAwait(false);
                foreach (var receipt in proposalReceipts)
                {
                    receipt.DetachTask();
                }

                database.OpenLoopTasks.Remove(task);
            }

            try
            {
                if (delete && deletionFaultInjector is not null)
                {
                    await deletionFaultInjector.OnCheckpointAsync(
                        OpenLoopsTaskDeletionCheckpoint.BeforeCommit,
                        cancellationToken).ConfigureAwait(false);
                }

                await database.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                if (delete && deletionFaultInjector is not null)
                {
                    await deletionFaultInjector.OnCheckpointAsync(
                        OpenLoopsTaskDeletionCheckpoint.AfterCommit,
                        cancellationToken).ConfigureAwait(false);
                }

                return new(TaskMutationOutcome.Applied, task);
            }
            catch (DbUpdateConcurrencyException)
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                database.ChangeTracker.Clear();
                return new(TaskMutationOutcome.Conflict, null);
            }
            catch (DbUpdateException)
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                database.ChangeTracker.Clear();
                var concurrent = await FindReplayAsync(
                    context,
                    idempotencyKey,
                    intent,
                    cancellationToken).ConfigureAwait(false);
                return concurrent ?? new(TaskMutationOutcome.Conflict, null);
            }
        }
    }

    private async Task DetachTaskReceiptsAsync(
        Guid taskId,
        CancellationToken cancellationToken)
    {
        var receipts = await database.OpenLoopTaskReceipts
            .Where(receipt => receipt.TaskId == taskId)
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);
        foreach (var receipt in receipts)
        {
            receipt.DetachTask();
        }
    }

    private async Task<TaskMutationResult?> FindReplayAsync(
        TenantPrincipalContext context,
        string idempotencyKey,
        string intent,
        CancellationToken cancellationToken)
    {
        ValidateIdempotencyKey(idempotencyKey);
        var receipt = await database.OpenLoopTaskReceipts
            .AsNoTracking()
            .SingleOrDefaultAsync(
                candidate =>
                    candidate.ActorId == context.PrincipalId
                    && candidate.IdempotencyKey == idempotencyKey,
                cancellationToken)
            .ConfigureAwait(false);
        if (receipt is null)
        {
            return null;
        }

        OpenLoopTask? task = null;
        if (receipt.TaskId.HasValue)
        {
            task = await database.OpenLoopTasks
                .AsNoTracking()
                .SingleOrDefaultAsync(candidate => candidate.Id == receipt.TaskId, cancellationToken)
                .ConfigureAwait(false);
        }

        if (!string.Equals(receipt.Intent, intent, StringComparison.Ordinal))
        {
            return new(TaskMutationOutcome.Conflict, task);
        }

        return new(
            receipt.Outcome == TaskMutationOutcome.Applied
                ? TaskMutationOutcome.IdempotentReplay
                : receipt.Outcome,
            task);
    }

    private async Task<TaskMutationResult> SaveReceiptAsync(
        TenantPrincipalContext context,
        string idempotencyKey,
        string intent,
        TaskMutationOutcome outcome,
        OpenLoopTask? task,
        CancellationToken cancellationToken)
    {
        database.OpenLoopTaskReceipts.Add(new(
            context.TenantId,
            context.PrincipalId,
            idempotencyKey,
            intent,
            outcome,
            task?.Id,
            task?.Version));
        try
        {
            await database.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return new(outcome, task);
        }
        catch (DbUpdateException)
        {
            database.ChangeTracker.Clear();
            return await FindReplayAsync(context, idempotencyKey, intent, cancellationToken)
                    .ConfigureAwait(false)
                ?? new(TaskMutationOutcome.Conflict, null);
        }
    }

    private void EnsureCurrentContext(TenantPrincipalContext supplied)
    {
        OpenLoopsPolicy.Require(supplied);
        var current = TenantPrincipalContext.Require(contextAccessor);
        if (current != supplied)
        {
            throw new IdentityAccessDeniedException(
                "The supplied task context does not match the resolved request context.");
        }
    }

    private static void ValidateIdempotencyKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length is < 8 or > 128)
        {
            throw new ArgumentException(
                "An idempotency key between 8 and 128 characters is required.",
                nameof(key));
        }
    }
}
