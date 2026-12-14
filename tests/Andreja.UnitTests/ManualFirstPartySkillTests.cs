using Andreja.Modules.Identity;
using Andreja.Modules.ManualSkills;
using Andreja.Modules.OpenLoops;
using Andreja.Modules.Proposals;
using Andreja.Modules.Skills;
using Andreja.Platform.Contracts.Execution;
using Andreja.Platform.Contracts.Proposals;
using Andreja.Platform.Contracts.Sharing;
using Andreja.Platform.Contracts.Skills;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Andreja.UnitTests;

[TestClass]
public sealed class ManualFirstPartySkillTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 12, 13, 23, 0, 0, TimeSpan.Zero);

    [TestMethod]
    public void ManualSkillCatalogDeclaresOnlyLocalProposalCapabilities()
    {
        Assert.AreEqual(4, ManualFirstPartySkills.Manifests.Count);

        foreach (var manifest in ManualFirstPartySkills.Manifests)
        {
            var tool = Assert.ContainsSingle(manifest.Tools);
            Assert.AreEqual(ManifestExecutionMode.FirstPartyInProcess, manifest.Execution.Mode);
            Assert.AreEqual(
                ManifestApplicability.NotApplicable,
                manifest.Execution.NetworkDestinations.Applicability);
            Assert.AreEqual(
                ManifestApplicability.NotApplicable,
                manifest.ChannelDependencies.Applicability);
            CollectionAssert.AreEqual(
                new[] { OpenLoopsPolicy.ProposeCapability },
                manifest.Permissions.DeclaredCapabilities.ToArray());
            CollectionAssert.AreEqual(
                new[] { OpenLoopsPolicy.Purpose },
                manifest.Permissions.AllowedPurposes.ToArray());
            Assert.AreEqual(OpenLoopsPolicy.ProposeOperation, tool.Operation);
            Assert.AreEqual(OpenLoopsPolicy.TaskDataClass, tool.DataClass);
            Assert.AreEqual(DisclosureLevel.Full, manifest.Permissions.MaximumDisclosure);
            Assert.AreEqual(DisclosureLevel.Full, tool.MaximumDisclosure);
            Assert.IsTrue(tool.InputSchema.Any(field =>
                field.Name == "sourceReference" && field.Required));
        }
    }

    [TestMethod]
    public async Task CalendarCommitmentsCreatesReviewableProposalWithExportAndDeleteControls()
    {
        await AssertScenarioAsync(
            ManualFirstPartySkills.CalendarCommitmentsManifest,
            "Review office hours conflict",
            "manual-calendar-note ",
            "2026-12-15T16:00:00+00:00",
            "calendar");
    }

    [TestMethod]
    public async Task FinanceAdministrationCreatesReviewableProposalWithoutMoneyMovement()
    {
        await AssertScenarioAsync(
            ManualFirstPartySkills.FinanceAdministrationManifest,
            "Review utility bill",
            "private://accounts/synthetic-8842",
            "2026-12-20T17:00:00+00:00",
            "finance-admin");

        var fixture = CreateFixture();
        var first = await fixture.Host.InvokeAsync(
            Invocation(
                ManualFirstPartySkills.FinanceAdministrationManifest,
                Arguments(
                    "Review first statement",
                    "private://accounts/synthetic-8842",
                    null)),
            SkillContext(),
            CancellationToken.None);
        var second = await fixture.Host.InvokeAsync(
            Invocation(
                ManualFirstPartySkills.FinanceAdministrationManifest,
                Arguments(
                    "Review second statement",
                    "private://accounts/synthetic-8842",
                    null)),
            SkillContext(),
            CancellationToken.None);
        if (first.Proposal is not { } firstProposal
            || second.Proposal is not { } secondProposal)
        {
            Assert.Fail("Expected two pending proposals.");
            return;
        }

        Assert.AreNotEqual(
            firstProposal.Source.Reference,
            secondProposal.Source.Reference);
    }

    [TestMethod]
    public async Task InterestsReadingAndPodcastsCreatesReviewableProposalFromUserSource()
    {
        await AssertScenarioAsync(
            ManualFirstPartySkills.InterestsReadingPodcastsManifest,
            "Review reading queue item",
            "user-selected://article/42",
            null,
            "interests");
    }

    [TestMethod]
    public async Task RemindersCreateReviewableSingleShotProposalWithoutNotification()
    {
        await AssertScenarioAsync(
            ManualFirstPartySkills.RemindersManifest,
            "Review local reminder",
            "manual-reminder",
            "2026-12-14T12:00:00+00:00",
            "reminder");
    }

    [TestMethod]
    public async Task ManualTaskDeletionPurgesOnlyTargetProposalAndKeepsReplayTombstone()
    {
        var fixture = CreateFixture();
        var pendingResult = await fixture.Host.InvokeAsync(
            Invocation(
                ManualFirstPartySkills.InterestsReadingPodcastsManifest,
                Arguments(
                    "Discard pending item",
                    "manual-pending-item",
                    null)),
            SkillContext(),
            CancellationToken.None);
        if (pendingResult.Proposal is not { } pendingProposal)
        {
            Assert.Fail("Expected a pending manual proposal.");
            return;
        }
        Assert.IsTrue(await fixture.Application.DeleteManualProposalAsync(
            fixture.Context,
            pendingProposal.ProposalId,
            CancellationToken.None));
        Assert.IsNull(await fixture.Application.GetProposalAsync(
            fixture.Context,
            pendingProposal.ProposalId,
            CancellationToken.None));
        var staleConfirmation = await fixture.Application.ConfirmAsync(
            fixture.Context,
            pendingProposal.ProposalId,
            pendingProposal.Version,
            "confirm-discarded-manual",
            CancellationToken.None);
        Assert.AreEqual(
            ProposalTransitionOutcome.Conflict,
            staleConfirmation.Outcome);
        Assert.AreEqual(ProposalState.Cancelled, staleConfirmation.Proposal?.State);
        Assert.IsTrue(ProposalRedaction.IsRedacted(
            staleConfirmation.Proposal
            ?? throw new InvalidOperationException(
                "Expected a cancelled proposal tombstone.")));
        Assert.IsNull(staleConfirmation.Task);

        var raceResult = await fixture.Host.InvokeAsync(
            Invocation(
                ManualFirstPartySkills.FinanceAdministrationManifest,
                Arguments(
                    "Concurrent delete and confirm",
                    "manual-concurrent",
                    null)),
            SkillContext(),
            CancellationToken.None);
        if (raceResult.Proposal is not { } raceProposal)
        {
            Assert.Fail("Expected a proposal for the concurrent race.");
            return;
        }
        var deleteRace = Task.Run(async () =>
            await fixture.Application.DeleteManualProposalAsync(
                fixture.Context,
                raceProposal.ProposalId,
                CancellationToken.None));
        var confirmRace = Task.Run(async () =>
            await fixture.Application.ConfirmAsync(
                fixture.Context,
                raceProposal.ProposalId,
                raceProposal.Version,
                "confirm-concurrent-manual",
                CancellationToken.None));
        await Task.WhenAll(deleteRace, confirmRace);
        if (deleteRace.Result)
        {
            Assert.AreNotEqual(
                ProposalTransitionOutcome.Applied,
                confirmRace.Result.Outcome);
            Assert.IsNull(confirmRace.Result.Task);
        }
        else
        {
            Assert.AreEqual(
                ProposalTransitionOutcome.Applied,
                confirmRace.Result.Outcome);
        }

        var targetResult = await fixture.Host.InvokeAsync(
            Invocation(
                ManualFirstPartySkills.CalendarCommitmentsManifest,
                Arguments(
                    "Delete sensitive review",
                    "manual-delete-target",
                    "2026-12-15T16:00:00+00:00")),
            SkillContext(),
            CancellationToken.None);
        if (targetResult.Proposal is not { } targetProposal)
        {
            Assert.Fail("Expected a target proposal.");
            return;
        }

        const string confirmationKey = "manual-delete-confirm-0001";
        var confirmation = await fixture.Application.ConfirmAsync(
            fixture.Context,
            targetProposal.ProposalId,
            targetProposal.Version,
            confirmationKey,
            CancellationToken.None);
        var targetTask = Assert.IsInstanceOfType<OpenLoopTask>(confirmation.Task);
        Assert.IsFalse(await fixture.Application.DeleteManualProposalAsync(
            fixture.Context,
            targetProposal.ProposalId,
            CancellationToken.None));
        var otherOperation = await CreateConfirmedProposalAsync(
            fixture,
            fixture.Context.PrincipalId.Value,
            "mcp.call-tool",
            targetProposal.Operation.ResourceReference,
            "purge-other-operation");
        var otherTask = await CreateConfirmedProposalAsync(
            fixture,
            fixture.Context.PrincipalId.Value,
            "open-loops.create-task",
            $"tasks/{Guid.CreateVersion7():D}",
            "purge-other-task");
        var otherPrincipal = await CreateConfirmedProposalAsync(
            fixture,
            Guid.CreateVersion7(),
            "open-loops.create-task",
            targetProposal.Operation.ResourceReference,
            "purge-other-principal");

        var deletion = await fixture.Application.DeleteAsync(
            fixture.Context,
            targetTask.Id,
            targetTask.Version,
            "manual-delete-0001",
            CancellationToken.None);

        Assert.AreEqual(TaskMutationOutcome.Applied, deletion.Outcome);
        Assert.IsNull(await fixture.Application.GetProposalAsync(
            fixture.Context,
            targetProposal.ProposalId,
            CancellationToken.None));
        foreach (var unrelated in new[] { otherOperation, otherTask, otherPrincipal })
        {
            Assert.IsNotNull(await fixture.ProposalStore.GetAsync(
                fixture.Context.TenantId.Value,
                unrelated.ProposalId,
                CancellationToken.None));
        }

        var replay = await fixture.Application.ConfirmAsync(
            fixture.Context,
            targetProposal.ProposalId,
            targetProposal.Version,
            confirmationKey,
            CancellationToken.None);
        Assert.AreEqual(ProposalTransitionOutcome.IdempotentReplay, replay.Outcome);
        Assert.IsNull(replay.Task);
        if (replay.Proposal is not { } replayProposal)
        {
            Assert.Fail("Expected a redacted proposal tombstone.");
            return;
        }
        Assert.IsTrue(ProposalRedaction.IsRedacted(replayProposal));
        var reusedKey = await fixture.Application.ConfirmAsync(
            fixture.Context,
            Guid.CreateVersion7(),
            1,
            confirmationKey,
            CancellationToken.None);
        Assert.AreEqual(ProposalTransitionOutcome.Conflict, reusedKey.Outcome);
        Assert.IsNull(reusedKey.Proposal);
    }

    [TestMethod]
    public async Task ManualSkillsRejectMissingProvenanceRequiredTimeAndMalformedDates()
    {
        var fixture = CreateFixture();
        var calendar = ManualFirstPartySkills.CalendarCommitmentsManifest;
        var whitespaceTitleResult = await fixture.Host.InvokeAsync(
            Invocation(
                calendar,
                Arguments(" ", "manual-note", null)),
            SkillContext(),
            CancellationToken.None);
        var noSourceResult = await fixture.Host.InvokeAsync(
            Invocation(
                calendar,
                Arguments("Review a meeting", null, null)),
            SkillContext(),
            CancellationToken.None);
        var malformedDateResult = await fixture.Host.InvokeAsync(
            Invocation(
                calendar,
                Arguments("Review a meeting", "manual-note", "not-a-date")),
            SkillContext(),
            CancellationToken.None);
        var timeOnlyResult = await fixture.Host.InvokeAsync(
            Invocation(
                calendar,
                Arguments("Review a meeting", "manual-note", "09:00")),
            SkillContext(),
            CancellationToken.None);
        var offsetFreeResult = await fixture.Host.InvokeAsync(
            Invocation(
                calendar,
                Arguments(
                    "Review a meeting",
                    "manual-note",
                    "2026-12-15T09:00:00")),
            SkillContext(),
            CancellationToken.None);
        var reminderWithoutTime = await fixture.Host.InvokeAsync(
            Invocation(
                ManualFirstPartySkills.RemindersManifest,
                Arguments("Review a reminder", "manual-reminder", null)),
            SkillContext(),
            CancellationToken.None);
        var summaryDisclosureResult = await fixture.Host.InvokeAsync(
            Invocation(
                calendar,
                Arguments("Review a meeting", "manual-note", null),
                requestedDisclosure: DisclosureLevel.Summary),
            SkillContext(DisclosureLevel.Summary),
            CancellationToken.None);
        var oversizedNotesResult = await fixture.Host.InvokeAsync(
            Invocation(
                calendar,
                Arguments(
                    "Review long notes",
                    "manual-note",
                    null,
                    new string('\u7814', 1500))),
            SkillContext(),
            CancellationToken.None);

        Assert.AreEqual(SkillResultStatus.Invalid, whitespaceTitleResult.Status);
        Assert.AreEqual("required-input", whitespaceTitleResult.Failure?.Code);
        Assert.AreEqual(SkillResultStatus.Invalid, noSourceResult.Status);
        Assert.AreEqual("missing-argument", noSourceResult.Failure?.Code);
        Assert.AreEqual(SkillResultStatus.Invalid, malformedDateResult.Status);
        Assert.AreEqual("invalid-due-date", malformedDateResult.Failure?.Code);
        Assert.AreEqual(SkillResultStatus.Invalid, timeOnlyResult.Status);
        Assert.AreEqual("invalid-due-date", timeOnlyResult.Failure?.Code);
        Assert.AreEqual(SkillResultStatus.Invalid, offsetFreeResult.Status);
        Assert.AreEqual("invalid-due-date", offsetFreeResult.Failure?.Code);
        Assert.AreEqual(SkillResultStatus.Invalid, reminderWithoutTime.Status);
        Assert.AreEqual("missing-argument", reminderWithoutTime.Failure?.Code);
        Assert.AreEqual(SkillResultStatus.Denied, summaryDisclosureResult.Status);
        Assert.AreEqual(
            "full-disclosure-required",
            summaryDisclosureResult.Failure?.Code);
        Assert.AreEqual(SkillResultStatus.Invalid, oversizedNotesResult.Status);
        Assert.AreEqual("invalid-proposal", oversizedNotesResult.Failure?.Code);
        Assert.IsEmpty(await fixture.Application.ListAsync(fixture.Context));
    }

    [TestMethod]
    public async Task ManualSkillsReturnFailureWhenLocalProposalPersistenceFails()
    {
        var fixtures = new IProposalStore[]
        {
            new RejectingProposalStore(),
            new ThrowingProposalStore(),
        }.Select(CreateFixture);
        foreach (var fixture in fixtures)
        {
            var result = await fixture.Host.InvokeAsync(
                Invocation(
                    ManualFirstPartySkills.FinanceAdministrationManifest,
                    Arguments("Review a bank statement", "manual-statement", null)),
                SkillContext(),
                CancellationToken.None);

            Assert.AreEqual(SkillResultStatus.Failed, result.Status);
            Assert.AreEqual("proposal-persistence-failed", result.Failure?.Code);
            Assert.IsNull(result.Proposal);
            Assert.IsEmpty(await fixture.Application.ListAsync(fixture.Context));
        }

        var deniedFixture = CreateFixture(new DenyingProposalStore());
        var deniedResult = await deniedFixture.Host.InvokeAsync(
            Invocation(
                ManualFirstPartySkills.FinanceAdministrationManifest,
                Arguments("Review a bank statement", "manual-statement", null)),
            SkillContext(),
            CancellationToken.None);
        Assert.AreEqual(SkillResultStatus.Denied, deniedResult.Status);
        Assert.AreEqual("authorization-denied", deniedResult.Failure?.Code);
        Assert.IsEmpty(await deniedFixture.Application.ListAsync(deniedFixture.Context));
    }

    [TestMethod]
    public async Task ManualSkillsReturnStructuredCancellation()
    {
        var fixture = CreateFixture();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        var result = await fixture.Host.InvokeAsync(
            Invocation(
                ManualFirstPartySkills.InterestsReadingPodcastsManifest,
                Arguments("Review podcast", "manual-podcast", null)),
            SkillContext(),
            cancellation.Token);

        Assert.AreEqual(SkillResultStatus.Cancelled, result.Status);
        Assert.AreEqual("cancelled", result.Failure?.Code);
        Assert.IsEmpty(await fixture.Application.ListAsync(fixture.Context));
    }

    [TestMethod]
    public async Task ManualSkillsDenyUnapprovedExternalAndConsequentialTools()
    {
        var fixture = CreateFixture();
        var prohibitedTools = new[]
        {
            "calendar-commitments.send-invite",
            "finance-administration.move-money",
            "interests-reading-podcasts.publish",
            "reminders.connect-account",
        };

        foreach (var (manifest, index) in ManualFirstPartySkills.Manifests.Select(
                     (manifest, index) => (manifest, index)))
        {
            var result = await fixture.Host.InvokeAsync(
                Invocation(
                    manifest,
                    Arguments("Review only", $"manual-{index}", null),
                    prohibitedTools[index]),
                SkillContext(),
                CancellationToken.None);
            var changedOperation = Invocation(
                manifest,
                Arguments("Review only", $"manual-operation-{index}", null)) with
            {
                Operation = "execute",
            };
            var operationResult = await fixture.Host.InvokeAsync(
                changedOperation,
                SkillContext(),
                CancellationToken.None);

            Assert.AreEqual(SkillResultStatus.Denied, result.Status);
            Assert.AreEqual("tool-not-declared", result.Failure?.Code);
            Assert.AreEqual(SkillResultStatus.Denied, operationResult.Status);
            Assert.AreEqual("operation-denied", operationResult.Failure?.Code);
        }

        var wrongResource = "other/task-collection";
        var resourceResult = await fixture.Host.InvokeAsync(
            Invocation(
                ManualFirstPartySkills.CalendarCommitmentsManifest,
                Arguments("Review scoped resource", "manual-resource", null),
                resourceReference: wrongResource),
            SkillContext(resourceReference: wrongResource),
            CancellationToken.None);
        Assert.AreEqual(SkillResultStatus.Denied, resourceResult.Status);
        Assert.AreEqual(
            "resource-reference-mismatch",
            resourceResult.Failure?.Code);
        Assert.IsEmpty(await fixture.Application.ListAsync(fixture.Context));
    }

    [TestMethod]
    public async Task ExpiredReminderProposalDoesNotMaterializeTask()
    {
        var fixture = CreateFixture();
        var result = await fixture.Host.InvokeAsync(
            Invocation(
                ManualFirstPartySkills.RemindersManifest,
                Arguments(
                    "Review an expiring reminder",
                    "manual-expiry",
                    "2026-12-14T12:00:00+00:00")),
            SkillContext(),
            CancellationToken.None);
        if (result.Proposal is not { } proposal)
        {
            Assert.Fail("Expected a pending proposal.");
            return;
        }

        fixture.Time.Advance(TimeSpan.FromMinutes(11));

        var confirmation = await fixture.Application.ConfirmAsync(
            fixture.Context,
            proposal.ProposalId,
            proposal.Version,
            "confirm-expired-manual-proposal",
            CancellationToken.None);

        Assert.AreEqual(ProposalTransitionOutcome.Expired, confirmation.Outcome);
        Assert.IsNull(confirmation.Task);
        Assert.IsEmpty(await fixture.Application.ListAsync(fixture.Context));
    }

    private static async Task AssertScenarioAsync(
        SkillManifest manifest,
        string title,
        string sourceReference,
        string? dueAt,
        string expectedTag)
    {
        var fixture = CreateFixture();
        var result = await fixture.Host.InvokeAsync(
            Invocation(manifest, Arguments(title, sourceReference, dueAt)),
            SkillContext(),
            CancellationToken.None);

        Assert.AreEqual(SkillResultStatus.Proposed, result.Status);
        if (result.Proposal is not { } proposal)
        {
            Assert.Fail("Expected a pending proposal.");
            return;
        }
        if (result.Output is not { } output)
        {
            Assert.Fail("Expected an accessible proposal output.");
            return;
        }

        var normalizedSourceReference = sourceReference.Trim();
        Assert.IsEmpty(await fixture.Application.ListAsync(fixture.Context));
        Assert.AreEqual("manual-skill", proposal.Source.Kind);
        Assert.StartsWith(
            $"{manifest.SkillId}:",
            proposal.Source.Reference,
            StringComparison.Ordinal);
        Assert.AreEqual(ProposalState.Pending, proposal.State);
        Assert.DoesNotContain(
            normalizedSourceReference,
            proposal.Diff.AfterCanonical,
            StringComparison.Ordinal);
        Assert.AreEqual(
            manifest.SkillId,
            output.GetProperty("skillId").GetString());
        Assert.AreEqual(
            normalizedSourceReference,
            output.GetProperty("sourceReference").GetString());
        Assert.AreEqual(
            true,
            output.GetProperty("requiresConfirmation").GetBoolean());
        Assert.Contains(
            "Confirming creates a local Open Loops task",
            output.GetProperty("accessibleSummary").GetString()!,
            StringComparison.Ordinal);
        Assert.Contains(
            "No provider call",
            output.GetProperty("externalActionBoundary").GetString()!,
            StringComparison.Ordinal);
        Assert.Contains(
            "replaces its proposal content with a tombstone",
            output.GetProperty("persistenceBoundary").GetString()!,
            StringComparison.Ordinal);

        var confirmation = await fixture.Application.ConfirmAsync(
            fixture.Context,
            proposal.ProposalId,
            proposal.Version,
            $"confirm-{manifest.SkillId}",
            CancellationToken.None);
        Assert.IsNotNull(confirmation.Task);
        var task = confirmation.Task;
        Assert.AreEqual(ProposalTransitionOutcome.Applied, confirmation.Outcome);
        Assert.AreEqual("manual-skill", task.SourceKind);
        Assert.AreEqual(proposal.Source.Reference, task.SourceReference);
        CollectionAssert.AreEquivalent(
            new[] { "manual", expectedTag },
            task.Tags.ToArray());

        var export = await fixture.Application.ExportAsync(
            fixture.Context,
            CancellationToken.None);
        Assert.IsTrue(export.Tasks.Any(exported => exported.Id == task.Id));

        var deletion = await fixture.Application.DeleteAsync(
            fixture.Context,
            task.Id,
            task.Version,
            $"delete-{manifest.SkillId}",
            CancellationToken.None);
        Assert.AreEqual(TaskMutationOutcome.Applied, deletion.Outcome);
        Assert.IsEmpty(await fixture.Application.ListAsync(fixture.Context));
        Assert.IsNull(await fixture.Application.GetProposalAsync(
            fixture.Context,
            proposal.ProposalId,
            CancellationToken.None));
        Assert.IsTrue(
            fixture.TaskStore.AuditEntries.All(entry =>
                !entry.SourceReference.Contains(
                    normalizedSourceReference,
                    StringComparison.Ordinal)));
        if (fixture.ProposalStore is InMemoryProposalStore proposalStore)
        {
            Assert.IsTrue(
                proposalStore.AuditEntries.All(entry =>
                    !entry.SourceReference.Contains(
                        normalizedSourceReference,
                        StringComparison.Ordinal)));
        }
    }

    private static TestFixture CreateFixture(IProposalStore? proposalStore = null)
    {
        var time = new MutableTimeProvider(Now);
        var taskStore = new InMemoryOpenLoopsTaskStore();
        var selectedProposalStore =
            proposalStore ?? new InMemoryProposalStore();
        var application = new OpenLoopsTaskApplication(
            taskStore,
            selectedProposalStore,
            time);
        return new(
            application,
            OpenLoopsSkill.CreateHost(application),
            new TenantPrincipalContext(
                new(ExecutionContractFixture.TenantId),
                new(ExecutionContractFixture.AppUserId),
                new(ExecutionContractFixture.PrincipalId),
                OpenLoopsPolicy.Purpose),
            time,
            taskStore,
            selectedProposalStore);
    }

    private static SkillInvocation Invocation(
        SkillManifest manifest,
        IReadOnlyDictionary<string, JsonElement> arguments,
        string? toolName = null,
        DisclosureLevel requestedDisclosure = DisclosureLevel.Full,
        string resourceReference = OpenLoopsPolicy.ResourceReference)
    {
        var tool = Assert.ContainsSingle(manifest.Tools);
        var context = ExecutionContractFixture.SkillContext();
        return new(
            manifest.SkillId,
            manifest.Version,
            toolName ?? tool.Name,
            context.TenantId,
            context.AppUserId,
            context.PrincipalId,
            context.Purpose,
            tool.Operation,
            tool.DataClass,
            requestedDisclosure,
            resourceReference,
            arguments,
            InMemorySkillHost.ComputeManifestDigest(manifest));
    }

    private static Dictionary<string, JsonElement> Arguments(
        string title,
        string? sourceReference,
        string? dueAt,
        string? details = "Synthetic local review content only.")
    {
        var arguments = new Dictionary<string, JsonElement>(StringComparer.Ordinal)
        {
            ["title"] = JsonSerializer.SerializeToElement(title),
            ["details"] = JsonSerializer.SerializeToElement(details),
        };
        if (sourceReference is not null)
        {
            arguments["sourceReference"] =
                JsonSerializer.SerializeToElement(sourceReference);
        }
        if (dueAt is not null)
        {
            arguments["dueAt"] = JsonSerializer.SerializeToElement(dueAt);
        }

        return arguments;
    }

    private static SkillExecutionContext SkillContext(
        DisclosureLevel disclosure = DisclosureLevel.Full,
        string resourceReference = OpenLoopsPolicy.ResourceReference)
    {
        var context = ExecutionContractFixture.SkillContext();
        var authorization = context.Authorization;
        return context with
        {
            Authorization = authorization with
            {
                UserPolicy = authorization.UserPolicy with
                {
                    MaximumDisclosure = disclosure,
                },
                Grant = authorization.Grant with
                {
                    MaximumDisclosure = disclosure,
                    ResourceReference = resourceReference,
                },
                Consent = authorization.Consent with
                {
                    Terms = authorization.Consent.Terms with
                    {
                        MaximumDisclosure = disclosure,
                    },
                },
            },
        };
    }

    private static async Task<Proposal> CreateConfirmedProposalAsync(
        TestFixture fixture,
        Guid actorId,
        string operation,
        string resourceReference,
        string idempotencyKey)
    {
        var canonical = "{}";
        var proposal = new Proposal(
            Guid.CreateVersion7(),
            1,
            fixture.Context.TenantId.Value,
            actorId,
            OpenLoopsPolicy.Purpose,
            new("test", resourceReference, actorId),
            new(
                operation,
                resourceReference,
                canonical,
                Convert.ToHexString(
                    SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))),
            new("{}", canonical),
            Now,
            Now.AddMinutes(10),
            ProposalState.Pending);
        Assert.IsTrue(await fixture.ProposalStore.TryCreateAsync(
            proposal,
            CancellationToken.None));
        var transition = await fixture.ProposalStore.TryTransitionAsync(
            new(
                proposal.ProposalId,
                proposal.Version,
                proposal.TenantId,
                proposal.ActorId,
                ProposalAction.Confirm,
                idempotencyKey,
                Now),
            CancellationToken.None);
        if (transition.Proposal is not { } confirmed)
        {
            Assert.Fail("Expected a confirmed fixture proposal.");
            throw new InvalidOperationException("Unreachable.");
        }

        return confirmed;
    }

    private sealed record TestFixture(
        OpenLoopsTaskApplication Application,
        ISkillHost Host,
        TenantPrincipalContext Context,
        MutableTimeProvider Time,
        InMemoryOpenLoopsTaskStore TaskStore,
        IProposalStore ProposalStore);

    private sealed class MutableTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset utcNow = now;

        public override DateTimeOffset GetUtcNow() => utcNow;

        public void Advance(TimeSpan duration) => utcNow += duration;
    }

    private sealed class RejectingProposalStore : IProposalStore
    {
        public ValueTask<bool> TryCreateAsync(
            Proposal proposal,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(false);
        }

        public ValueTask<Proposal?> GetAsync(
            Guid tenantId,
            Guid proposalId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult<Proposal?>(null);
        }

        public ValueTask<ProposalTransitionResult> TryTransitionAsync(
            ProposalTransitionRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(
                new ProposalTransitionResult(
                    ProposalTransitionOutcome.NotFound,
                    null));
        }

        public ValueTask PurgeTaskContentAsync(
            Guid tenantId,
            Guid actorId,
            string resourceReference,
            CancellationToken cancellationToken) =>
            ValueTask.CompletedTask;

        public ValueTask<bool> PurgeUnconfirmedManualProposalAsync(
            Guid tenantId,
            Guid actorId,
            Guid proposalId,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(false);
    }

    private sealed class ThrowingProposalStore : IProposalStore
    {
        public ValueTask<bool> TryCreateAsync(
            Proposal proposal,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new ProposalPersistenceException(
                "Synthetic proposal persistence failure.");
        }

        public ValueTask<Proposal?> GetAsync(
            Guid tenantId,
            Guid proposalId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult<Proposal?>(null);
        }

        public ValueTask<ProposalTransitionResult> TryTransitionAsync(
            ProposalTransitionRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(
                new ProposalTransitionResult(
                    ProposalTransitionOutcome.NotFound,
                    null));
        }

        public ValueTask PurgeTaskContentAsync(
            Guid tenantId,
            Guid actorId,
            string resourceReference,
            CancellationToken cancellationToken) =>
            ValueTask.CompletedTask;

        public ValueTask<bool> PurgeUnconfirmedManualProposalAsync(
            Guid tenantId,
            Guid actorId,
            Guid proposalId,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(false);
    }

    private sealed class DenyingProposalStore : IProposalStore
    {
        public ValueTask<bool> TryCreateAsync(
            Proposal proposal,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new IdentityAccessDeniedException(
                "Synthetic inactive tenant membership.");
        }

        public ValueTask<Proposal?> GetAsync(
            Guid tenantId,
            Guid proposalId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult<Proposal?>(null);
        }

        public ValueTask<ProposalTransitionResult> TryTransitionAsync(
            ProposalTransitionRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(
                new ProposalTransitionResult(
                    ProposalTransitionOutcome.Denied,
                    null));
        }

        public ValueTask PurgeTaskContentAsync(
            Guid tenantId,
            Guid actorId,
            string resourceReference,
            CancellationToken cancellationToken) =>
            ValueTask.CompletedTask;

        public ValueTask<bool> PurgeUnconfirmedManualProposalAsync(
            Guid tenantId,
            Guid actorId,
            Guid proposalId,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(false);
    }
}
