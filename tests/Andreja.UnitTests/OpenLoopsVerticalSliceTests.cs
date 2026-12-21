using Andreja.Adapters.OpenTelemetry;
using Andreja.Adapters.OpenLoops;
using Andreja.Adapters.PostgreSql;
using Andreja.Api.Contracts.OpenLoops;
using Andreja.AppHost.Components.Pages;
using Andreja.AppHost.OpenLoops;
using Andreja.Modules.Assistant;
using Andreja.Modules.Identity;
using Andreja.Modules.OpenLoops;
using Andreja.Modules.Proposals;
using Andreja.Platform.Contracts.Assistant;
using Andreja.Platform.Contracts.OpenLoops;
using Andreja.Platform.Contracts.Proposals;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.DataProtection;
using System.Security.Claims;

namespace Andreja.UnitTests;

[TestClass]
public sealed class OpenLoopsVerticalSliceTests
{
    private static readonly string[] ExpectedAuditOperations =
        ["create", "complete", "delete"];
    private static readonly string[] ExpectedManualAuditOperations =
        ["create", "update", "wait", "reopen", "complete"];
    private static readonly string[] ExpectedManualTags = ["quarterly", "work"];
    private static readonly string[] ExpectedReadableTags = ["project alpha", "研发"];

    private static readonly DateTimeOffset Now =
        new(2026, 8, 24, 4, 30, 0, TimeSpan.Zero);

    [TestMethod]
    public async Task AssistantProposalConfirmationTaskLifecycleIsExplicitAndIdempotent()
    {
        var fixture = CreateFixture();

        var assistantResult = await fixture.Assistant.ProposeTaskAsync(
            fixture.Context,
            "Renew the library card");

        Assert.IsNotNull(assistantResult.Proposal);
        Assert.IsNull(assistantResult.ErrorCode);
        Assert.IsEmpty(await fixture.Application.ListAsync(fixture.Context));
        Assert.AreEqual("{}", assistantResult.Proposal.Diff.BeforeCanonical);
        Assert.Contains(
            "\"title\":\"Renew the library card\"",
            assistantResult.Proposal.Diff.AfterCanonical,
            StringComparison.Ordinal);

        var confirmation = await fixture.Application.ConfirmAsync(
            fixture.Context,
            assistantResult.Proposal.ProposalId,
            assistantResult.Proposal.Version,
            "confirm-0001");
        var confirmationRetry = await fixture.Application.ConfirmAsync(
            fixture.Context,
            assistantResult.Proposal.ProposalId,
            assistantResult.Proposal.Version,
            "confirm-0001");

        Assert.AreEqual(ProposalTransitionOutcome.Applied, confirmation.Outcome);
        Assert.AreEqual(ProposalTransitionOutcome.IdempotentReplay, confirmationRetry.Outcome);
        var task = Assert.ContainsSingle(await fixture.Application.ListAsync(fixture.Context));
        Assert.AreEqual(task.Id, confirmation.Task?.Id);
        Assert.AreEqual(task.Id, confirmationRetry.Task?.Id);
        Assert.AreEqual(
            1,
            fixture.TaskStore.AuditEntries.Count(audit => audit.Operation == "create"));

        var openVersion = task.Version;
        var completed = await fixture.Application.CompleteAsync(
            fixture.Context,
            task.Id,
            openVersion,
            "complete-0001");
        var completedRetry = await fixture.Application.CompleteAsync(
            fixture.Context,
            task.Id,
            openVersion,
            "complete-0001");
        var export = await fixture.Application.ExportAsync(fixture.Context);

        Assert.AreEqual(TaskMutationOutcome.Applied, completed.Outcome);
        Assert.AreEqual(TaskMutationOutcome.IdempotentReplay, completedRetry.Outcome);
        Assert.AreEqual(OpenLoopTaskStatus.Completed, completed.Task?.Status);
        Assert.AreEqual("andreja.open-loops.tasks.v1", export.SchemaVersion);
        Assert.ContainsSingle(export.Tasks);
        Assert.Contains("credentials", export.Exclusions);

        var deleted = await fixture.Application.DeleteAsync(
            fixture.Context,
            task.Id,
            completed.Task!.Version,
            "delete-0001");
        var staleCompletionReplay = await fixture.Application.CompleteAsync(
            fixture.Context,
            task.Id,
            openVersion,
            "complete-0001");
        var changedVersionReuse = await fixture.Application.CompleteAsync(
            fixture.Context,
            task.Id,
            openVersion + 1,
            "complete-0001");

        Assert.AreEqual(TaskMutationOutcome.Applied, deleted.Outcome);
        Assert.AreEqual(
            TaskMutationOutcome.IdempotentReplay,
            staleCompletionReplay.Outcome);
        Assert.AreEqual(TaskMutationOutcome.Conflict, changedVersionReuse.Outcome);
        Assert.IsEmpty(await fixture.Application.ListAsync(fixture.Context));
        CollectionAssert.AreEqual(
            ExpectedAuditOperations,
            fixture.TaskStore.AuditEntries.Select(entry => entry.Operation).ToArray());
        foreach (var entry in fixture.TaskStore.AuditEntries)
        {
            Assert.DoesNotContain("Renew", entry.SourceReference, StringComparison.Ordinal);
        }
    }

    [TestMethod]
    public async Task ManualTaskSupportsHorizonEditingWaitingAndReopenLifecycle()
    {
        var fixture = CreateFixture();
        var taskId = Guid.CreateVersion7();
        var created = await fixture.Application.CreateManualAsync(
            fixture.Context,
            taskId,
            new(
                "Prepare quarterly review",
                "Collect the local notes.",
                Now.AddDays(2),
                ["work", "quarterly"],
                "FREQ=MONTHLY;COUNT=1"),
            "manual-create-0001");

        Assert.AreEqual(TaskMutationOutcome.Applied, created.Outcome);
        Assert.IsNotNull(created.Task);
        var task = created.Task ?? throw new InvalidOperationException();
        Assert.AreEqual(OpenLoopTaskHorizon.Upcoming, task.GetHorizon(Now));
        CollectionAssert.AreEqual(
            ExpectedManualTags,
            task.Tags.Order(StringComparer.Ordinal).ToArray());
        Assert.AreEqual("Collect the local notes.", task.DisplayDetails);
        Assert.AreEqual("FREQ=MONTHLY;COUNT=1", task.RecurrenceRule);
        var changedCreate = await fixture.Application.CreateManualAsync(
            fixture.Context,
            task.Id,
            new(
                "Changed reuse",
                "Different content.",
                Now.AddDays(3),
                ["work"],
                "FREQ=MONTHLY;COUNT=2"),
            "manual-create-0001");
        Assert.AreEqual(TaskMutationOutcome.Conflict, changedCreate.Outcome);

        var updated = await fixture.Application.UpdateAsync(
            fixture.Context,
            task.Id,
            task.Version,
            new(
                "Prepare quarterly review today",
                "Collect the latest local notes.",
                Now,
                ["urgent", "work"],
                "FREQ=MONTHLY;COUNT=1"),
            "manual-update-0001");
        Assert.IsNotNull(updated.Task);
        var updatedTask = updated.Task;
        Assert.AreEqual(OpenLoopTaskHorizon.Today, updatedTask.GetHorizon(Now));
        Assert.AreEqual("Prepare quarterly review today", updatedTask.Title);
        var changedUpdate = await fixture.Application.UpdateAsync(
            fixture.Context,
            task.Id,
            task.Version,
            new(
                "A different update",
                "Different notes.",
                Now,
                ["changed"],
                "FREQ=MONTHLY;COUNT=1"),
            "manual-update-0001");
        Assert.AreEqual(TaskMutationOutcome.Conflict, changedUpdate.Outcome);

        var waiting = await fixture.Application.WaitAsync(
            fixture.Context,
            updatedTask.Id,
            updatedTask.Version,
            "manual-wait-0001");
        Assert.IsNotNull(waiting.Task);
        var waitingTask = waiting.Task;
        Assert.AreEqual(OpenLoopTaskHorizon.WaitingFor, waitingTask.GetHorizon(Now));
        var reopened = await fixture.Application.ReopenAsync(
            fixture.Context,
            waitingTask.Id,
            waitingTask.Version,
            "manual-reopen-0001");
        Assert.IsNotNull(reopened.Task);
        var reopenedTask = reopened.Task;
        Assert.AreEqual(OpenLoopTaskHorizon.Today, reopenedTask.GetHorizon(Now));

        var completed = await fixture.Application.CompleteAsync(
            fixture.Context,
            reopenedTask.Id,
            reopenedTask.Version,
            "manual-complete-0001");
        Assert.AreEqual(OpenLoopTaskStatus.Completed, completed.Task?.Status);
        Assert.AreEqual(
            OpenLoopTaskHorizon.Completed,
            completed.Task?.GetHorizon(Now));
        CollectionAssert.AreEqual(
            ExpectedManualAuditOperations,
            fixture.TaskStore.AuditEntries.Select(entry => entry.Operation).ToArray());
    }

