using Andreja.Modules.Identity;

namespace Andreja.Modules.OpenLoops;

public sealed class InMemoryOpenLoopsTaskStore : IOpenLoopsTaskStore
{
    private readonly object gate = new();
    private readonly Dictionary<Guid, OpenLoopTask> tasks = [];
    private readonly Dictionary<(Guid TenantId, Guid PrincipalId, string Key), Receipt> receipts = [];

    public IReadOnlyList<TaskAuditEntry> AuditEntries
    {
        get
        {
            lock (gate)
            {
                return auditEntries.ToArray();
            }
        }
    }

    private readonly List<TaskAuditEntry> auditEntries = [];

    public Task<IReadOnlyList<OpenLoopTask>> ListAsync(
        TenantPrincipalContext context,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateContext(context);
        lock (gate)
        {
            IReadOnlyList<OpenLoopTask> result = tasks.Values
                .Where(task =>
                    task.TenantId == context.TenantId
                    && task.OwnerPrincipalId == context.PrincipalId)
                .OrderBy(task => task.Status)
                .ThenBy(task => task.DueAt)
                .ThenBy(task => task.CreatedAt)
                .ToArray();
            return Task.FromResult(result);
        }
    }

    public Task<TaskMutationResult> CreateAsync(
        TenantPrincipalContext context,
        OpenLoopTask task,
        Guid proposalId,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateContext(context);
        ArgumentNullException.ThrowIfNull(task);
        lock (gate)
        {
            var intent =
                $"create:{proposalId:D}:{OpenLoopTask.GetCreatePayloadDigest(task)}";
            if (Replay(context, idempotencyKey, intent, out var replay))
            {
                return Task.FromResult(replay);
            }

            if (task.TenantId != context.TenantId
                || task.OwnerPrincipalId != context.PrincipalId)
            {
                return Task.FromResult(StoreReceipt(
                    context,
                    idempotencyKey,
                    intent,
                    new(TaskMutationOutcome.Denied, null)));
            }

            if (!tasks.TryAdd(task.Id, task))
            {
                return Task.FromResult(StoreReceipt(
                    context,
                    idempotencyKey,
                    intent,
                    new(TaskMutationOutcome.Conflict, null)));
            }

            return Task.FromResult(StoreAndAudit(
                context,
                idempotencyKey,
                intent,
                task,
                "create",
                task.SourceKind,
                task.SourceReference,
                task.CreatedAt));
        }
    }

    public Task<TaskMutationResult> CompleteAsync(
        TenantPrincipalContext context,
        Guid taskId,
        long expectedVersion,
        string idempotencyKey,
        DateTimeOffset occurredAt,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateContext(context);
        return MutateAsync(
            context,
            taskId,
            expectedVersion,
            idempotencyKey,
            occurredAt,
            "complete",
            task => task.Complete(occurredAt),
            task => task.Status is OpenLoopTaskStatus.Open
                or OpenLoopTaskStatus.WaitingFor);
    }

    public Task<TaskMutationResult?> GetCompletionReplayAsync(
        TenantPrincipalContext context,
        Guid taskId,
        long expectedVersion,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateContext(context);
        lock (gate)
        {
            return Replay(
                context,
                idempotencyKey,
                OpenLoopTask.GetCompletionIntent(taskId, expectedVersion),
                out var replay)
                ? Task.FromResult<TaskMutationResult?>(replay)
                : Task.FromResult<TaskMutationResult?>(null);
        }
    }

