using Andreja.Platform.Contracts.Execution;
using Andreja.Platform.Contracts.Observability;
using Andreja.Platform.Contracts.Semantics;
using Andreja.Platform.Contracts.Sharing;
using Andreja.Platform.Contracts.Skills;
using Andreja.Modules.Semantics;
using System.Text.Json;

namespace Andreja.Modules.Brand;

public static class BrandStudioSkill
{
    public const string DraftTool = "brand-studio.draft";
    public const string Purpose = SemanticProfileContract.BrandDraftPurpose;
    public const string Capability = "brand-draft.propose";
    public const string Operation = "draft";
    public const string DataClass = "brand-drafts";

    public static readonly SkillManifest Manifest = new(
        "andreja.skill-manifest.v1",
        "brand-studio",
        "1.0.0",
        "Personal Brand Studio",
        "Create reviewable evidence-backed local drafts without publishing or sharing.",
        ["Brand", "Writing"],
        new("andreja.first-party", "Andreja"),
        new(
            5,
            "Implementation",
            ManifestField.NotApplicable<string>("The local draft-only skill is not deprecated."),
            ManifestField.NotApplicable<string>("No replacement is required.")),
        new([Capability], [Purpose], [DataClass], DisclosureLevel.Summary),
        new(
            ManifestExecutionMode.FirstPartyInProcess,
            [DraftTool],
            ManifestField.NotApplicable<IReadOnlyList<string>>(
                "The local draft-only skill has no network destinations."),
            ManifestField.NotApplicable<string>(
                "The local draft-only skill has no remote execution protocol.")),
        new(
            ManifestField.NotApplicable<string>("This local slice has no settings."),
            "No draft or evidence content is retained by the skill.",
            ManifestField.NotApplicable<string>(
                "The application host owns in-process resource limits.")),
        new(
            new("https://github.com/Jamula/Andreja/blob/main/docs/plan.md#personal-brand-studio-guardrails"),
            "GitHub issue #338",
            "Assistant and skills lead"),
        new(
            "1.0.0",
            ManifestField.NotApplicable<string>(
                "The local draft-only skill uses no federation protocol."),
            ["1.0.0"]),
        new(
            ManifestField.NotApplicable<string>(
                "The built-in skill ships in the application artifact."),
            ManifestField.NotApplicable<string>(
                "The local conformance slice has no separate package signature."),
            ManifestField.NotApplicable<string>(
                "Repository and application provenance cover the built-in source."),
            ManifestField.NotApplicable<string>(
                "The local conformance slice has no separate package SBOM.")),
        ManifestField.NotApplicable<IReadOnlyList<string>>(
            "Draft generation has no external channel or publishing dependency."),
        [
            new(
                DraftTool,
                "1.0.0",
                "Create an evidence-referenced local draft for owner review.",
                Operation,
                DataClass,
                DisclosureLevel.Summary,
                [
                    new("claim", ToolValueKind.Text, true),
                    new("evidenceReference", ToolValueKind.Text, true),
                    new("audience", ToolValueKind.Text, false),
                ],
                [Capability],
                [Purpose]),
        ]);

    public static ISkillHost CreateHost(
        InMemorySemanticAssertionLedger ledger,
        IControlPlaneTelemetry? telemetry = null)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        var host = new Modules.Skills.InMemorySkillHost(
            telemetry ?? NullControlPlaneTelemetry.Instance);
        host.Register(
            Manifest,
            new Dictionary<string, SkillToolHandler>(StringComparer.Ordinal)
            {
                [DraftTool] = (invocation, context, cancellationToken) =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (context.PrincipalId == Guid.Empty)
                    {
                        return ValueTask.FromResult(new SkillResult(
                            SkillResultStatus.Denied,
                            null,
                            null,
                            new("principal-required", "A principal is required.")));
                    }

                    if (context.EffectiveDisclosure
                        is not DisclosureLevel.Summary
                        and not DisclosureLevel.Full)
                    {
                        return ValueTask.FromResult(new SkillResult(
                            SkillResultStatus.Denied,
                            null,
                            null,
                            new(
                                "disclosure-insufficient",
                                "Summary disclosure is required for draft content.")));
                    }

                    var claim = invocation.Arguments["claim"].GetString();
                    var evidenceReference =
                        invocation.Arguments["evidenceReference"].GetString();
                    var audience = invocation.Arguments.TryGetValue("audience", out var audienceValue)
                        ? audienceValue.GetString()
                        : null;
                    var invalidField = ValidateDraft(claim, evidenceReference, audience);
                    if (invalidField is not null)
                    {
                        return ValueTask.FromResult(new SkillResult(
                            SkillResultStatus.Invalid,
                            null,
                            null,
                            new("invalid-draft", invalidField)));
                    }

                    var semanticContext = new SemanticRequestContext(
                        new(context.TenantId),
                        new(context.AppUserId),
                        new(context.PrincipalId),
                        Purpose);
                    if (!ledger.HasApprovedOwnerClaim(
                        semanticContext,
                        claim!,
                        evidenceReference!,
                        context.Authorization.EvaluatedAt))
                    {
                        return ValueTask.FromResult(new SkillResult(
                            SkillResultStatus.Invalid,
                            null,
                            null,
                            new(
                                "evidence-unapproved",
                                "The claim must exactly match an approved scoped source.")));
                    }

                    var output = JsonSerializer.SerializeToElement(new
                    {
                        state = "draft-only",
                        publication = "not-available",
                        reviewRequired = true,
                        claim,
                        evidenceReference,
                        audience,
                    });
                    return ValueTask.FromResult(
                        new SkillResult(SkillResultStatus.Completed, output, null, null));
                },
            });
        return host;
    }

    private static string? ValidateDraft(
        string? claim,
        string? evidenceReference,
        string? audience)
    {
        if (string.IsNullOrWhiteSpace(claim) || claim.Length > 2000)
        {
            return "The claim must contain between 1 and 2000 characters.";
        }

        if (string.IsNullOrWhiteSpace(evidenceReference)
            || evidenceReference.Length > 256
            || evidenceReference.Any(char.IsControl))
        {
            return "The evidence reference must be a bounded source identifier.";
        }

        return audience is not null && audience.Length > 200
            ? "The audience must contain at most 200 characters."
            : null;
    }
}
