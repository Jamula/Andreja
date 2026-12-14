using Andreja.Modules.Identity;
using Andreja.Modules.OpenLoops;
using Andreja.Modules.Proposals;
using Andreja.Modules.Skills;
using Andreja.Platform.Contracts.Execution;
using Andreja.Platform.Contracts.Sharing;
using Andreja.Platform.Contracts.Skills;
using System.Text.Json;

namespace Andreja.Modules.ManualSkills;

public static class ManualFirstPartySkills
{
    private const string CompleteTimestampFormat =
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK";

    public const string CalendarCommitmentsSkillId = "calendar-commitments";
    public const string FinanceAdministrationSkillId = "finance-administration";
    public const string InterestsReadingPodcastsSkillId = "interests-reading-podcasts";
    public const string RemindersSkillId = "reminders";

    private static readonly JsonSerializerOptions OutputJson = new(JsonSerializerDefaults.Web);

    private static readonly ManualSkillDefinition CalendarCommitments =
        new(
            CalendarCommitmentsSkillId,
            "Calendar and Commitments",
            "Prepare a local reviewable proposal for a commitment. No calendar is queried, synchronized, or changed.",
            "calendar-commitments.propose-commitment",
            "calendar",
            false);

    private static readonly ManualSkillDefinition FinanceAdministration =
        new(
            FinanceAdministrationSkillId,
            "Finance Administration",
            "Prepare a local reviewable bill, budget, or banking follow-up without moving money or giving financial advice.",
            "finance-administration.propose-follow-up",
            "finance-admin",
            false);

    private static readonly ManualSkillDefinition InterestsReadingPodcasts =
        new(
            InterestsReadingPodcastsSkillId,
            "Interests, Reading, and Podcasts",
            "Prepare a local reviewable queue item from a user-selected source. No source is fetched or published.",
            "interests-reading-podcasts.propose-item",
            "interests",
            false);

    private static readonly ManualSkillDefinition Reminders =
        new(
            RemindersSkillId,
            "Reminders",
            "Prepare a local reviewable single-shot reminder. No notification or external delivery is sent.",
            "reminders.propose-reminder",
            "reminder",
            true);

    public static SkillManifest CalendarCommitmentsManifest { get; } =
        CreateManifest(CalendarCommitments);

    public static SkillManifest FinanceAdministrationManifest { get; } =
        CreateManifest(FinanceAdministration);

    public static SkillManifest InterestsReadingPodcastsManifest { get; } =
        CreateManifest(InterestsReadingPodcasts);

    public static SkillManifest RemindersManifest { get; } =
        CreateManifest(Reminders);

    public static IReadOnlyList<SkillManifest> Manifests { get; } =
    [
        CalendarCommitmentsManifest,
        FinanceAdministrationManifest,
        InterestsReadingPodcastsManifest,
        RemindersManifest,
    ];

    internal static void Register(
        InMemorySkillHost host,
        OpenLoopsTaskApplication application)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(application);