    public Task<TaskMutationResult> CompleteWithSuccessorAsync(
        TenantPrincipalContext context,
        Guid taskId,
        long expectedVersion,
        string idempotencyKey,
        DateTimeOffset occurredAt,
        OpenLoopTask? successor,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateContext(context);
        lock (gate)
        {
            var intent = OpenLoopTask.GetCompletionIntent(taskId, expectedVersion);
            if (Replay(context, idempotencyKey, intent, out var replay))
            {
                return Task.FromResult(replay);
            }

            if (!tasks.TryGetValue(taskId, out var task)
                || task.TenantId != context.TenantId)
            {
                return Task.FromResult(StoreReceipt(
                    context,
                    idempotencyKey,
                    intent,
                    new(TaskMutationOutcome.NotFound, null)));
            }

            if (task.OwnerPrincipalId != context.PrincipalId)
            {
                return Task.FromResult(StoreReceipt(
                    context,
                    idempotencyKey,
                    intent,
                    new(TaskMutationOutcome.Denied, null)));
            }

            if (task.Version != expectedVersion
                || task.Status is not (
                    OpenLoopTaskStatus.Open
                    or OpenLoopTaskStatus.WaitingFor))
            {
                return Task.FromResult(StoreReceipt(
                    context,
                    idempotencyKey,
                    intent,
                    new(TaskMutationOutcome.Conflict, task)));
            }

            if (successor is not null
                && (successor.TenantId != context.TenantId
                    || successor.OwnerPrincipalId != context.PrincipalId))
            {
                return Task.FromResult(StoreReceipt(
                    context,
                    idempotencyKey,
                    intent,
                    new(TaskMutationOutcome.Denied, null)));
            }

            if (successor is not null
                && tasks.TryGetValue(successor.Id, out var existing)
                && !OpenLoopTask.HasSameCreationContent(existing, successor))
            {
                return Task.FromResult(StoreReceipt(
                    context,
                    idempotencyKey,
                    intent,
                    new(TaskMutationOutcome.Conflict, task)));
            }

            task.Complete(occurredAt);
            if (successor is not null
                && !tasks.ContainsKey(successor.Id))
            {
                successor = OpenLoopTask.FromSnapshot(
                    successor.Snapshot() with
                    {
                        Version = OpenLoopTask.GetSuccessorVersion(task),
                    });
                tasks.Add(successor.Id, successor);
                auditEntries.Add(new(
                    Guid.CreateVersion7(),
                    context.TenantId.Value,
                    context.PrincipalId.Value,
                    successor.Id,
                    "create",
                    "applied",
                    successor.SourceKind,
                    successor.SourceReference,
                    successor.CreatedAt));
            }

            return Task.FromResult(StoreAndAudit(
                context,
                idempotencyKey,
                intent,
                task,
                "complete",
                "user",
                context.PrincipalId.Value.ToString("D"),
                occurredAt));
        }
    }

    public Task<TaskMutationResult> UpdateAsync(
        TenantPrincipalContext context,
        Guid taskId,
        long expectedVersion,
        TaskEditInput input,
        string idempotencyKey,
        DateTimeOffset occurredAt,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(input);
        return MutateAsync(
            context,
            taskId,
            expectedVersion,
            idempotencyKey,
            occurredAt,
            "update",
            task => task.Update(input),
            task => task.Status != OpenLoopTaskStatus.Completed,
            OpenLoopTask.GetEditPayloadDigest(input));
    }

    public Task<TaskMutationResult> ReopenAsync(
        TenantPrincipalContext context,
        Guid taskId,
        long expectedVersion,
        string idempotencyKey,
        DateTimeOffset occurredAt,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateContext(context);
        lock (gate)
        {
            var intent = $"reopen:{taskId:D}:{expectedVersion}";
            if (Replay(context, idempotencyKey, intent, out var replay))
            {
                return Task.FromResult(replay);
            }

            if (!tasks.TryGetValue(taskId, out var task)
                || task.TenantId != context.TenantId)
            {
                return Task.FromResult(StoreReceipt(
                    context,
                    idempotencyKey,
                    intent,
                    new(TaskMutationOutcome.NotFound, null)));
            }

            if (task.OwnerPrincipalId != context.PrincipalId)
            {
                return Task.FromResult(StoreReceipt(
                    context,
                    idempotencyKey,
                    intent,
                    new(TaskMutationOutcome.Denied, null)));
            }

            if (task.Version != expectedVersion
                || task.Status == OpenLoopTaskStatus.Open)
            {
                return Task.FromResult(StoreReceipt(
                    context,
                    idempotencyKey,
                    intent,
                    new(TaskMutationOutcome.Conflict, task)));
            }

            OpenLoopTask? successor = null;
            if (task.Status == OpenLoopTaskStatus.Completed
                && OpenLoopTask.GetNextSuccessorIdentity(task) is { } identity
                && tasks.TryGetValue(identity.TaskId, out successor)
                && !OpenLoopTask.IsUnchangedSuccessor(task, successor, identity))
            {
                return Task.FromResult(StoreReceipt(
                    context,
                    idempotencyKey,
                    intent,
                    new(TaskMutationOutcome.Conflict, task)));
            }

            task.Reopen();
            if (successor is not null)
            {
                tasks.Remove(successor.Id);
                DetachTaskReceipts(successor.Id);
                auditEntries.Add(new(
                    Guid.CreateVersion7(),
                    context.TenantId.Value,
                    context.PrincipalId.Value,
                    successor.Id,
                    "delete",
                    "applied",
                    "undo",
                    context.PrincipalId.Value.ToString("D"),
                    occurredAt));
            }

            return Task.FromResult(StoreAndAudit(
                context,
                idempotencyKey,
                intent,
                task,
                "reopen",
                "user",
                context.PrincipalId.Value.ToString("D"),
                occurredAt));
        }
    }

