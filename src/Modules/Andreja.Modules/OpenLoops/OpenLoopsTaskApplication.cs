using Andreja.Modules.Identity;
using Andreja.Modules.Proposals;
using Andreja.Platform.Contracts.Observability;
using Andreja.Platform.Contracts.OpenLoops;
using Andreja.Platform.Contracts.Proposals;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Andreja.Modules.OpenLoops;

public sealed class OpenLoopsTaskApplication(
    IOpenLoopsTaskStore taskStore,
    IProposalStore proposalStore,
    TimeProvider timeProvider,
    IControlPlaneTelemetry? telemetry = null,
    ILocalOpenLoopsImportParser? importParser = null,
    IRecurringTaskScheduler? recurrenceScheduler = null)
{
    internal const int MaximumProposalCanonicalLength = 8192;

    private readonly IControlPlaneTelemetry telemetry =
        telemetry ?? NullControlPlaneTelemetry.Instance;
    private const long CanonicalTimestampResolutionTicks = TimeSpan.TicksPerMicrosecond;
    private static readonly JsonSerializerOptions CanonicalJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public async Task<Proposal> ProposeAsync(
        TenantPrincipalContext context,
        ProposedTaskInput input,
        string sourceReference,
        CancellationToken cancellationToken = default)
    {
        return await ProposeWithSourceAsync(
            context,
            input,
            sourceReference,
            "assistant",
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<Proposal> ProposeManualSkillAsync(
        TenantPrincipalContext context,
        ProposedTaskInput input,
        string skillId,
        string sourceReference,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(skillId);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceReference);
        var normalizedSkillId = skillId.Trim();
        return await ProposeWithSourceAsync(
            context,
            input,
            $"{normalizedSkillId}:{Guid.CreateVersion7():D}",
            "manual-skill",
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<Proposal>> ImportLocalAsync(
        TenantPrincipalContext context,
        LocalOpenLoopsImportRequest request,
        CancellationToken cancellationToken = default)
    {
        OpenLoopsPolicy.Require(context);
        if (importParser is null)
        {
            throw new InvalidOperationException(
                "Local Open Loops import parsing is not configured.");
        }

        var items = await importParser.ParseAsync(
            request,
            cancellationToken).ConfigureAwait(false);
        var prepared = new List<Proposal>(items.Count);
        try
        {
            foreach (var item in items)
            {
                prepared.Add(BuildProposal(
                    context,
                    new(
                        item.Title,
                        item.Details,
                        item.DueAt,
                        item.Tags,
                        item.RecurrenceRule),
                    item.SourceReference,
                    item.SourceKind,
                    cancellationToken,
                    item.Recurrence));
            }
        }
        catch (ArgumentException exception)
        {
            throw new InvalidDataException(
                "The local import contains an item that cannot be persisted.",
                exception);
        }

        var proposals = new List<Proposal>(prepared.Count);
        foreach (var proposal in prepared)
        {
            using var span = telemetry.StartOperation(
                "andreja.proposal.create",
                "open_loops");
            proposals.Add(await PersistProposalAsync(
                proposal,
                cancellationToken).ConfigureAwait(false));
        }

        return proposals;
    }

    private async Task<Proposal> ProposeWithSourceAsync(
        TenantPrincipalContext context,
        ProposedTaskInput input,
        string sourceReference,
        string sourceKind,
        CancellationToken cancellationToken,
        RecurringTaskSchedule? recurrence = null)
    {
        using var span = telemetry.StartOperation("andreja.proposal.create", "open_loops");
        var proposal = BuildProposal(
            context,
            input,
            sourceReference,
            sourceKind,
            cancellationToken,
            recurrence);
        return await PersistProposalAsync(
            proposal,
            cancellationToken).ConfigureAwait(false);
    }

    private Proposal BuildProposal(
        TenantPrincipalContext context,
        ProposedTaskInput input,
        string sourceReference,
        string sourceKind,
        CancellationToken cancellationToken,
        RecurringTaskSchedule? recurrence = null)
    {
        OpenLoopsPolicy.Require(context);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceReference);

        var now = CanonicalizeTimestamp(timeProvider.GetUtcNow());
        DateTimeOffset? dueAt = input.DueAt is DateTimeOffset suppliedDueAt
            ? CanonicalizeTimestamp(suppliedDueAt)
            : null;
        var taskId = Guid.CreateVersion7();
        var recurrenceSnapshot = CreateRecurrenceSnapshot(
            input.RecurrenceRule,
            dueAt,
            recurrence,
            context.TenantId,
            taskId);
        ValidateRecurrence(recurrenceSnapshot, dueAt, cancellationToken);
        var task = new OpenLoopTask(
            taskId,
            context.TenantId,
            context.PrincipalId,
            input.Title,
            OpenLoopTask.EncodeDetails(
                input.Details,
                input.Tags,
                input.RecurrenceRule,
                recurrenceSnapshot),
            dueAt,
            sourceKind,
            sourceReference,
            now);
        var payload = new ProposedTaskPayload(
            task.Id,
            task.Title,
            task.DisplayDetails,
            task.DueAt,
            task.SourceKind,
            task.SourceReference,
            task.CreatedAt,
            task.Tags,
            task.RecurrenceRule,
            task.Recurrence);
        var canonical = JsonSerializer.Serialize(payload, CanonicalJson);
        if (canonical.Length > MaximumProposalCanonicalLength)
        {
            throw new ArgumentException(
                "The canonical proposal payload exceeds the supported persistence limit.",
                nameof(input));
        }

        return new Proposal(
            Guid.CreateVersion7(),
            1,
            context.TenantId.Value,
            context.PrincipalId.Value,
            OpenLoopsPolicy.Purpose,
            new(sourceKind, sourceReference, context.PrincipalId.Value),
            new(
                "open-loops.create-task",
                $"tasks/{task.Id:D}",
                canonical,
                Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))),
            new("{}", canonical),
            now,
            now.AddMinutes(10),
            ProposalState.Pending);
    }

    private async Task<Proposal> PersistProposalAsync(
        Proposal proposal,
        CancellationToken cancellationToken)
    {
        if (!await proposalStore.TryCreateAsync(proposal, cancellationToken).ConfigureAwait(false))
        {
            telemetry.RecordProposalEvent("proposal_create_failed", "conflict");
            throw new ProposalPersistenceException("The proposal could not be created.");
        }

        telemetry.RecordProposalEvent("proposal_created", "pending");
        return proposal;
    }

    public async Task<Proposal?> GetProposalAsync(
        TenantPrincipalContext context,
        Guid proposalId,
        CancellationToken cancellationToken = default)
    {
        OpenLoopsPolicy.Require(context);
        var proposal = await proposalStore.GetAsync(
            context.TenantId.Value,
            proposalId,
            cancellationToken).ConfigureAwait(false);
        return proposal?.ActorId == context.PrincipalId.Value ? proposal : null;
    }

    public async Task<ProposalConfirmationResult> ConfirmAsync(
        TenantPrincipalContext context,
        Guid proposalId,
        long expectedVersion,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        OpenLoopsPolicy.Require(context);
        ValidateIdempotencyKey(idempotencyKey);
        using var span = telemetry.StartOperation("andreja.proposal.confirm", "open_loops");
        var occurredAt = timeProvider.GetUtcNow();

        if (proposalStore is IOpenLoopsProposalConfirmationStore atomicStore)
        {
            var atomicResult = await atomicStore.ConfirmAsync(
                context,
                proposalId,
                expectedVersion,
                idempotencyKey,
                occurredAt,
                cancellationToken).ConfigureAwait(false);
            RecordConfirmationTelemetry(atomicResult.Outcome);
            return atomicResult;
        }

        var transition = await proposalStore.TryTransitionAsync(
            new(
                proposalId,
                expectedVersion,
                context.TenantId.Value,
                context.PrincipalId.Value,
                ProposalAction.Confirm,
                idempotencyKey,
                occurredAt),
            cancellationToken).ConfigureAwait(false);

        if (transition.Outcome is not (
                ProposalTransitionOutcome.Applied
                or ProposalTransitionOutcome.IdempotentReplay)
            || transition.Proposal is null)
        {
            RecordConfirmationTelemetry(transition.Outcome);
            return new(transition.Outcome, null, transition.Proposal);
        }

        if (transition.Outcome == ProposalTransitionOutcome.IdempotentReplay
            && ProposalRedaction.IsRedacted(transition.Proposal))
        {
            RecordConfirmationTelemetry(transition.Outcome);
            return new(transition.Outcome, null, transition.Proposal);
        }

        var task = MaterializeTask(context, transition.Proposal);
        var mutation = await taskStore.CreateAsync(
            context,
            task,
            proposalId,
            idempotencyKey,
            cancellationToken).ConfigureAwait(false);

        ProposalConfirmationResult result = mutation.Outcome switch
        {
            TaskMutationOutcome.Applied or TaskMutationOutcome.IdempotentReplay =>
                new(transition.Outcome, mutation.Task, transition.Proposal),
            TaskMutationOutcome.Denied =>
                new(ProposalTransitionOutcome.Denied, null, transition.Proposal),
            TaskMutationOutcome.Conflict =>
                new(ProposalTransitionOutcome.Conflict, mutation.Task, transition.Proposal),
            _ => new(ProposalTransitionOutcome.NotFound, null, transition.Proposal),
        };
        RecordConfirmationTelemetry(result.Outcome);
        return result;
    }

    private void RecordConfirmationTelemetry(ProposalTransitionOutcome outcome)
    {
        switch (outcome)
        {
            case ProposalTransitionOutcome.Applied:
                telemetry.RecordProposalEvent("proposal_confirmed", "applied");
                break;
            case ProposalTransitionOutcome.IdempotentReplay:
                telemetry.RecordProposalEvent("idempotent_replay", "replayed");
                break;
            case ProposalTransitionOutcome.Expired:
                telemetry.RecordProposalEvent("proposal_expired", "expired");
                break;
            default:
                telemetry.RecordProposalEvent(
                    "proposal_confirm_rejected",
                    outcome.ToString().ToLowerInvariant());
                break;
        }
    }

    public Task<IReadOnlyList<OpenLoopTask>> ListAsync(
        TenantPrincipalContext context,
        CancellationToken cancellationToken = default)
    {
        OpenLoopsPolicy.Require(context);
        return taskStore.ListAsync(context, cancellationToken);
    }

    public async Task<TaskMutationResult> CompleteAsync(
        TenantPrincipalContext context,
        Guid taskId,
        long expectedVersion,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        OpenLoopsPolicy.Require(context);
        ValidateIdempotencyKey(idempotencyKey);
        var occurredAt = CanonicalizeTimestamp(timeProvider.GetUtcNow());
        var replay = await taskStore.GetCompletionReplayAsync(
            context,
            taskId,
            expectedVersion,
            idempotencyKey,
            cancellationToken).ConfigureAwait(false);
        if (replay is not null)
        {
            return replay;
        }

        var sourceTask = (await taskStore.ListAsync(context, cancellationToken)
                .ConfigureAwait(false))
            .SingleOrDefault(task => task.Id == taskId);
        if (sourceTask is not { }
            || string.IsNullOrWhiteSpace(sourceTask.RecurrenceRule))
        {
            return await taskStore.CompleteAsync(
                context,
                taskId,
                expectedVersion,
                idempotencyKey,
                occurredAt,
                cancellationToken).ConfigureAwait(false);
        }

        if (sourceTask.DueAt is not { } dueAt
            || recurrenceScheduler is null)
        {
            return new(
                TaskMutationOutcome.RecurrencePlanningFailed,
                sourceTask);
        }

        var schedule = ToSchedule(sourceTask, dueAt);
        RecurringTaskPlan? plan;
        try
        {
            plan = recurrenceScheduler.PlanNextOccurrence(
                schedule,
                dueAt,
                cancellationToken);
        }
        catch (Exception exception) when (
            exception is ArgumentException or InvalidOperationException)
        {
            return new(
                TaskMutationOutcome.RecurrencePlanningFailed,
                sourceTask);
        }

        OpenLoopTask? successor = null;
        if (plan is not null)
        {
            var occurrenceNumber =
                (sourceTask.Recurrence?.OccurrenceNumber ?? 1) + 1;
            var seriesId = GetSeriesId(sourceTask, plan.Schedule);
            var occurrenceId = $"{seriesId}:{occurrenceNumber}";
            var sourceReference = $"recurrence:{occurrenceId}";
            successor = new OpenLoopTask(
                StableGuid($"occurrence:{occurrenceId}"),
                sourceTask.TenantId,
                sourceTask.OwnerPrincipalId,
                sourceTask.Title,
                OpenLoopTask.EncodeDetails(
                    sourceTask.DisplayDetails,
                    sourceTask.Tags,
                    sourceTask.RecurrenceRule,
                    new(
                        seriesId,
                        schedule.SeriesStartAt,
                        schedule.TimeZoneId ?? "UTC",
                        schedule.RecurrenceRule,
                        occurrenceId,
                        occurrenceNumber)),
                CanonicalizeTimestamp(plan.NextDueAt),
                "recurrence",
                sourceReference,
                occurredAt);
        }

        return await taskStore.CompleteWithSuccessorAsync(
            context,
            taskId,
            expectedVersion,
            idempotencyKey,
            occurredAt,
            successor,
            cancellationToken).ConfigureAwait(false);
    }

    public Task<TaskMutationResult> CreateManualAsync(
        TenantPrincipalContext context,
        Guid taskId,
        TaskEditInput input,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        OpenLoopsPolicy.Require(context);
        ValidateIdempotencyKey(idempotencyKey);
        ArgumentNullException.ThrowIfNull(input);
        var occurredAt = CanonicalizeTimestamp(timeProvider.GetUtcNow());
        var canonicalInput = OpenLoopTask.CanonicalizeEditInput(input);
        var recurrence = CreateRecurrenceSnapshot(
            canonicalInput.RecurrenceRule,
            canonicalInput.DueAt,
            null,
            context.TenantId,
            taskId);
        ValidateRecurrence(recurrence, canonicalInput.DueAt, cancellationToken);
        var task = new OpenLoopTask(
            taskId,
            context.TenantId,
            context.PrincipalId,
            canonicalInput.Title,
            OpenLoopTask.EncodeDetails(
                canonicalInput.Details,
                canonicalInput.Tags,
                canonicalInput.RecurrenceRule,
                recurrence),
            canonicalInput.DueAt,
            "manual",
            $"manual:{idempotencyKey}",
            occurredAt);
        return taskStore.CreateAsync(
            context,
            task,
            taskId,
            idempotencyKey,
            cancellationToken);
    }

    public async Task<TaskMutationResult> UpdateAsync(
        TenantPrincipalContext context,
        Guid taskId,
        long expectedVersion,
        TaskEditInput input,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        OpenLoopsPolicy.Require(context);
        ValidateIdempotencyKey(idempotencyKey);
        var canonicalInput = OpenLoopTask.CanonicalizeEditInput(input);
        TaskRecurrenceSnapshot? recurrence = null;
        if (!string.IsNullOrWhiteSpace(canonicalInput.RecurrenceRule))
        {
            var current = (await taskStore.ListAsync(context, cancellationToken)
                    .ConfigureAwait(false))
                .SingleOrDefault(task => task.Id == taskId);
            recurrence = current is not null
                    && current.Recurrence is not null
                    && string.Equals(
                        current.RecurrenceRule,
                        canonicalInput.RecurrenceRule,
                        StringComparison.Ordinal)
                    && current.DueAt == canonicalInput.DueAt
                ? current.Recurrence
                : CreateRecurrenceSnapshot(
                    canonicalInput.RecurrenceRule,
                    canonicalInput.DueAt,
                    null,
                    context.TenantId,
                    taskId);
            ValidateRecurrence(recurrence, canonicalInput.DueAt, cancellationToken);
        }

        return await taskStore.UpdateAsync(
            context,
            taskId,
            expectedVersion,
            canonicalInput with { Recurrence = recurrence },
            idempotencyKey,
            CanonicalizeTimestamp(timeProvider.GetUtcNow()),
            cancellationToken).ConfigureAwait(false);
    }

    public Task<TaskMutationResult> ReopenAsync(
        TenantPrincipalContext context,
        Guid taskId,
        long expectedVersion,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        OpenLoopsPolicy.Require(context);
        ValidateIdempotencyKey(idempotencyKey);
        return taskStore.ReopenAsync(
            context,
            taskId,
            expectedVersion,
            idempotencyKey,
            CanonicalizeTimestamp(timeProvider.GetUtcNow()),
            cancellationToken);
    }

    public Task<TaskMutationResult> WaitAsync(
        TenantPrincipalContext context,
        Guid taskId,
        long expectedVersion,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        OpenLoopsPolicy.Require(context);
        ValidateIdempotencyKey(idempotencyKey);
        return taskStore.WaitAsync(
            context,
            taskId,
            expectedVersion,
            idempotencyKey,
            CanonicalizeTimestamp(timeProvider.GetUtcNow()),
            cancellationToken);
    }

    public async Task<TaskMutationResult> DeleteAsync(
        TenantPrincipalContext context,
        Guid taskId,
        long expectedVersion,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        OpenLoopsPolicy.Require(context);
        ValidateIdempotencyKey(idempotencyKey);
        var result = await taskStore.DeleteAsync(
            context,
            taskId,
            expectedVersion,
            idempotencyKey,
            timeProvider.GetUtcNow(),
            cancellationToken).ConfigureAwait(false);
        if (result.Outcome is TaskMutationOutcome.Applied
            or TaskMutationOutcome.IdempotentReplay)
        {
            await proposalStore.PurgeTaskContentAsync(
                context.TenantId.Value,
                context.PrincipalId.Value,
                $"tasks/{taskId:D}",
                CancellationToken.None).ConfigureAwait(false);
        }

        return result;
    }

    public async Task<bool> DeleteManualProposalAsync(
        TenantPrincipalContext context,
        Guid proposalId,
        CancellationToken cancellationToken = default)
    {
        OpenLoopsPolicy.Require(context);
        return await proposalStore.PurgeUnconfirmedManualProposalAsync(
            context.TenantId.Value,
            context.PrincipalId.Value,
            proposalId,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<TaskExport> ExportAsync(
        TenantPrincipalContext context,
        CancellationToken cancellationToken = default)
    {
        OpenLoopsPolicy.Require(context);
        var tasks = await taskStore.ListAsync(context, cancellationToken).ConfigureAwait(false);
        return new(
            "andreja.open-loops.tasks.v1",
            timeProvider.GetUtcNow(),
            tasks,
            [
                "credentials",
                "passkeys",
                "recovery-secrets",
                "provider-tokens",
                "data-protection-keys",
                "caches",
            ]);
    }

    public static OpenLoopTask MaterializeTask(
        TenantPrincipalContext context,
        Proposal proposal)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(proposal);
        if (proposal.TenantId != context.TenantId.Value
            || proposal.ActorId != context.PrincipalId.Value
            || proposal.Source.ActorId != context.PrincipalId.Value
            || !string.Equals(proposal.Purpose, OpenLoopsPolicy.Purpose, StringComparison.Ordinal)
            || !string.Equals(
                proposal.Operation.Operation,
                "open-loops.create-task",
                StringComparison.Ordinal)
            || !string.Equals(
                proposal.Operation.CanonicalPayload,
                proposal.Diff.AfterCanonical,
                StringComparison.Ordinal))
        {
            throw new IdentityAccessDeniedException("The confirmed proposal is not authorized.");
        }

        var digest = Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes(proposal.Operation.CanonicalPayload)));
        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(digest),
                Encoding.ASCII.GetBytes(proposal.Operation.PayloadDigest)))
        {
            throw new InvalidOperationException("The confirmed proposal digest is invalid.");
        }

        ProposedTaskPayload payload;
        try
        {
            payload = JsonSerializer.Deserialize<ProposedTaskPayload>(
                    proposal.Operation.CanonicalPayload,
                    CanonicalJson)
                ?? throw new JsonException();
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("The confirmed proposal payload is invalid.");
        }

        var reserialized = JsonSerializer.Serialize(payload, CanonicalJson);
        if (!string.Equals(
                reserialized,
                proposal.Operation.CanonicalPayload,
                StringComparison.Ordinal)
            || !string.Equals(payload.SourceKind, proposal.Source.Kind, StringComparison.Ordinal)
            || !string.Equals(
                payload.SourceReference,
                proposal.Source.Reference,
                StringComparison.Ordinal)
            || payload.CreatedAt != proposal.CreatedAt
            || payload.CreatedAt != CanonicalizeTimestamp(payload.CreatedAt)
            || payload.DueAt is DateTimeOffset dueAt
                && dueAt != CanonicalizeTimestamp(dueAt))
        {
            throw new InvalidOperationException("The confirmed proposal payload is not exact.");
        }

        if (!string.Equals(
                proposal.Operation.ResourceReference,
                $"tasks/{payload.Id:D}",
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The confirmed proposal resource is invalid.");
        }

        return new OpenLoopTask(
            payload.Id,
            context.TenantId,
            context.PrincipalId,
            payload.Title,
            OpenLoopTask.EncodeDetails(
                payload.Details,
                payload.Tags,
                payload.RecurrenceRule,
                payload.Recurrence),
            payload.DueAt,
            payload.SourceKind,
            payload.SourceReference,
            payload.CreatedAt);
    }

    private static void ValidateIdempotencyKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length is < 8 or > 128)
        {
            throw new ArgumentException("An idempotency key between 8 and 128 characters is required.", nameof(key));
        }
    }

    private static DateTimeOffset CanonicalizeTimestamp(DateTimeOffset value)
    {
        var utc = value.ToUniversalTime();
        return new(
            utc.Ticks - (utc.Ticks % CanonicalTimestampResolutionTicks),
            TimeSpan.Zero);
    }

    private void ValidateRecurrence(
        TaskRecurrenceSnapshot? recurrence,
        DateTimeOffset? dueAt,
        CancellationToken cancellationToken)
    {
        if (recurrence is null)
        {
            return;
        }

        if (dueAt is null || recurrenceScheduler is null)
        {
            throw new InvalidOperationException(
                "Recurring tasks require a due date and recurrence scheduler.");
        }

        recurrenceScheduler.ValidateRecurrence(
            new(
                recurrence.RecurrenceRule,
                recurrence.OriginalDtStart,
                recurrence.TimeZoneId),
            cancellationToken);
    }

    private static TaskRecurrenceSnapshot? CreateRecurrenceSnapshot(
        string? recurrenceRule,
        DateTimeOffset? dueAt,
        RecurringTaskSchedule? importedSchedule,
        TenantId tenantId,
        Guid taskId)
    {
        var normalizedRule = string.IsNullOrWhiteSpace(recurrenceRule)
            ? importedSchedule?.RecurrenceRule
            : recurrenceRule.Trim();
        if (normalizedRule is null)
        {
            return null;
        }

        if (dueAt is null && importedSchedule is null)
        {
            throw new InvalidOperationException("Recurring tasks require a due date.");
        }

        var seriesStart = importedSchedule?.SeriesStartAt
            ?? CanonicalizeTimestamp(dueAt!.Value);
        return new(
            StableGuid(
                $"series:{tenantId.Value:D}:{taskId:D}:{normalizedRule}:{seriesStart.UtcTicks}")
                .ToString("D"),
            seriesStart,
            importedSchedule?.TimeZoneId ?? "UTC",
            normalizedRule,
            null,
            1);
    }

    private static RecurringTaskSchedule ToSchedule(
        OpenLoopTask task,
        DateTimeOffset dueAt) =>
        task.Recurrence is null
            ? new(
                task.RecurrenceRule!,
                CanonicalizeTimestamp(dueAt),
                "UTC")
            : new(
                task.Recurrence.RecurrenceRule,
                task.Recurrence.OriginalDtStart,
                task.Recurrence.TimeZoneId);

    private static string GetSeriesId(
        OpenLoopTask task,
        RecurringTaskSchedule schedule) =>
        task.Recurrence?.SeriesId
        ?? StableGuid(
            $"series:{task.TenantId.Value:D}:{task.Id:D}:"
            + $"{schedule.RecurrenceRule}:{schedule.SeriesStartAt.UtcTicks}")
            .ToString("D");

    private static Guid StableGuid(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return new(bytes[..16]);
    }

    private sealed record ProposedTaskPayload(
        Guid Id,
        string Title,
        string? Details,
        DateTimeOffset? DueAt,
        string SourceKind,
        string SourceReference,
        DateTimeOffset CreatedAt,
        IReadOnlyList<string>? Tags = null,
        string? RecurrenceRule = null,
        TaskRecurrenceSnapshot? Recurrence = null);
}
