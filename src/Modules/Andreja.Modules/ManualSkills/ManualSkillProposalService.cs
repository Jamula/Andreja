using Andreja.Modules.Identity;
using Andreja.Modules.OpenLoops;
using Andreja.Modules.Skills;
using Andreja.Platform.Contracts.Sharing;
using Andreja.Platform.Contracts.Skills;
using System.Text.Json;

namespace Andreja.Modules.ManualSkills;

public sealed class ManualSkillProposalService(ISkillHost skillHost)
{
    public async Task<SkillResult> ProposeAsync(
        TenantPrincipalContext context,
        string skillId,
        IReadOnlyDictionary<string, JsonElement> arguments,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(arguments);
        var manifest = ManualFirstPartySkills.Manifests.SingleOrDefault(
            candidate => string.Equals(
                candidate.SkillId,
                skillId,
                StringComparison.Ordinal));
        if (manifest is null)
        {
            return new(
                SkillResultStatus.Denied,
                null,
                null,
                new("skill-not-declared", "The manual skill is not registered."));
        }

        var tool = manifest.Tools.Single();
        var authorization = OpenLoopsSkill.CreateAuthorization(context);
        authorization = authorization with
        {
            UserPolicy = authorization.UserPolicy with
            {
                MaximumDisclosure = DisclosureLevel.Full,
            },
            Grant = authorization.Grant with
            {
                MaximumDisclosure = DisclosureLevel.Full,
            },
            Consent = authorization.Consent with
            {
                Terms = authorization.Consent.Terms with
                {
                    MaximumDisclosure = DisclosureLevel.Full,
                },
            },
        };
        var executionContext = new SkillExecutionContext(
            context.TenantId.Value,
            context.AppUserId.Value,
            context.PrincipalId.Value,
            context.Purpose,
            authorization);
        var invocation = new SkillInvocation(
            manifest.SkillId,
            manifest.Version,
            tool.Name,
            executionContext.TenantId,
            executionContext.AppUserId,
            executionContext.PrincipalId,
            executionContext.Purpose,
            tool.Operation,
            tool.DataClass,
            DisclosureLevel.Full,
            OpenLoopsPolicy.ResourceReference,
            arguments,
            InMemorySkillHost.ComputeManifestDigest(manifest));
        return await skillHost.InvokeAsync(
            invocation,
            executionContext,
            cancellationToken).ConfigureAwait(false);
    }
}