    [TestMethod]
    public async Task ProposalPayloadKeepsNotesTagsAndRecurrenceReadable()
    {
        var fixture = CreateFixture();
        var proposal = await fixture.Application.ProposeAsync(
            fixture.Context,
            new(
                "Review local proposal",
                "Visible notes before approval.",
                Now.AddDays(2),
                ["project alpha", "研发"],
                "FREQ=WEEKLY;COUNT=2"),
            "assistant:readable-proposal");

        var root = JsonNode.Parse(proposal.Diff.AfterCanonical)!.AsObject();
        Assert.AreEqual("Visible notes before approval.", root["details"]!.GetValue<string>());
        CollectionAssert.AreEqual(
            ExpectedReadableTags,
            root["tags"]!.AsArray()
                .Select(node => node!.GetValue<string>())
                .ToArray());
        Assert.AreEqual(
            "FREQ=WEEKLY;COUNT=2",
            root["recurrenceRule"]!.GetValue<string>());
        Assert.DoesNotContain(
            "[andreja-task.v2:",
            proposal.Diff.AfterCanonical,
            StringComparison.Ordinal);
    }

    [TestMethod]
    public async Task LocalImportPreflightsEveryItemBeforeCreatingAnyProposal()
    {
        var proposalStore = new CountingProposalStore();
        var parser = new FixedImportParser(
        [
            new(
                "Valid first item",
                "Short notes",
                null,
                ["import"],
                null,
                "test-import",
                "local:test:1"),
            new(
                "Invalid later item",
                new string('\u7814', 1500),
                null,
                ["import"],
                null,
                "test-import",
                "local:test:2"),
        ]);
        var application = new OpenLoopsTaskApplication(
            new InMemoryOpenLoopsTaskStore(),
            proposalStore,
            new MutableTimeProvider(Now),
            importParser: parser);

        await Assert.ThrowsExactlyAsync<InvalidDataException>(() =>
            application.ImportLocalAsync(
                NewContext(),
                new("batch.ics", "text/calendar", ReadOnlyMemory<byte>.Empty)));

        Assert.AreEqual(0, proposalStore.CreateCalls);
    }

    [TestMethod]
    public async Task ManualTaskPreservesSupportedTagsAndMaximumNotes()
    {
        var fixture = CreateFixture();
        var tags = new[] { "project alpha", "研发", "release!" };
        var notes = new string('x', 3600);

        var result = await fixture.Application.CreateManualAsync(
            fixture.Context,
            Guid.CreateVersion7(),
            new(
                "Long local notes",
                notes,
                Now.AddDays(1),
                tags,
                "FREQ=DAILY;COUNT=2"),
            "large-details-0001");

        var task = Assert.IsInstanceOfType<OpenLoopTask>(result.Task);
        Assert.AreEqual(TaskMutationOutcome.Applied, result.Outcome);
        Assert.AreEqual(notes, task.DisplayDetails);
        CollectionAssert.AreEquivalent(tags, task.Tags.ToArray());
    }

    [TestMethod]
    public async Task IndependentRecurringTasksCreateTenantAndTaskScopedSuccessors()
    {
        var fixture = CreateFixture();
        var dueAt = Now.AddDays(1);
        var first = await fixture.Application.CreateManualAsync(
            fixture.Context,
            Guid.CreateVersion7(),
            new("First review", "Same schedule.", dueAt, ["work"], "FREQ=MONTHLY;COUNT=2"),
            "independent-create-0001");
        var second = await fixture.Application.CreateManualAsync(
            fixture.Context,
            Guid.CreateVersion7(),
            new("Second review", "Same schedule.", dueAt, ["work"], "FREQ=MONTHLY;COUNT=2"),
            "independent-create-0002");
        var firstTask = Assert.IsInstanceOfType<OpenLoopTask>(first.Task);
        var secondTask = Assert.IsInstanceOfType<OpenLoopTask>(second.Task);

        await fixture.Application.CompleteAsync(
            fixture.Context,
            firstTask.Id,
            firstTask.Version,
            "independent-complete-0001");
        await fixture.Application.CompleteAsync(
            fixture.Context,
            secondTask.Id,
            secondTask.Version,
            "independent-complete-0002");

        var tasks = await fixture.Application.ListAsync(fixture.Context);
        var successors = tasks
            .Where(task => task.SourceKind == "recurrence")
            .ToArray();
        Assert.HasCount(2, successors);
        Assert.AreNotEqual(successors[0].Id, successors[1].Id);
        Assert.AreNotEqual(
            successors[0].Recurrence!.SeriesId,
            successors[1].Recurrence!.SeriesId);
    }