    public Task<TaskMutationResult> WaitAsync(
        TenantPrincipalContext context,
        Guid taskId,
        long expectedVersion,
        string idempotencyKey,
        DateTimeOffset occurredAt,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return MutateAsync(
            context,
            taskId,
            expectedVersion,
            idempotencyKey,
            occurredAt,
            "wait",
            task => task.WaitFor(),
            task => task.Status == OpenLoopTaskStatus.Open);
    }

    public Task<TaskMutationResult> DeleteAsync(
        TenantPrincipalContext context,
        Guid taskId,
        long expectedVersion,
        string idempotencyKey,
        DateTimeOffset occurredAt,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateContext(context);
        lock (gate)
        {
            var intent = $"delete:{taskId:D}:{expectedVersion}";
            if (Replay(context, idempotencyKey, intent, out var replay))
            {
                return Task.FromResult(replay);
            }

            if (!tasks.TryGetValue(taskId, out var task)
                || task.TenantId != context.TenantId)
            {
                return Task.FromResult(StoreReceipt(
                    context,
                    idempotencyKey,
                    intent,
                    new(TaskMutationOutcome.NotFound, null)));
            }

            if (task.OwnerPrincipalId != context.PrincipalId)
            {
                return Task.FromResult(StoreReceipt(
                    context,
                    idempotencyKey,
                    intent,
                    new(TaskMutationOutcome.Denied, null)));
            }

            if (task.Version != expectedVersion)
            {
                return Task.FromResult(StoreReceipt(
                    context,
                    idempotencyKey,
                    intent,
                    new(TaskMutationOutcome.Conflict, task)));
            }

            tasks.Remove(taskId);
            DetachTaskReceipts(taskId);
            return Task.FromResult(StoreAndAudit(
                context,
                idempotencyKey,
                intent,
                task,
                "delete",
                "user",
                context.PrincipalId.Value.ToString("D"),
                occurredAt,
                retainTaskReference: false));
        }
    }

    private Task<TaskMutationResult> MutateAsync(
        TenantPrincipalContext context,
        Guid taskId,
        long expectedVersion,
        string idempotencyKey,
        DateTimeOffset occurredAt,
        string operation,
        Action<OpenLoopTask> mutation,
        Func<OpenLoopTask, bool> isApplicable,
        string? payloadDigest = null)
    {
        ValidateContext(context);
        lock (gate)
        {
            var intent = operation == "complete"
                ? OpenLoopTask.GetCompletionIntent(taskId, expectedVersion)
                : $"{operation}:{taskId:D}:{expectedVersion}"
                    + (payloadDigest is null ? string.Empty : $":{payloadDigest}");
            if (Replay(context, idempotencyKey, intent, out var replay))
            {
                return Task.FromResult(replay);
            }

            if (!tasks.TryGetValue(taskId, out var task)
                || task.TenantId != context.TenantId)
            {
                return Task.FromResult(StoreReceipt(
                    context,
                    idempotencyKey,
                    intent,
                    new(TaskMutationOutcome.NotFound, null)));
            }

            if (task.OwnerPrincipalId != context.PrincipalId)
            {
                return Task.FromResult(StoreReceipt(
                    context,
                    idempotencyKey,
                    intent,
                    new(TaskMutationOutcome.Denied, null)));
            }

            if (task.Version != expectedVersion || !isApplicable(task))
            {
                return Task.FromResult(StoreReceipt(
                    context,
                    idempotencyKey,
                    intent,
                    new(TaskMutationOutcome.Conflict, task)));
            }

            mutation(task);
            return Task.FromResult(StoreAndAudit(
                context,
                idempotencyKey,
                intent,
                task,
                operation,
                "user",
                context.PrincipalId.Value.ToString("D"),
                occurredAt));
        }
    }

