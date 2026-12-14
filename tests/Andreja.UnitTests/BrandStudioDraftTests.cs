using Andreja.Modules.Brand;
using Andreja.Modules.Skills;
using Andreja.Platform.Contracts.Execution;
using Andreja.Platform.Contracts.Sharing;
using Andreja.Platform.Contracts.Skills;
using System.Text.Json;

namespace Andreja.UnitTests;

[TestClass]
public sealed class BrandStudioDraftTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 8, 24, 18, 0, 0, TimeSpan.Zero);
    private static readonly Guid TenantId =
        Guid.Parse("01991c58-c7b0-7f5b-8c54-4c68ae976301");
    private static readonly Guid AppUserId =
        Guid.Parse("01991c58-c7b0-7f5b-8c54-4c68ae976302");
    private static readonly Guid PrincipalId =
        Guid.Parse("01991c58-c7b0-7f5b-8c54-4c68ae976303");
    private static readonly Guid AuthorityPrincipalId =
        Guid.Parse("01991c58-c7b0-7f5b-8c54-4c68ae976304");

    [TestMethod]
    public async Task DraftReturnsEvidenceReferenceForOwnerReviewWithoutPublishing()
    {
        var host = BrandStudioSkill.CreateHost();
        var context = Context();

        var result = await host.InvokeAsync(
            Invocation(context),
            context,
            CancellationToken.None);

        Assert.AreEqual(SkillResultStatus.Completed, result.Status);
        Assert.IsNotNull(result.Output);
        Assert.AreEqual("draft-only", result.Output.Value.GetProperty("state").GetString());
        Assert.AreEqual(
            "not-available",
            result.Output.Value.GetProperty("publication").GetString());
        Assert.IsTrue(result.Output.Value.GetProperty("reviewRequired").GetBoolean());
        Assert.AreEqual(
            "receipt:owner-approved-source",
            result.Output.Value.GetProperty("evidenceReference").GetString());
        Assert.AreEqual(1, BrandStudioSkill.Manifest.Tools.Count);
        Assert.AreEqual(
            ManifestApplicability.NotApplicable,
            BrandStudioSkill.Manifest.Execution.NetworkDestinations.Applicability);
        Assert.AreEqual(
            ManifestApplicability.NotApplicable,
            BrandStudioSkill.Manifest.ChannelDependencies.Applicability);
    }

    [TestMethod]
    public async Task PublishAndShareOperationsAreUndeclaredAndDenied()
    {
        var host = BrandStudioSkill.CreateHost();
        var context = Context();
        var valid = Invocation(context);

        var publishTool = await host.InvokeAsync(
            valid with
            {
                ToolName = "brand-studio.publish",
                Operation = "publish",
            },
            context,
            CancellationToken.None);
        var publishOperation = await host.InvokeAsync(
            valid with { Operation = "publish" },
            context,
            CancellationToken.None);
        var shareOperation = await host.InvokeAsync(
            valid with { Operation = "share" },
            context,
            CancellationToken.None);

        Assert.AreEqual(SkillResultStatus.Denied, publishTool.Status);
        Assert.AreEqual("tool-not-declared", publishTool.Failure?.Code);
        Assert.AreEqual(SkillResultStatus.Denied, publishOperation.Status);
        Assert.AreEqual("operation-denied", publishOperation.Failure?.Code);
        Assert.AreEqual(SkillResultStatus.Denied, shareOperation.Status);
        Assert.AreEqual("operation-denied", shareOperation.Failure?.Code);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("receipt:\nsecret-source-payload")]
    public async Task DraftRejectsMissingOrContentBearingEvidenceReferences(
        string evidenceReference)
    {
        var host = BrandStudioSkill.CreateHost();
        var context = Context();
        var invocation = Invocation(context);
        invocation = invocation with
        {
            Arguments = new Dictionary<string, JsonElement>(
                invocation.Arguments,
                StringComparer.Ordinal)
            {
                ["evidenceReference"] =
                    JsonSerializer.SerializeToElement(evidenceReference),
            },
        };

        var result = await host.InvokeAsync(
            invocation,
            context,
            CancellationToken.None);

        Assert.AreEqual(SkillResultStatus.Invalid, result.Status);
        Assert.AreEqual("invalid-draft", result.Failure?.Code);
        Assert.IsNull(result.Output);
    }

    private static SkillExecutionContext Context() =>
        new(TenantId, AppUserId, PrincipalId, BrandStudioSkill.Purpose, Authorization());

    private static SkillInvocation Invocation(SkillExecutionContext context) =>
        new(
            BrandStudioSkill.Manifest.SkillId,
            BrandStudioSkill.Manifest.Version,
            BrandStudioSkill.DraftTool,
            context.TenantId,
            context.AppUserId,
            context.PrincipalId,
            context.Purpose,
            BrandStudioSkill.Operation,
            BrandStudioSkill.DataClass,
            DisclosureLevel.Summary,
            "brand/drafts",
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["claim"] = JsonSerializer.SerializeToElement(
                    "Led a local reliability review."),
                ["evidenceReference"] =
                    JsonSerializer.SerializeToElement("receipt:owner-approved-source"),
                ["audience"] = JsonSerializer.SerializeToElement("professional"),
            },
            InMemorySkillHost.ComputeManifestDigest(BrandStudioSkill.Manifest));

    private static ExecutionAuthorizationContext Authorization()
    {
        var grantId = Guid.Parse("01991c58-c7b0-7f5b-8c54-4c68ae976305");
        var consentId = Guid.Parse("01991c58-c7b0-7f5b-8c54-4c68ae976306");
        var policy = new UserExecutionPolicy(
            Guid.Parse("01991c58-c7b0-7f5b-8c54-4c68ae976307"),
            "1",
            TenantId,
            AppUserId,
            PrincipalId,
            new HashSet<string>([BrandStudioSkill.Purpose], StringComparer.Ordinal),
            new HashSet<string>([BrandStudioSkill.Capability], StringComparer.Ordinal),
            new HashSet<string>([BrandStudioSkill.Operation], StringComparer.Ordinal),
            new HashSet<string>([BrandStudioSkill.DataClass], StringComparer.Ordinal),
            DisclosureLevel.Summary,
            Now.AddMinutes(-5),
            Now.AddMinutes(5),
            false,
            null);
        var grant = new Grant(
            grantId,
            "1",
            TenantId,
            "brand/drafts",
            BrandStudioSkill.DataClass,
            PrincipalId,
            BrandStudioSkill.Purpose,
            DisclosureLevel.Summary,
            new HashSet<string>([BrandStudioSkill.Operation], StringComparer.Ordinal),
            Now.AddMinutes(-5),
            Now.AddMinutes(5),
            false,
            null,
            consentId);
        var consent = new ConsentRecord(
            consentId,
            "1",
            grantId,
            AuthorityPrincipalId,
            PrincipalId,
            new(
                BrandStudioSkill.Purpose,
                DisclosureLevel.Summary,
                new HashSet<string>([BrandStudioSkill.Operation], StringComparer.Ordinal),
                Now.AddMinutes(-5),
                Now.AddMinutes(5)),
            [
                new(ConsentState.Offered, AuthorityPrincipalId, Now.AddMinutes(-8)),
                new(ConsentState.Accepted, PrincipalId, Now.AddMinutes(-7)),
                new(ConsentState.Active, AuthorityPrincipalId, Now.AddMinutes(-6)),
            ]);
        return new(policy, grant, consent, Now);
    }
}