    [TestMethod]
    public async Task TaskHorizonUsesTheExplicitBrowserTimeZoneAcrossUtcMidnight()
    {
        var fixture = CreateFixture();
        var created = await fixture.Application.CreateManualAsync(
            fixture.Context,
            Guid.CreateVersion7(),
            new(
                "Timezone boundary task",
                null,
                new DateTimeOffset(2026, 8, 24, 0, 30, 0, TimeSpan.Zero),
                [],
                null),
            "manual-timezone-0001");
        var task = Assert.IsInstanceOfType<OpenLoopTask>(created.Task);
        var utcNow = new DateTimeOffset(
            2026, 8, 23, 23, 30, 0, TimeSpan.Zero);

        Assert.AreEqual(
            OpenLoopTaskHorizon.Upcoming,
            task.GetHorizon(utcNow, TimeZoneInfo.Utc));
        Assert.AreEqual(
            OpenLoopTaskHorizon.Today,
            task.GetHorizon(
                utcNow,
                TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris")));
    }

    [TestMethod]
    public void ManualDueDateRoundTripsBrowserCalendarDate()
    {
        var selectedDate = new DateTime(2026, 12, 9);

        var losAngelesDueAt = Home.ToDueAt(
            selectedDate,
            "America/Los_Angeles");
        var tokyoDueAt = Home.ToDueAt(
            selectedDate,
            "Asia/Tokyo");

        Assert.AreEqual(
            new DateTimeOffset(2026, 12, 9, 8, 0, 0, TimeSpan.Zero),
            losAngelesDueAt);
        Assert.AreEqual(
            new DateTimeOffset(2026, 12, 8, 15, 0, 0, TimeSpan.Zero),
            tokyoDueAt);
        Assert.AreEqual(
            selectedDate,
            Home.ToDueDate(losAngelesDueAt, "America/Los_Angeles"));
        Assert.AreEqual(
            selectedDate,
            Home.ToDueDate(tokyoDueAt, "Asia/Tokyo"));
    }

    [TestMethod]
    public async Task CompletingRecurringTaskCreatesOneAuditedNextInstance()
    {
        var fixture = CreateFixture();
        var created = await fixture.Application.CreateManualAsync(
            fixture.Context,
            Guid.CreateVersion7(),
            new(
                "Monthly review",
                "Review the local evidence.",
                new DateTimeOffset(2026, 8, 24, 4, 30, 0, TimeSpan.Zero),
                ["work"],
                "FREQ=MONTHLY;COUNT=2"),
            "recurrence-create-0001");
        Assert.IsNotNull(created.Task);
        var task = created.Task;
        var originalVersion = task.Version;

        var completed = await fixture.Application.CompleteAsync(
            fixture.Context,
            task.Id,
            originalVersion,
            "recurrence-complete-0001");
        var replay = await fixture.Application.CompleteAsync(
            fixture.Context,
            task.Id,
            originalVersion,
            "recurrence-complete-0001");
        var tasks = await fixture.Application.ListAsync(fixture.Context);

        Assert.AreEqual(TaskMutationOutcome.Applied, completed.Outcome);
        Assert.AreEqual(TaskMutationOutcome.IdempotentReplay, replay.Outcome);
        Assert.HasCount(2, tasks);
        var next = tasks.Single(candidate => candidate.Id != task.Id);
        Assert.AreEqual(OpenLoopTaskStatus.Open, next.Status);
        Assert.AreEqual("recurrence", next.SourceKind);
        Assert.AreEqual(
            new DateTimeOffset(2026, 9, 24, 4, 30, 0, TimeSpan.Zero),
            next.DueAt);
        Assert.AreEqual(
            1,
            fixture.TaskStore.AuditEntries.Count(entry =>
                entry.Operation == "create"
                && entry.SourceKind == "recurrence"));

        var exhausted = await fixture.Application.CompleteAsync(
            fixture.Context,
            next.Id,
            next.Version,
            "recurrence-complete-0002");
        Assert.AreEqual(TaskMutationOutcome.Applied, exhausted.Outcome);
        Assert.HasCount(2, await fixture.Application.ListAsync(fixture.Context));

        var reopened = await fixture.Application.ReopenAsync(
            fixture.Context,
            task.Id,
            completed.Task!.Version,
            "recurrence-reopen-0001");
        Assert.AreEqual(TaskMutationOutcome.Conflict, reopened.Outcome);
        Assert.HasCount(2, await fixture.Application.ListAsync(fixture.Context));
    }

    [TestMethod]
    public async Task ReopeningRecurringCompletionRemovesOnlyUnchangedSuccessor()
    {
        var fixture = CreateFixture();
        var created = await fixture.Application.CreateManualAsync(
            fixture.Context,
            Guid.CreateVersion7(),
            new(
                "Monthly review",
                "Review local evidence.",
                Now.AddDays(1),
                ["work"],
                "FREQ=MONTHLY;COUNT=3"),
            "undo-create-0001");
        var original = Assert.IsInstanceOfType<OpenLoopTask>(created.Task);
        var completed = await fixture.Application.CompleteAsync(
            fixture.Context,
            original.Id,
            original.Version,
            "undo-complete-0001");

        var reopened = await fixture.Application.ReopenAsync(
            fixture.Context,
            original.Id,
            completed.Task!.Version,
            "undo-reopen-0001");
        Assert.AreEqual(TaskMutationOutcome.Applied, reopened.Outcome);
        Assert.HasCount(1, await fixture.Application.ListAsync(fixture.Context));

        var recompleted = await fixture.Application.CompleteAsync(
            fixture.Context,
            original.Id,
            reopened.Task!.Version,
            "undo-complete-0002");
        var second = (await fixture.Application.ListAsync(fixture.Context))
            .Single(task => task.Id != original.Id);
        await fixture.Application.CompleteAsync(
            fixture.Context,
            second.Id,
            second.Version,
            "undo-complete-second-0001");

        var blockedUndo = await fixture.Application.ReopenAsync(
            fixture.Context,
            original.Id,
            recompleted.Task!.Version,
            "undo-reopen-changed-0001");
        Assert.AreEqual(TaskMutationOutcome.Conflict, blockedUndo.Outcome);
        Assert.HasCount(3, await fixture.Application.ListAsync(fixture.Context));
    }

    [TestMethod]
    public async Task RecreatedRecurringSuccessorRejectsStaleIncarnationUpdates()
    {
        var fixture = CreateFixture();
        var created = await fixture.Application.CreateManualAsync(
            fixture.Context,
            Guid.CreateVersion7(),
            new(
                "Original recurring task",
                "Original notes.",
                Now.AddDays(1),
                ["work"],
                "FREQ=MONTHLY;COUNT=3"),
            "incarnation-create-0001");
        var original = Assert.IsInstanceOfType<OpenLoopTask>(created.Task);
        var completed = await fixture.Application.CompleteAsync(
            fixture.Context,
            original.Id,
            original.Version,
            "incarnation-complete-0001");
        var firstSuccessor = (await fixture.Application.ListAsync(fixture.Context))
            .Single(task => task.Id != original.Id);
        var staleVersion = firstSuccessor.Version;

        var reopened = await fixture.Application.ReopenAsync(
            fixture.Context,
            original.Id,
            completed.Task!.Version,
            "incarnation-reopen-0001");
        var updated = await fixture.Application.UpdateAsync(
            fixture.Context,
            original.Id,
            reopened.Task!.Version,
            new(
                "Renamed recurring task",
                "Updated notes.",
                original.DueAt,
                original.Tags,
                original.RecurrenceRule),
            "incarnation-update-0001");
        var recompleted = await fixture.Application.CompleteAsync(
            fixture.Context,
            original.Id,
            updated.Task!.Version,
            "incarnation-complete-0002");
        var replacement = (await fixture.Application.ListAsync(fixture.Context))
            .Single(task => task.Id == firstSuccessor.Id);

        var staleUpdate = await fixture.Application.UpdateAsync(
            fixture.Context,
            replacement.Id,
            staleVersion,
            new(
                "Stale replacement",
                replacement.DisplayDetails,
                replacement.DueAt,
                replacement.Tags,
                replacement.RecurrenceRule),
            "incarnation-stale-update");

        Assert.AreEqual(TaskMutationOutcome.Applied, recompleted.Outcome);
        Assert.IsGreaterThan(staleVersion, replacement.Version);
        Assert.AreEqual("Renamed recurring task", replacement.Title);
        Assert.AreEqual(TaskMutationOutcome.Conflict, staleUpdate.Outcome);
        Assert.AreEqual("Renamed recurring task", staleUpdate.Task?.Title);
    }

    [TestMethod]
    public async Task EditingRecurringSuccessorPreservesOriginalSnapshotAndCount()
    {
        var fixture = CreateFixture();
        var created = await fixture.Application.CreateManualAsync(
            fixture.Context,
            Guid.CreateVersion7(),
            new(
                "Weekly review",
                "Original notes.",
                Now.AddDays(1),
                ["work"],
                "FREQ=WEEKLY;COUNT=2"),
            "snapshot-create-0001");
        var original = Assert.IsInstanceOfType<OpenLoopTask>(created.Task);
        await fixture.Application.CompleteAsync(
            fixture.Context,
            original.Id,
            original.Version,
            "snapshot-complete-0001");
        var successor = (await fixture.Application.ListAsync(fixture.Context))
            .Single(task => task.Id != original.Id);
        var snapshot = successor.Recurrence;

        var updated = await fixture.Application.UpdateAsync(
            fixture.Context,
            successor.Id,
            successor.Version,
            new(
                "Renamed weekly review",
                "Updated notes.",
                successor.DueAt,
                successor.Tags,
                successor.RecurrenceRule),
            "snapshot-update-0001");
        Assert.AreEqual(snapshot, updated.Task?.Recurrence);

        var exhausted = await fixture.Application.CompleteAsync(
            fixture.Context,
            successor.Id,
            updated.Task!.Version,
            "snapshot-complete-0002");
        Assert.AreEqual(TaskMutationOutcome.Applied, exhausted.Outcome);
        Assert.HasCount(2, await fixture.Application.ListAsync(fixture.Context));
    }

    [TestMethod]
    public async Task RecurrencePlanningFailureLeavesTaskOpenForExplicitCorrection()
    {
        var fixture = CreateFixture(new ThrowingRecurrenceScheduler());
        var created = await fixture.Application.CreateManualAsync(
            fixture.Context,
            Guid.CreateVersion7(),
            new(
                "Unplannable recurrence",
                null,
                Now.AddDays(1),
                [],
                "FREQ=DAILY;COUNT=2"),
            "planning-failure-create");
        var task = Assert.IsInstanceOfType<OpenLoopTask>(created.Task);

        var failed = await fixture.Application.CompleteAsync(
            fixture.Context,
            task.Id,
            task.Version,
            "planning-failure-complete");
        Assert.AreEqual(TaskMutationOutcome.RecurrencePlanningFailed, failed.Outcome);
        Assert.AreEqual(OpenLoopTaskStatus.Open, failed.Task?.Status);

        var corrected = await fixture.Application.UpdateAsync(
            fixture.Context,
            task.Id,
            task.Version,
            new(task.Title, task.DisplayDetails, task.DueAt, task.Tags, null),
            "planning-failure-correct");
        var completed = await fixture.Application.CompleteAsync(
            fixture.Context,
            task.Id,
            corrected.Task!.Version,
            "planning-failure-complete-once");
        Assert.AreEqual(TaskMutationOutcome.Applied, completed.Outcome);
        Assert.AreEqual(OpenLoopTaskStatus.Completed, completed.Task?.Status);
    }

    [TestMethod]
    public void PortableTaskJsonUsesReadableV1Details()
    {
        var encoded = OpenLoopTask.EncodeDetails(
            "Portable notes.",
            ["work"],
            "FREQ=DAILY;COUNT=2");
        var record = JsonSerializer.Serialize(new
        {
            type = "task",
            value = new
            {
                Id = Guid.CreateVersion7(),
                Details = encoded,
            },
        });

        var portable = PostgreSqlApplicationPortability.CreatePortableTaskJson(record);
        var details = JsonNode.Parse(portable)!
            ["value"]!["Details"]!
            .GetValue<string>();
        Assert.AreEqual("Portable notes.", details);
    }

    [TestMethod]
    public void PortableTaskJsonFitsMaximumVisibleNotesInLegacyStorage()
    {
        var visibleDetails = new string('x', 3600);
        var encoded = OpenLoopTask.EncodeDetails(
            visibleDetails,
            ["work"],
            "FREQ=DAILY;COUNT=2");
        Assert.IsTrue(encoded!.Length > 4000);
        var record = JsonSerializer.Serialize(new
        {
            type = "task",
            value = new
            {
                Id = Guid.CreateVersion7(),
                Details = encoded,
            },
        });

        var portable = PostgreSqlApplicationPortability.CreatePortableTaskJson(record);
        var details = JsonNode.Parse(portable)!
            ["value"]!["Details"]!
            .GetValue<string>();
        Assert.AreEqual(visibleDetails, details);
        Assert.IsLessThanOrEqualTo(4000, details.Length);
    }

    [TestMethod]
    public async Task FailedUpdateDoesNotMutateRetainedTask()
    {
        var fixture = CreateFixture();
        var created = await fixture.Application.CreateManualAsync(
            fixture.Context,
            Guid.CreateVersion7(),
            new("Original title", "Original details", null, [], null),
            "atomic-create-0001");
        var task = Assert.IsInstanceOfType<OpenLoopTask>(created.Task);

        await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(
            () => fixture.Application.UpdateAsync(
                fixture.Context,
                task.Id,
                task.Version,
                new(
                    "Changed title",
                    new string('x', 4001),
                    null,
                    [],
                    null),
                "atomic-update-0001"));

        var retained = Assert.ContainsSingle(
            await fixture.Application.ListAsync(fixture.Context));
        Assert.AreEqual("Original title", retained.Title);
        Assert.AreEqual("Original details", retained.DisplayDetails);
        Assert.AreEqual(1, retained.Version);
    }

    [TestMethod]
    public void ReservedMetadataMarkerInNotesCannotCreateExecutableState()
    {
        var task = new OpenLoopTask(
            Guid.CreateVersion7(),
            new TenantId(Guid.CreateVersion7()),
            new PrincipalId(Guid.CreateVersion7()),
            "Untrusted notes",
            "[andreja-task:W10=]",
            null,
            "manual",
            "manual:metadata",
            Now);

        Assert.AreEqual("[andreja-task:W10=]", task.DisplayDetails);
        Assert.IsEmpty(task.Tags);
        Assert.IsNull(task.RecurrenceRule);
        Assert.IsNull(task.Recurrence);
    }

    [TestMethod]
    public async Task LegacyRecurringTaskWithoutDueDateIsNotCompleted()
    {
        var fixture = CreateFixture();
        var task = new OpenLoopTask(
            Guid.CreateVersion7(),
            fixture.Context.TenantId,
            fixture.Context.PrincipalId,
            "Legacy recurrence",
            OpenLoopTask.EncodeDetails(
                null,
                [],
                "FREQ=WEEKLY;COUNT=2"),
            null,
            "legacy",
            "legacy:recurrence",
            Now);
        await fixture.TaskStore.CreateAsync(
            fixture.Context,
            task,
            task.Id,
            "legacy-create-0001");

        var result = await fixture.Application.CompleteAsync(
            fixture.Context,
            task.Id,
            task.Version,
            "legacy-complete-0001");
        Assert.AreEqual(TaskMutationOutcome.RecurrencePlanningFailed, result.Outcome);

        var retained = Assert.ContainsSingle(
            await fixture.Application.ListAsync(fixture.Context));
        Assert.AreEqual(OpenLoopTaskStatus.Open, retained.Status);
        Assert.AreEqual(1, retained.Version);
    }

    [TestMethod]
    public async Task WrongTenantAndPrincipalCannotReadOrMutateTaskOrProposal()
    {
        var fixture = CreateFixture();
        var proposal = await fixture.Application.ProposeAsync(
            fixture.Context,
            new("Private task", null, null),
            "assistant:permission-test");
        var confirmed = await fixture.Application.ConfirmAsync(
            fixture.Context,
            proposal.ProposalId,
            proposal.Version,
            "confirm-owner");
        var task = Assert.IsInstanceOfType<OpenLoopTask>(confirmed.Task);
        var otherTenant = NewContext();
        var otherPrincipal = fixture.Context with { PrincipalId = PrincipalId.New() };

        Assert.IsNull(await fixture.Application.GetProposalAsync(otherTenant, proposal.ProposalId));
        Assert.IsEmpty(await fixture.Application.ListAsync(otherTenant));
        Assert.IsEmpty(await fixture.Application.ListAsync(otherPrincipal));

        var crossTenant = await fixture.TaskStore.CompleteAsync(
            otherTenant,
            task.Id,
            task.Version,
            "complete-cross-tenant",
            Now);
        var crossPrincipal = await fixture.TaskStore.DeleteAsync(
            otherPrincipal,
            task.Id,
            task.Version,
            "delete-cross-principal",
            Now);

        Assert.AreEqual(TaskMutationOutcome.NotFound, crossTenant.Outcome);
        Assert.AreEqual(TaskMutationOutcome.Denied, crossPrincipal.Outcome);
        Assert.AreEqual(OpenLoopTaskStatus.Open, task.Status);
    }

    [TestMethod]
    public async Task IdempotencyReceiptsArePrincipalScoped()
    {
        var fixture = CreateFixture();
        var proposal = await fixture.Application.ProposeAsync(
            fixture.Context,
            new("Shared tenant task", null, null),
            "assistant:principal-receipt");
        var confirmed = await fixture.Application.ConfirmAsync(
            fixture.Context,
            proposal.ProposalId,
            proposal.Version,
            "confirm-principal-receipt");
        var task = Assert.IsInstanceOfType<OpenLoopTask>(confirmed.Task);
        var otherPrincipal = fixture.Context with { PrincipalId = PrincipalId.New() };

        var denied = await fixture.TaskStore.CompleteAsync(
            otherPrincipal,
            task.Id,
            task.Version,
            "same-principal-key",
            Now);
        var owner = await fixture.TaskStore.CompleteAsync(
            fixture.Context,
            task.Id,
            task.Version,
            "same-principal-key",
            Now);

        Assert.AreEqual(TaskMutationOutcome.Denied, denied.Outcome);
        Assert.AreEqual(TaskMutationOutcome.Applied, owner.Outcome);
    }

    [TestMethod]
    public async Task ExpiredProposalProviderFailureAndCancellationHaveNoTaskEffect()
    {
        var fixture = CreateFixture();
        var proposal = await fixture.Application.ProposeAsync(
            fixture.Context,
            new("Expires", null, null),
            "assistant:expired");
        fixture.Time.Advance(TimeSpan.FromMinutes(11));

        var expired = await fixture.Application.ConfirmAsync(
            fixture.Context,
            proposal.ProposalId,
            proposal.Version,
            "confirm-expired");

        Assert.AreEqual(ProposalTransitionOutcome.Expired, expired.Outcome);
        Assert.IsEmpty(await fixture.Application.ListAsync(fixture.Context));

        var failedAssistant = new OpenLoopsAssistantService(
            CreateProvider(AssistantResponseStatus.Failed),
            OpenLoopsSkill.CreateHost(fixture.Application));
        var failed = await failedAssistant.ProposeTaskAsync(fixture.Context, "Provider fails");

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var cancelled = await fixture.Assistant.ProposeTaskAsync(
            fixture.Context,
            "Cancelled",
            cancellation.Token);

        Assert.AreEqual("provider-temporarily-unavailable", failed.ErrorCode);
        Assert.AreEqual("cancelled", cancelled.ErrorCode);
        Assert.IsEmpty(await fixture.Application.ListAsync(fixture.Context));
    }

    [TestMethod]
    public async Task DeterministicEvidenceProviderFailureHasNoTaskEffect()
    {
        var fixture = CreateFixture();

        var failed = await fixture.Assistant.ProposeTaskAsync(
            fixture.Context,
            "[andreja-evidence-provider-failure]");

        Assert.AreEqual("provider-temporarily-unavailable", failed.ErrorCode);
        Assert.IsNull(failed.Proposal);
        Assert.IsEmpty(await fixture.Application.ListAsync(fixture.Context));
    }

    [TestMethod]
    public async Task StreamingProposalBoundsCumulativeContentIncludingFinalUpdates()
    {
        var fixture = CreateFixture();
        var provider = new StreamingAssistantProvider(
            new AssistantStreamUpdate(
                Guid.CreateVersion7(),
                new string('x', 39_999),
                [],
                false,
                null,
                null,
                null),
            new AssistantStreamUpdate(
                Guid.CreateVersion7(),
                "xx",
                [],
                true,
                AssistantResponseStatus.Completed,
                new("stream-test", "stream-test", 1, 1, TimeSpan.Zero, "completed", 0, 0),
                null));
        var assistant = new OpenLoopsAssistantService(
            provider,
            OpenLoopsSkill.CreateHost(fixture.Application));

        var updates = new List<AssistantTaskStreamResult>();
        await foreach (var update in assistant.ProposeTaskStreamingAsync(
            fixture.Context,
            "Prepare a task",
            [],
            CancellationToken.None))
        {
            updates.Add(update);
        }

        Assert.HasCount(2, updates);
        Assert.AreEqual(39_999, updates[0].ContentDelta?.Length);
        Assert.IsFalse(updates[0].IsFinal);
        Assert.AreEqual("provider-response-too-large", updates[1].ErrorCode);
        Assert.IsTrue(updates[1].IsFinal);
        Assert.IsNull(updates[1].ContentDelta);
        Assert.AreEqual(1, provider.Session?.CancellationCount);
    }

    [TestMethod]
    public async Task ConfirmationUsesAtomicStoreWhenAvailable()
    {
        var context = NewContext();
        var store = new AtomicProposalStore();
        var application = new OpenLoopsTaskApplication(
            new InMemoryOpenLoopsTaskStore(),
            store,
            new MutableTimeProvider(Now));

        var result = await application.ConfirmAsync(
            context,
            Guid.CreateVersion7(),
            1,
            "atomic-confirmation");

        Assert.AreEqual(ProposalTransitionOutcome.Conflict, result.Outcome);
        Assert.AreEqual(1, store.ConfirmationCalls);
        Assert.AreEqual(0, store.TransitionCalls);
    }

    [TestMethod]
    public async Task ConfirmationRejectsPayloadThatIsValidJsonButNotExact()
    {
        var fixture = CreateFixture();
        var proposal = await fixture.Application.ProposeAsync(
            fixture.Context,
            new("Exact payload", null, null),
            "assistant:exact-payload");
        var canonical = proposal.Operation.CanonicalPayload.Replace(
            "}",
            ""","unexpected":true}""",
            StringComparison.Ordinal);
        var tampered = proposal with
        {
            Operation = proposal.Operation with
            {
                CanonicalPayload = canonical,
                PayloadDigest = Convert.ToHexString(
                    System.Security.Cryptography.SHA256.HashData(
                        System.Text.Encoding.UTF8.GetBytes(canonical))),
            },
            Diff = proposal.Diff with { AfterCanonical = canonical },
        };

        Assert.ThrowsExactly<InvalidOperationException>(
            () => OpenLoopsTaskApplication.MaterializeTask(fixture.Context, tampered));
    }

    [TestMethod]
    public async Task ConfirmationRejectsPayloadDigestMismatch()
    {
        var fixture = CreateFixture();
        var proposal = await fixture.Application.ProposeAsync(
            fixture.Context,
            new("Digest mismatch", null, null),
            "assistant:digest-mismatch");
        var tampered = proposal with
        {
            Operation = proposal.Operation with
            {
                PayloadDigest = new string('0', 64),
            },
        };

        Assert.ThrowsExactly<InvalidOperationException>(
            () => OpenLoopsTaskApplication.MaterializeTask(fixture.Context, tampered));
    }

    [TestMethod]
    public void TaskDomainRejectsInvalidContentAndDuplicateCompletion()
    {
        var context = NewContext();

        Assert.ThrowsExactly<ArgumentException>(() => new OpenLoopTask(
            Guid.CreateVersion7(),
            context.TenantId,
            context.PrincipalId,
            " ",
            null,
            null,
            "assistant",
            "assistant:test",
            Now));

        var task = new OpenLoopTask(
            Guid.CreateVersion7(),
            context.TenantId,
            context.PrincipalId,
            "Valid",
            null,
            null,
            "assistant",
            "assistant:test",
            Now);
        task.Complete(Now);

        Assert.ThrowsExactly<InvalidOperationException>(() => task.Complete(Now));
    }

    [TestMethod]
    public void RequestContextRejectsAnonymousMissingDuplicateAndMalformedClaims()
    {
        var context = new DefaultHttpContext();
        Assert.ThrowsExactly<IdentityAccessDeniedException>(() => TaskRequestContext.Require(context));

        context.User = Principal(
            (AndrejaClaimTypes.TenantId, Guid.CreateVersion7().ToString("D")),
            (AndrejaClaimTypes.AppUserId, Guid.CreateVersion7().ToString("D")));
        Assert.ThrowsExactly<IdentityAccessDeniedException>(() => TaskRequestContext.Require(context));

        context.User = Principal(
            (AndrejaClaimTypes.TenantId, "not-a-guid"),
            (AndrejaClaimTypes.AppUserId, Guid.CreateVersion7().ToString("D")),
            (AndrejaClaimTypes.PrincipalId, Guid.CreateVersion7().ToString("D")));
        Assert.ThrowsExactly<IdentityAccessDeniedException>(() => TaskRequestContext.Require(context));

        var tenant = Guid.CreateVersion7().ToString("D");
        context.User = Principal(
            (AndrejaClaimTypes.TenantId, tenant),
            (AndrejaClaimTypes.TenantId, tenant),
            (AndrejaClaimTypes.AppUserId, Guid.CreateVersion7().ToString("D")),
            (AndrejaClaimTypes.PrincipalId, Guid.CreateVersion7().ToString("D")));
        Assert.ThrowsExactly<IdentityAccessDeniedException>(() => TaskRequestContext.Require(context));
    }

    [TestMethod]
    public async Task TypedClientObtainsAntiforgeryTokenAndSendsOnlyDtos()
    {
        var context = NewContext();
        var principal = Principal(
            (ClaimTypes.NameIdentifier, context.AppUserId.Value.ToString("D")),
            (AndrejaClaimTypes.TenantId, context.TenantId.Value.ToString("D")),
            (AndrejaClaimTypes.AppUserId, context.AppUserId.Value.ToString("D")),
            (AndrejaClaimTypes.PrincipalId, context.PrincipalId.Value.ToString("D")));
        var tokenService = new CircuitDelegationTokenService(
            new EphemeralDataProtectionProvider(),
            new MutableTimeProvider(Now));
        var handler = new RecordingHandler();
        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://andreja.test"),
        };
        var client = new OpenLoopsApiClient(
            httpClient,
            new FixedAuthenticationStateProvider(principal),
            tokenService);

        var result = await client.ProposeAsync("Call the dentist");

        Assert.IsNotNull(result.Proposal);
        Assert.AreEqual(2, handler.Requests.Count);
        Assert.AreEqual(OpenLoopsApi.AntiforgeryRoute, handler.Requests[0].Path);
        Assert.AreEqual("test-token", handler.Requests[1].Antiforgery);
        foreach (var request in handler.Requests)
        {
            Assert.AreEqual(
                CircuitDelegation.AuthorizationScheme,
                request.AuthorizationScheme);
            var validation = tokenService.ValidateAndConsume(
                Assert.IsInstanceOfType<string>(request.AuthorizationParameter),
                CircuitDelegation.OpenLoopsAudience);
            Assert.IsTrue(validation.Succeeded);
            Assert.AreEqual(
                context.PrincipalId.Value.ToString("D"),
                validation.Principal?.FindFirst(AndrejaClaimTypes.PrincipalId)?.Value);
        }
        Assert.IsNotNull(handler.Requests[1].Cookie);
        Assert.Contains(
            ".AspNetCore.Antiforgery.test=cookie-value",
            handler.Requests[1].Cookie!,
            StringComparison.Ordinal);
        Assert.IsNotNull(handler.Requests[1].Body);
        Assert.Contains("\"message\":\"Call the dentist\"", handler.Requests[1].Body!, StringComparison.Ordinal);
    }

    [TestMethod]
    public async Task StreamingClientRejectsEofBeforeTheTerminalEvent()
    {
        var context = NewContext();
        var principal = Principal(
            (ClaimTypes.NameIdentifier, context.AppUserId.Value.ToString("D")),
            (AndrejaClaimTypes.TenantId, context.TenantId.Value.ToString("D")),
            (AndrejaClaimTypes.AppUserId, context.AppUserId.Value.ToString("D")),
            (AndrejaClaimTypes.PrincipalId, context.PrincipalId.Value.ToString("D")));
        var handler = new RecordingHandler
        {
            StreamBody =
                "data: {\"contentDelta\":\"partial\",\"proposal\":null,"
                + "\"isFinal\":false,\"errorCode\":null}\n\n",
        };
        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://andreja.test"),
        };
        var client = new OpenLoopsApiClient(
            httpClient,
            new FixedAuthenticationStateProvider(principal),
            new CircuitDelegationTokenService(
                new EphemeralDataProtectionProvider(),
                new MutableTimeProvider(Now)));
        var updates = new List<AssistantTaskStreamDto>();

        var exception = await Assert.ThrowsExactlyAsync<OpenLoopsApiException>(
            async () =>
            {
                await foreach (var update in client.ProposeStreamingAsync(
                    "Follow up",
                    []))
                {
                    updates.Add(update);
                }
            });

        Assert.HasCount(1, updates);
        Assert.AreEqual("invalid-response", exception.Code);
        Assert.Contains(
            "terminal result",
            exception.Message,
            StringComparison.Ordinal);
    }