        Register(host, application, CalendarCommitments, CalendarCommitmentsManifest);
        Register(host, application, FinanceAdministration, FinanceAdministrationManifest);
        Register(host, application, InterestsReadingPodcasts, InterestsReadingPodcastsManifest);
        Register(host, application, Reminders, RemindersManifest);
    }

    private static void Register(
        InMemorySkillHost host,
        OpenLoopsTaskApplication application,
        ManualSkillDefinition definition,
        SkillManifest manifest)
    {
        host.Register(
            manifest,
            new Dictionary<string, SkillToolHandler>(StringComparer.Ordinal)
            {
                [definition.ToolName] = CreateHandler(application, definition),
            });
    }

    private static SkillToolHandler CreateHandler(
        OpenLoopsTaskApplication application,
        ManualSkillDefinition definition) =>
        async (invocation, context, cancellationToken) =>
        {
            if (context.EffectiveDisclosure != DisclosureLevel.Full)
            {
                return new(
                    SkillResultStatus.Denied,
                    null,
                    null,
                    new(
                        "full-disclosure-required",
                        "Exact proposal review requires full disclosure authorization."));
            }

            if (!string.Equals(
                    invocation.ResourceReference,
                    OpenLoopsPolicy.ResourceReference,
                    StringComparison.Ordinal))
            {
                return new(
                    SkillResultStatus.Denied,
                    null,
                    null,
                    new(
                        "resource-reference-mismatch",
                        "The manual skill is restricted to the Open Loops task collection."));
            }

            var requestedTitle = invocation.Arguments["title"].GetString();
            var requestedSourceReference =
                invocation.Arguments["sourceReference"].GetString();
            if (string.IsNullOrWhiteSpace(requestedTitle)
                || string.IsNullOrWhiteSpace(requestedSourceReference))
            {
                return Invalid(
                    "required-input",
                    "A title and source reference are required.");
            }

            var title = requestedTitle.Trim();
            var sourceReference = requestedSourceReference.Trim();
            DateTimeOffset? dueAt = null;
            if (invocation.Arguments.TryGetValue("dueAt", out var dueAtValue)
                && !string.IsNullOrWhiteSpace(dueAtValue.GetString()))
            {
                if (!TryParseCompleteTimestamp(
                        dueAtValue.GetString(),
                        out var parsedDueAt))
                {
                    return Invalid(
                        "invalid-due-date",
                        "The proposed date is invalid.");
                }

                dueAt = parsedDueAt;
            }
            else if (definition.RequiresDueAt)
            {
                return Invalid(
                    "due-date-required",
                    "A reminder time is required.");
            }

            var details = invocation.Arguments.TryGetValue("details", out var detailsValue)
                ? detailsValue.GetString()
                : null;
            var identity = new TenantPrincipalContext(
                new(context.TenantId),
                new(context.AppUserId),
                new(context.PrincipalId),
                context.Purpose);
            Andreja.Platform.Contracts.Proposals.Proposal proposal;
            try
            {
                proposal = await application.ProposeManualSkillAsync(
                    identity,
                    new(
                        title,
                        details,
                        dueAt,
                        ["manual", definition.Tag]),
                    definition.SkillId,
                    sourceReference,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (ArgumentException)
            {
                return Invalid(
                    "invalid-proposal",
                    "The proposed item is invalid.");
            }
            catch (IdentityAccessDeniedException)
            {
                return new(
                    SkillResultStatus.Denied,
                    null,
                    null,
                    new(
                        "authorization-denied",
                        "The proposal is not authorized for this tenant or principal."));
            }
            catch (ProposalPersistenceException)
            {
                return new(
                    SkillResultStatus.Failed,
                    null,
                    null,
                    new(
                        "proposal-persistence-failed",
                        "The local proposal could not be persisted."));
            }

            var summary = dueAt is { } proposedTime
                ? $"{definition.DisplayName}: review '{title}' for {proposedTime:O}. "
                    + "Confirming creates a local Open Loops task; no external action will run."
                : $"{definition.DisplayName}: review '{title}'. "
                    + "Confirming creates a local Open Loops task; no external action will run.";
            var output = new ManualSkillProposalOutput(
                "andreja.manual-skill-proposal.v1",
                definition.SkillId,
                proposal.ProposalId,
                title,
                sourceReference,
                summary,
                true,
                "Owners can delete unconfirmed manual proposals before they expire. Deleting a confirmed task replaces its proposal content with a tombstone; confirmed tasks also use tenant/principal-scoped export controls.",
                "No provider call, connector, account activation, money movement, publication, notification, or external action is performed.");
            return new(
                SkillResultStatus.Proposed,
                JsonSerializer.SerializeToElement(output, OutputJson),
                proposal,
                null);
        };

    private static bool TryParseCompleteTimestamp(
        string? value,
        out DateTimeOffset timestamp)
    {
        if (string.IsNullOrWhiteSpace(value)
            || !HasExplicitOffset(value)
            || !DateTimeOffset.TryParseExact(
                value,
                CompleteTimestampFormat,
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None,
                out timestamp))
        {
            timestamp = default;
            return false;
        }

        return true;
    }

    private static bool HasExplicitOffset(string value)
    {
        if (value.EndsWith('Z'))
        {
            return true;
        }

        if (value.Length < 6)
        {
            return false;
        }

        var offset = value.Length - 6;
        return value[offset] is '+' or '-'
            && char.IsAsciiDigit(value[offset + 1])
            && char.IsAsciiDigit(value[offset + 2])
            && value[offset + 3] == ':'
            && char.IsAsciiDigit(value[offset + 4])
            && char.IsAsciiDigit(value[offset + 5]);
    }

    private static SkillManifest CreateManifest(ManualSkillDefinition definition) =>
        new(
            "andreja.skill-manifest.v1",
            definition.SkillId,
            "1.0.0",
            definition.DisplayName,
            definition.Description,
            ["Productivity", definition.DisplayName],
            new("andreja.first-party", "Andreja"),
            new(
                5,
                "Implementation",
                ManifestField.NotApplicable<string>("This active first-party skill is not deprecated."),
                ManifestField.NotApplicable<string>("No replacement is required for an active skill.")),
            new(
                [OpenLoopsPolicy.ProposeCapability],
                [OpenLoopsPolicy.Purpose],
                [OpenLoopsPolicy.TaskDataClass],
                DisclosureLevel.Full),
            new(
                ManifestExecutionMode.FirstPartyInProcess,
                [definition.ToolName],
                ManifestField.NotApplicable<IReadOnlyList<string>>(
                    "The in-process first-party skill has no network destinations."),
                ManifestField.NotApplicable<string>(
                    "The in-process first-party skill uses no remote execution protocol.")),
            new(
                ManifestField.NotApplicable<string>(
                    "This proposal-only skill has no skill-specific settings schema."),
                "The skill retains no independent content. Owners can delete pending manual proposals, pending proposals expire, and confirmed task deletion redacts the proposal through a content-free tombstone.",
                ManifestField.NotApplicable<string>(
                    "First-party in-process resource limits are enforced by the application host.")),
            new(
                new("https://github.com/Jamula/Andreja/issues/337"),
                "GitHub issue #337",
                "First-party Skills and Developer Ecosystem"),
            new(
                "1.0.0",
                ManifestField.NotApplicable<string>(
                    "The local proposal skill does not use a federation protocol."),
                ["1.0.0"]),
            new(
                ManifestField.NotApplicable<string>(
                    "The built-in skill ships in the application artifact, not a separate package."),
                ManifestField.NotApplicable<string>(
                    "The built-in skill is covered by the signed application release."),
                ManifestField.NotApplicable<string>(
                    "Repository and application release provenance cover the built-in source."),
                ManifestField.NotApplicable<string>(
                    "The built-in skill has no separate package SBOM.")),
            ManifestField.NotApplicable<IReadOnlyList<string>>(
                "This manual proposal skill has no channel dependency."),
            [
                new(
                    definition.ToolName,
                    "1.0.0",
                    definition.Description,
                    OpenLoopsPolicy.ProposeOperation,
                    OpenLoopsPolicy.TaskDataClass,
                    DisclosureLevel.Full,
                    [
                        new("title", ToolValueKind.Text, true),
                        new("details", ToolValueKind.Text, false),
                        new("sourceReference", ToolValueKind.Text, true),
                        new("dueAt", ToolValueKind.Text, definition.RequiresDueAt),
                    ],
                    [OpenLoopsPolicy.ProposeCapability],
                    [OpenLoopsPolicy.Purpose]),
            ]);

    private static SkillResult Invalid(string code, string message) =>
        new(
            SkillResultStatus.Invalid,
            null,
            null,
            new(code, message));

    private sealed record ManualSkillDefinition(
        string SkillId,
        string DisplayName,
        string Description,
        string ToolName,
        string Tag,
        bool RequiresDueAt);

    private sealed record ManualSkillProposalOutput(
        string SchemaVersion,
        string SkillId,
        Guid ProposalId,
        string Title,
        string SourceReference,
        string AccessibleSummary,
        bool RequiresConfirmation,
        string PersistenceBoundary,
        string ExternalActionBoundary);
}