    private bool Replay(
        TenantPrincipalContext context,
        string idempotencyKey,
        string intent,
        out TaskMutationResult result)
    {
        ValidateIdempotencyKey(idempotencyKey);
        if (!receipts.TryGetValue(
                (context.TenantId.Value, context.PrincipalId.Value, idempotencyKey),
                out var receipt))
        {
            result = null!;
            return false;
        }

        result = string.Equals(receipt.Intent, intent, StringComparison.Ordinal)
            ? receipt.Result.Outcome == TaskMutationOutcome.Applied
                ? receipt.Result with { Outcome = TaskMutationOutcome.IdempotentReplay }
                : receipt.Result
            : new(TaskMutationOutcome.Conflict, receipt.Result.Task);
        return true;
    }

    private TaskMutationResult StoreAndAudit(
        TenantPrincipalContext context,
        string idempotencyKey,
        string intent,
        OpenLoopTask task,
        string operation,
        string sourceKind,
        string sourceReference,
        DateTimeOffset occurredAt,
        bool retainTaskReference = true)
    {
        var applied = new TaskMutationResult(TaskMutationOutcome.Applied, task);
        var stored = StoreReceipt(
            context,
            idempotencyKey,
            intent,
            retainTaskReference
                ? applied
                : applied with { Task = null });
        auditEntries.Add(new(
            Guid.CreateVersion7(),
            context.TenantId.Value,
            context.PrincipalId.Value,
            task.Id,
            operation,
            "applied",
            sourceKind,
            sourceReference,
            occurredAt));
        return retainTaskReference ? stored : applied;
    }

    private TaskMutationResult StoreReceipt(
        TenantPrincipalContext context,
        string idempotencyKey,
        string intent,
        TaskMutationResult result)
    {
        receipts[
            (context.TenantId.Value, context.PrincipalId.Value, idempotencyKey)] =
            new(
                intent,
                result with
                {
                    Task = result.Task?.Snapshot() is { } snapshot
                        ? OpenLoopTask.FromSnapshot(snapshot)
                        : null,
                });
        return receipts[
            (context.TenantId.Value, context.PrincipalId.Value, idempotencyKey)].Result;
    }

    private void DetachTaskReceipts(Guid taskId)
    {
        var matching = receipts
            .Where(pair => pair.Value.Result.Task?.Id == taskId)
            .Select(pair => pair.Key)
            .ToArray();
        foreach (var key in matching)
        {
            var receipt = receipts[key];
            receipts[key] = receipt with
            {
                Result = receipt.Result with { Task = null },
            };
        }
    }

    private static void ValidateContext(TenantPrincipalContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.TenantId.Value == Guid.Empty
            || context.PrincipalId.Value == Guid.Empty
            || !string.Equals(context.Purpose, OpenLoopsPolicy.Purpose, StringComparison.Ordinal))
        {
            throw new IdentityAccessDeniedException("The task access context is not authorized.");
        }
    }

    private static void ValidateIdempotencyKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length is < 8 or > 128)
        {
            throw new ArgumentException("An idempotency key between 8 and 128 characters is required.", nameof(key));
        }
    }

    private sealed record Receipt(string Intent, TaskMutationResult Result);
}