    [TestMethod]
    public async Task StreamingClientStopsAStalledBodyAfterItsDeadline()
    {
        var context = NewContext();
        var principal = Principal(
            (ClaimTypes.NameIdentifier, context.AppUserId.Value.ToString("D")),
            (AndrejaClaimTypes.TenantId, context.TenantId.Value.ToString("D")),
            (AndrejaClaimTypes.AppUserId, context.AppUserId.Value.ToString("D")),
            (AndrejaClaimTypes.PrincipalId, context.PrincipalId.Value.ToString("D")));
        var handler = new RecordingHandler { StallStream = true };
        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://andreja.test"),
            Timeout = Timeout.InfiniteTimeSpan,
        };
        var client = new OpenLoopsApiClient(
            httpClient,
            new FixedAuthenticationStateProvider(principal),
            new CircuitDelegationTokenService(
                new EphemeralDataProtectionProvider(),
                new MutableTimeProvider(Now)))
        {
            StreamTimeout = TimeSpan.FromMilliseconds(20),
        };

        await Assert.ThrowsAsync<OperationCanceledException>(
            async () =>
            {
                await foreach (var _ in client.ProposeStreamingAsync(
                    "Follow up",
                    []))
                {
                    Assert.Fail("A stalled stream unexpectedly produced an update.");
                }
            });
    }

    [TestMethod]
    public void StreamingClientDeadlineMatchesTheConfiguredHttpTimeout()
    {
        var principal = Principal();
        using var httpClient = new HttpClient(new RecordingHandler())
        {
            BaseAddress = new Uri("https://andreja.test"),
            Timeout = TimeSpan.FromSeconds(73),
        };
        var client = new OpenLoopsApiClient(
            httpClient,
            new FixedAuthenticationStateProvider(principal),
            new CircuitDelegationTokenService(
                new EphemeralDataProtectionProvider(),
                new MutableTimeProvider(Now)))
        {
            StreamTimeout = TimeSpan.FromSeconds(5),
        };

        Assert.AreEqual(
            httpClient.Timeout,
            client.RequestTimeout);
        Assert.AreEqual(
            httpClient.Timeout,
            client.EffectiveStreamTimeout);
    }

    [TestMethod]
    public async Task AuthenticationChangeClearsAntiforgeryTokenAndCookie()
    {
        var context = NewContext();
        var principal = Principal(
            (ClaimTypes.NameIdentifier, context.AppUserId.Value.ToString("D")),
            (AndrejaClaimTypes.TenantId, context.TenantId.Value.ToString("D")),
            (AndrejaClaimTypes.AppUserId, context.AppUserId.Value.ToString("D")),
            (AndrejaClaimTypes.PrincipalId, context.PrincipalId.Value.ToString("D")));
        var provider = new MutableAuthenticationStateProvider(principal);
        var tokenService = new CircuitDelegationTokenService(
            new EphemeralDataProtectionProvider(),
            new MutableTimeProvider(Now));
        var handler = new RecordingHandler();
        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://andreja.test"),
        };
        var client = new OpenLoopsApiClient(
            httpClient,
            provider,
            tokenService);

        await client.ProposeAsync("First request");
        provider.Notify(principal);
        await client.ProposeAsync("Second request");

        Assert.AreEqual(4, handler.Requests.Count);
        Assert.AreEqual(
            OpenLoopsApi.AntiforgeryRoute,
            handler.Requests[2].Path);
        Assert.IsNull(handler.Requests[2].Antiforgery);
        Assert.IsNull(handler.Requests[2].Cookie);
        Assert.AreEqual("test-token", handler.Requests[3].Antiforgery);
    }

    [TestMethod]
    public void TaskContentIsRemovedFromTelemetry()
    {
        using var activity = new Activity("open-loops").Start();
        activity.SetTag("http.route", "/api/v1/open-loops/tasks");
        activity.SetTag("task.title", "CANARY-TASK-CONTENT");
        activity.SetTag("proposal.payload", "CANARY-PROPOSAL-CONTENT");

        new ContentSuppressingActivityProcessor().OnEnd(activity);

        Assert.AreEqual("/api/v1/open-loops/tasks", activity.GetTagItem("http.route"));
        Assert.IsNull(activity.GetTagItem("task.title"));
        Assert.IsNull(activity.GetTagItem("proposal.payload"));
    }

    [TestMethod]
    public async Task TypedClientPreservesApiErrorsAndSanitizesMalformedErrorBodies()
    {
        var context = NewContext();
        var principal = Principal(
            (ClaimTypes.NameIdentifier, context.AppUserId.Value.ToString("D")),
            (AndrejaClaimTypes.TenantId, context.TenantId.Value.ToString("D")),
            (AndrejaClaimTypes.AppUserId, context.AppUserId.Value.ToString("D")),
            (AndrejaClaimTypes.PrincipalId, context.PrincipalId.Value.ToString("D")));
        var tokenService = new CircuitDelegationTokenService(
            new EphemeralDataProtectionProvider(),
            new MutableTimeProvider(Now));

        foreach (var body in new[]
        {
            "<html>private-upstream-detail</html>",
            "",
            "null",
            """{"code":"request-rejected","message":"Review required."}""",
        })
        {
            using var httpClient = new HttpClient(new RecordingHandler { ErrorBody = body })
            {
                BaseAddress = new Uri("https://andreja.test"),
            };
            var client = new OpenLoopsApiClient(
                httpClient,
                new FixedAuthenticationStateProvider(principal),
                tokenService);

            var exception = await Assert.ThrowsExactlyAsync<OpenLoopsApiException>(
                () => client.ListAsync());

            var structured = body.StartsWith('{');
            Assert.AreEqual(structured ? "request-rejected" : "http-400", exception.Code);
            Assert.AreEqual(
                structured ? "Review required." : "The request could not be completed.",
                exception.Message);
            Assert.DoesNotContain(
                "private-upstream-detail", exception.ToString(), StringComparison.Ordinal);
        }
    }

    [TestMethod]
    public async Task LocalImportRejectsEmptyAndOversizedPayloadsBeforeSending()
    {
        using var scope = CreateTypedClient();
        var client = scope.Client;
        var content = new byte[] { 1, 2, 3 };

        foreach (var call in new Func<Task>[]
        {
            () => client.ImportLocalAsync(" ", "text/plain", content),
            () => client.ImportLocalAsync("notes.txt", " ", content),
            () => client.ImportLocalAsync("notes.txt", "text/plain", ReadOnlyMemory<byte>.Empty),
            () => client.ImportLocalAsync("notes.txt", "text/plain", new byte[(1024 * 1024) + 1]),
        })
        {
            var exception = await Assert.ThrowsExactlyAsync<OpenLoopsApiException>(call);
            Assert.AreEqual("invalid-import", exception.Code);
        }
    }

    [TestMethod]
    public async Task LocalImportSendsTheFileNameAndRetriesAfterARejectedToken()
    {
        var handler = new RecordingHandler();
        using var scope = CreateTypedClient(handler);
        var client = scope.Client;

        var nestedName = Path.Combine("..", "notes.txt");
        var imported = await client.ImportLocalAsync(nestedName, "text/plain", "hello-import"u8.ToArray());

        Assert.AreEqual("Imported.", imported.Message);
        Assert.HasCount(1, imported.Proposals);
        Assert.AreEqual($"{OpenLoopsApi.RoutePrefix}/imports/local", handler.Requests[1].Path);
        Assert.Contains("notes.txt", handler.Requests[1].Body!, StringComparison.Ordinal);
        Assert.Contains("text/plain", handler.Requests[1].Body!, StringComparison.Ordinal);
        Assert.DoesNotContain(
            ".." + Path.DirectorySeparatorChar,
            handler.Requests[1].Body!,
            StringComparison.Ordinal);

        handler.FailNextImport = true;
        var rejected = await Assert.ThrowsExactlyAsync<OpenLoopsApiException>(
            () => client.ImportLocalAsync("notes.txt", "text/plain", "hello-import"u8.ToArray()));
        Assert.AreEqual("import-rejected", rejected.Code);

        handler.EmptyImportResponse = true;
        var empty = await Assert.ThrowsExactlyAsync<OpenLoopsApiException>(
            () => client.ImportLocalAsync("notes.txt", "text/plain", "hello-import"u8.ToArray()));
        Assert.AreEqual("invalid-response", empty.Code);
        Assert.AreEqual(OpenLoopsApi.AntiforgeryRoute, handler.Requests[^2].Path);
    }

    private static Fixture CreateFixture(
        IRecurringTaskScheduler? recurrenceScheduler = null)
    {
        var time = new MutableTimeProvider(Now);
        var taskStore = new InMemoryOpenLoopsTaskStore();
        var proposalStore = new InMemoryProposalStore();
        var application = new OpenLoopsTaskApplication(
            taskStore,
            proposalStore,
            time,
            recurrenceScheduler: recurrenceScheduler ?? new IcalRecurringTaskScheduler());
        var host = OpenLoopsSkill.CreateHost(application);
        var assistant = new OpenLoopsAssistantService(
            OpenLoopsSkill.CreateDeterministicProvider(),
            host);
        return new(NewContext(), time, taskStore, application, assistant);
    }

    private static TenantPrincipalContext NewContext() =>
        new(TenantId.New(), AppUserId.New(), PrincipalId.New(), OpenLoopsPolicy.Purpose);

    private static TypedClientScope CreateTypedClient(RecordingHandler? handler = null)
    {
        var context = NewContext();
        var principal = Principal(
            (ClaimTypes.NameIdentifier, context.AppUserId.Value.ToString("D")),
            (AndrejaClaimTypes.TenantId, context.TenantId.Value.ToString("D")),
            (AndrejaClaimTypes.AppUserId, context.AppUserId.Value.ToString("D")),
            (AndrejaClaimTypes.PrincipalId, context.PrincipalId.Value.ToString("D")));
        handler ??= new RecordingHandler();
        var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://andreja.test"),
        };
        return new TypedClientScope(
            httpClient,
            new OpenLoopsApiClient(
                httpClient,
                new FixedAuthenticationStateProvider(principal),
                new CircuitDelegationTokenService(
                    new EphemeralDataProtectionProvider(),
                    new MutableTimeProvider(Now))),
            handler);
    }

    private sealed class TypedClientScope(
        HttpClient httpClient,
        OpenLoopsApiClient client,
        RecordingHandler handler) : IDisposable
    {
        public OpenLoopsApiClient Client { get; } = client;

        public RecordingHandler Handler { get; } = handler;

        public void Dispose()
        {
            Client.Dispose();
            httpClient.Dispose();
        }
    }

    private static DeterministicAssistantProvider CreateProvider(AssistantResponseStatus status) =>
        new DeterministicAssistantProvider(
            new(
                "failure-test",
                "failure-test",
                AssistantCapability.TextCompletion | AssistantCapability.TypedTools),
            (request, _) => ValueTask.FromResult(new AssistantResponse(
                request.RequestId,
                status,
                null,
                [],
                new("failure-test", "failure-test", null, null, TimeSpan.Zero, "failed", 0, 0),
                new("provider-failed", "Provider detail that must not escape.", true))));

    private sealed class StreamingAssistantProvider(
        params AssistantStreamUpdate[] updates)
        : IAssistantProvider
    {
        public StreamingAssistantSession? Session { get; private set; }

        public ValueTask<AssistantProviderCapabilities> GetCapabilitiesAsync(
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(
                new AssistantProviderCapabilities(
                    "stream-test",
                    "stream-test",
                    AssistantCapability.TextCompletion
                    | AssistantCapability.TypedTools
                    | AssistantCapability.Streaming));

        public ValueTask<IAssistantSession> CreateSessionAsync(
            AssistantSessionRequest request,
            CancellationToken cancellationToken)
        {
            Session = new(updates);
            return ValueTask.FromResult<IAssistantSession>(Session);
        }
    }

    private sealed class StreamingAssistantSession(
        IReadOnlyList<AssistantStreamUpdate> updates)
        : IAssistantSession
    {
        public int CancellationCount { get; private set; }

        public ValueTask<AssistantResponse> CompleteAsync(
            AssistantRequest request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public async IAsyncEnumerable<AssistantStreamUpdate> CompleteStreamingAsync(
            AssistantRequest request,
            [System.Runtime.CompilerServices.EnumeratorCancellation]
            CancellationToken cancellationToken)
        {
            foreach (var update in updates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return update;
            }

            await Task.CompletedTask;
        }

        public ValueTask CancelAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CancellationCount++;
            return ValueTask.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static System.Security.Claims.ClaimsPrincipal Principal(
        params (string Type, string Value)[] claims)
    {
        var identity = new System.Security.Claims.ClaimsIdentity(
            claims.Select(claim => new System.Security.Claims.Claim(claim.Type, claim.Value)),
            "unit-test");
        return new(identity);
    }

    private sealed record Fixture(
        TenantPrincipalContext Context,
        MutableTimeProvider Time,
        InMemoryOpenLoopsTaskStore TaskStore,
        OpenLoopsTaskApplication Application,
        OpenLoopsAssistantService Assistant);

    private sealed class MutableTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;

        public void Advance(TimeSpan duration) => now += duration;
    }

    private sealed class AtomicProposalStore
        : IProposalStore, IOpenLoopsProposalConfirmationStore
    {
        public int ConfirmationCalls { get; private set; }

        public int TransitionCalls { get; private set; }

        public ValueTask<bool> TryCreateAsync(
            Proposal proposal,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(true);

        public ValueTask<Proposal?> GetAsync(
            Guid tenantId,
            Guid proposalId,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult<Proposal?>(null);

        public ValueTask<ProposalTransitionResult> TryTransitionAsync(
            ProposalTransitionRequest request,
            CancellationToken cancellationToken)
        {
            TransitionCalls++;
            return ValueTask.FromResult(
                new ProposalTransitionResult(ProposalTransitionOutcome.Conflict, null));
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

        public Task<ProposalConfirmationResult> ConfirmAsync(
            TenantPrincipalContext context,
            Guid proposalId,
            long expectedVersion,
            string idempotencyKey,
            DateTimeOffset occurredAt,
            CancellationToken cancellationToken = default)
        {
            ConfirmationCalls++;
            return Task.FromResult(
                new ProposalConfirmationResult(
                    ProposalTransitionOutcome.Conflict,
                    null,
                    null));
        }
    }

    private sealed class CountingProposalStore : IProposalStore
    {
        public int CreateCalls { get; private set; }

        public ValueTask<bool> TryCreateAsync(
            Proposal proposal,
            CancellationToken cancellationToken)
        {
            CreateCalls++;
            return ValueTask.FromResult(true);
        }

        public ValueTask<Proposal?> GetAsync(
            Guid tenantId,
            Guid proposalId,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult<Proposal?>(null);

        public ValueTask<ProposalTransitionResult> TryTransitionAsync(
            ProposalTransitionRequest request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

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

    private sealed class FixedImportParser(
        IReadOnlyList<LocalOpenLoopsImportItem> items)
        : ILocalOpenLoopsImportParser
    {
        public ValueTask<IReadOnlyList<LocalOpenLoopsImportItem>> ParseAsync(
            LocalOpenLoopsImportRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(items);
        }
    }

    private sealed class ThrowingRecurrenceScheduler : IRecurringTaskScheduler
    {
        public DateTimeOffset? GetNextOccurrence(
            string recurrenceRule,
            DateTimeOffset dueAt,
            CancellationToken cancellationToken = default) =>
            throw new ArgumentException("Cannot plan this recurrence.");

        public RecurringTaskPlan? PlanNextOccurrence(
            RecurringTaskSchedule schedule,
            DateTimeOffset completedDueAt,
            CancellationToken cancellationToken = default) =>
            throw new ArgumentException("Cannot plan this recurrence.");

        public void ValidateRecurrence(
            RecurringTaskSchedule schedule,
            CancellationToken cancellationToken = default)
        {
        }
    }

    private sealed class FixedAuthenticationStateProvider(ClaimsPrincipal principal)
        : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(principal));
    }

    private sealed class MutableAuthenticationStateProvider(
        ClaimsPrincipal principal) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(principal));

        public void Notify(ClaimsPrincipal next)
        {
            principal = next;
            NotifyAuthenticationStateChanged(
                Task.FromResult(new AuthenticationState(principal)));
        }
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public List<RecordedRequest> Requests { get; } = [];

        public string? ErrorBody { get; init; }

        public string? StreamBody { get; init; }

        public bool FailNextImport { get; set; }

        public bool EmptyImportResponse { get; set; }

        public bool StallStream { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new(
                request.RequestUri!.AbsolutePath,
                request.Headers.TryGetValues(OpenLoopsApi.AntiforgeryHeader, out var values)
                    ? values.Single()
                    : null,
                request.Headers.TryGetValues("Cookie", out var cookies)
                    ? cookies.Single()
                    : null,
                request.Headers.Authorization?.Scheme,
                request.Headers.Authorization?.Parameter,
                body));

            if (request.RequestUri.AbsolutePath == OpenLoopsApi.AntiforgeryRoute)
            {
                var response = Json(HttpStatusCode.OK, new AntiforgeryTokenDto("test-token"));
                response.Headers.Add(
                    "Set-Cookie",
                    ".AspNetCore.Antiforgery.test=cookie-value; path=/; secure; httponly");
                return response;
            }

            if (ErrorBody is not null)
            {
                return new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent(ErrorBody),
                };
            }

            if (request.RequestUri.AbsolutePath.EndsWith(
                    "/assistant/proposals/stream",
                    StringComparison.Ordinal)
                && StreamBody is not null)
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        StreamBody,
                        System.Text.Encoding.UTF8,
                        "text/event-stream"),
                };
            }

            if (request.RequestUri.AbsolutePath.EndsWith(
                    "/assistant/proposals/stream",
                    StringComparison.Ordinal)
                && StallStream)
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StreamContent(new StalledReadStream()),
                };
            }

            var proposal = new TaskProposalDto(
                Guid.CreateVersion7(),
                1,
                "Pending",
                "open-loops.create-task",
                "tasks/new",
                "{}",
                """{"title":"Call the dentist"}""",
                new string('A', 64),
                "assistant",
                "assistant:test",
                Now.AddMinutes(10),
                new(
                    OpenLoopsPolicy.Purpose,
                    OpenLoopsPolicy.ProposeCapability,
                    true,
                    "Review required."));
            if (request.RequestUri.AbsolutePath.EndsWith("/imports/local", StringComparison.Ordinal))
            {
                if (FailNextImport)
                {
                    FailNextImport = false;
                    return new HttpResponseMessage(HttpStatusCode.BadRequest)
                    {
                        Content = new StringContent(
                            """{"code":"import-rejected","message":"Rejected."}""",
                            System.Text.Encoding.UTF8,
                            "application/json"),
                    };
                }

                if (EmptyImportResponse)
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("null", System.Text.Encoding.UTF8, "application/json"),
                    };
                }

                return Json(HttpStatusCode.OK, new LocalImportResponse([proposal], "Imported."));
            }

            return Json(HttpStatusCode.OK, new AssistantTaskResponse(proposal, "Review.", null));
        }

        private static HttpResponseMessage Json<T>(HttpStatusCode status, T value) =>
            new(status) { Content = JsonContent.Create(value) };
    }

    private sealed class StalledReadStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return 0;
        }

        public override long Seek(long offset, SeekOrigin origin) =>
            throw new NotSupportedException();

        public override void SetLength(long value) =>
            throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();

        public override void Flush()
        {
        }
    }

    private sealed record RecordedRequest(
        string Path,
        string? Antiforgery,
        string? Cookie,
        string? AuthorizationScheme,
        string? AuthorizationParameter,
        string? Body);
}
