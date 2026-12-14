using Andreja.Modules.Identity;
using Andreja.Modules.ManualSkills;
using Andreja.Modules.OpenLoops;
using Andreja.Modules.Proposals;
using Andreja.Modules.Skills;
using Andreja.Platform.Contracts.Execution;
using Andreja.Platform.Contracts.Proposals;
using Andreja.Platform.Contracts.Sharing;
using Andreja.Platform.Contracts.Skills;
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
            "manual-calendar-note",
            "2026-12-15T16:00:00+00:00",
            "calendar");
    }

    [TestMethod]
    public async Task FinanceAdministrationCreatesReviewableProposalWithoutMoneyMovement()
    {
        await AssertScenarioAsync(
            ManualFirstPartySkills.FinanceAdministrationManifest,
            "Review utility bill",
            "manual-bill-follow-up",
            "2026-12-20T17:00:00+00:00",
            "finance-admin");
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
    public async Task ManualSkillsRejectMissingProvenanceRequiredTimeAndMalformedDates()
    {
        var fixture = CreateFixture();
        var calendar = ManualFirstPartySkills.CalendarCommitmentsManifest;
        var whitespaceTitleResult = await fixture.Host.InvokeAsync(
            Invocation(
                calendar,
                Arguments(" ", "manual-note", null)),
            ExecutionContractFixture.SkillContext(),
            CancellationToken.None);
        var noSourceResult = await fixture.Host.InvokeAsync(
            Invocation(
                calendar,
                Arguments("Review a meeting", null, null)),
            ExecutionContractFixture.SkillContext(),
            CancellationToken.None);
        var malformedDateResult = await fixture.Host.InvokeAsync(
            Invocation(
                calendar,
                Arguments("Review a meeting", "manual-note", "not-a-date")),
            ExecutionContractFixture.SkillContext(),
            CancellationToken.None);
        var reminderWithoutTime = await fixture.Host.InvokeAsync(
            Invocation(
                ManualFirstPartySkills.RemindersManifest,
                Arguments("Review a reminder", "manual-reminder", null)),
            ExecutionContractFixture.SkillContext(),
            CancellationToken.None);

        Assert.AreEqual(SkillResultStatus.Invalid, whitespaceTitleResult.Status);
        Assert.AreEqual("required-input", whitespaceTitleResult.Failure?.Code);
        Assert.AreEqual(SkillResultStatus.Invalid, noSourceResult.Status);
        Assert.AreEqual("missing-argument", noSourceResult.Failure?.Code);
        Assert.AreEqual(SkillResultStatus.Invalid, malformedDateResult.Status);
        Assert.AreEqual("invalid-due-date", malformedDateResult.Failure?.Code);
        Assert.AreEqual(SkillResultStatus.Invalid, reminderWithoutTime.Status);
        Assert.AreEqual("missing-argument", reminderWithoutTime.Failure?.Code);
        Assert.IsEmpty(await fixture.Application.ListAsync(fixture.Context));
    }

    [TestMethod]
    public async Task ManualSkillsReturnFailureWhenLocalProposalPersistenceFails()
    {
        var fixture = CreateFixture(new RejectingProposalStore());
        var result = await fixture.Host.InvokeAsync(
            Invocation(
                ManualFirstPartySkills.FinanceAdministrationManifest,
                Arguments("Review a bank statement", "manual-statement", null)),
            ExecutionContractFixture.SkillContext(),
            CancellationToken.None);

        Assert.AreEqual(SkillResultStatus.Failed, result.Status);
        Assert.AreEqual("proposal-persistence-failed", result.Failure?.Code);
        Assert.IsNull(result.Proposal);
        Assert.IsEmpty(await fixture.Application.ListAsync(fixture.Context));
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
            ExecutionContractFixture.SkillContext(),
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
                ExecutionContractFixture.SkillContext(),
                CancellationToken.None);
            var changedOperation = Invocation(
                manifest,
                Arguments("Review only", $"manual-operation-{index}", null))
                with
                {
                    Operation = "execute",
                };
            var operationResult = await fixture.Host.InvokeAsync(
                changedOperation,
                ExecutionContractFixture.SkillContext(),
                CancellationToken.None);

            Assert.AreEqual(SkillResultStatus.Denied, result.Status);
            Assert.AreEqual("tool-not-declared", result.Failure?.Code);
            Assert.AreEqual(SkillResultStatus.Denied, operationResult.Status);
            Assert.AreEqual("operation-denied", operationResult.Failure?.Code);
        }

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
            ExecutionContractFixture.SkillContext(),
            CancellationToken.None);
        Assert.IsNotNull(result.Proposal);
        fixture.Time.Advance(TimeSpan.FromMinutes(11));

        var confirmation = await fixture.Application.ConfirmAsync(
            fixture.Context,
            result.Proposal!.ProposalId,
            result.Proposal.Version,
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
            ExecutionContractFixture.SkillContext(),
            CancellationToken.None);

        Assert.AreEqual(SkillResultStatus.Proposed, result.Status);
        Assert.IsNotNull(result.Proposal);
        Assert.IsNotNull(result.Output);
        Assert.IsEmpty(await fixture.Application.ListAsync(fixture.Context));
        Assert.AreEqual("manual-skill", result.Proposal.Source.Kind);
        Assert.AreEqual(
            $"{manifest.SkillId}:{sourceReference}",
            result.Proposal.Source.Reference);
        Assert.AreEqual(ProposalState.Pending, result.Proposal.State);

        var output = result.Output.Value;
        Assert.AreEqual(
            manifest.SkillId,
            output.GetProperty("skillId").GetString());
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
            "export and deletion controls",
            output.GetProperty("persistenceBoundary").GetString()!,
            StringComparison.Ordinal);

        var confirmation = await fixture.Application.ConfirmAsync(
            fixture.Context,
            result.Proposal.ProposalId,
            result.Proposal.Version,
            $"confirm-{manifest.SkillId}",
            CancellationToken.None);
        Assert.IsNotNull(confirmation.Task);
        var task = confirmation.Task;
        Assert.AreEqual(ProposalTransitionOutcome.Applied, confirmation.Outcome);
        Assert.AreEqual("manual-skill", task.SourceKind);
        Assert.AreEqual(
            $"{manifest.SkillId}:{sourceReference}",
            task.SourceReference);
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
    }

    private static TestFixture CreateFixture(IProposalStore? proposalStore = null)
    {
        var time = new MutableTimeProvider(Now);
        var taskStore = new InMemoryOpenLoopsTaskStore();
        var application = new OpenLoopsTaskApplication(
            taskStore,
            proposalStore ?? new InMemoryProposalStore(),
            time);
        return new(
            application,
            OpenLoopsSkill.CreateHost(application),
            new TenantPrincipalContext(
                new(ExecutionContractFixture.TenantId),
                new(ExecutionContractFixture.AppUserId),
                new(ExecutionContractFixture.PrincipalId),
                OpenLoopsPolicy.Purpose),
            time);
    }

    private static SkillInvocation Invocation(
        SkillManifest manifest,
        IReadOnlyDictionary<string, JsonElement> arguments,
        string? toolName = null)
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
            DisclosureLevel.Summary,
            OpenLoopsPolicy.ResourceReference,
            arguments,
            InMemorySkillHost.ComputeManifestDigest(manifest));
    }

    private static Dictionary<string, JsonElement> Arguments(
        string title,
        string? sourceReference,
        string? dueAt)
    {
        var arguments = new Dictionary<string, JsonElement>(StringComparer.Ordinal)
        {
            ["title"] = JsonSerializer.SerializeToElement(title),
            ["details"] = JsonSerializer.SerializeToElement(
                "Synthetic local review content only."),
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

    private sealed record TestFixture(
        OpenLoopsTaskApplication Application,
        ISkillHost Host,
        TenantPrincipalContext Context,
        MutableTimeProvider Time);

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
    }
}
