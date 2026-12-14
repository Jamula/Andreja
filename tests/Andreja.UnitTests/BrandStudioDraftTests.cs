using Andreja.Modules.Brand;
using Andreja.Modules.Semantics;
using Andreja.Modules.Skills;
using Andreja.Platform.Contracts.Execution;
using Andreja.Platform.Contracts.Semantics;
using Andreja.Platform.Contracts.Sharing;
using Andreja.Platform.Contracts.Skills;
using System.Collections.Immutable;
using System.Text.Json;

namespace Andreja.UnitTests;

[TestClass]
public sealed class BrandStudioDraftTests
{
    private const string Claim = "Led a local reliability review.";
    private const string EvidenceReference = "receipt:owner-approved-source";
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
        var host = BrandStudioSkill.CreateHost(CreateEvidenceLedger());
        var context = Context();

        var result = await host.InvokeAsync(
            Invocation(context),
            context,
            CancellationToken.None);

        Assert.AreEqual(SkillResultStatus.Completed, result.Status);
        var output = result.Output
            ?? throw new AssertFailedException("The completed draft must return output.");
        Assert.AreEqual("draft-only", output.GetProperty("state").GetString());
        Assert.AreEqual(
            "not-available",
            output.GetProperty("publication").GetString());
        Assert.IsTrue(output.GetProperty("reviewRequired").GetBoolean());
        Assert.AreEqual(
            EvidenceReference,
            output.GetProperty("evidenceReference").GetString());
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
        var host = BrandStudioSkill.CreateHost(CreateEvidenceLedger());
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
        var host = BrandStudioSkill.CreateHost(CreateEvidenceLedger());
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

    [TestMethod]
    public async Task DraftRejectsUnapprovedEvidenceAndClaimMismatch()
    {
        var host = BrandStudioSkill.CreateHost(CreateEvidenceLedger());
        var context = Context();
        var invocation = Invocation(context);
        invocation = invocation with
        {
            Arguments = new Dictionary<string, JsonElement>(
                invocation.Arguments,
                StringComparer.Ordinal)
            {
                ["evidenceReference"] =
                    JsonSerializer.SerializeToElement("receipt:fabricated-source"),
            },
        };

        var result = await host.InvokeAsync(
            invocation,
            context,
            CancellationToken.None);

        Assert.AreEqual(SkillResultStatus.Invalid, result.Status);
        Assert.AreEqual("evidence-unapproved", result.Failure?.Code);
        Assert.IsNull(result.Output);
    }

    [TestMethod]
    public async Task DraftRejectsAudienceOverLimitEvenWhenWhitespaceOnly()
    {
        var host = BrandStudioSkill.CreateHost(CreateEvidenceLedger());
        var context = Context();
        var invocation = Invocation(context);
        invocation = invocation with
        {
            Arguments = new Dictionary<string, JsonElement>(
                invocation.Arguments,
                StringComparer.Ordinal)
            {
                ["audience"] = JsonSerializer.SerializeToElement(new string(' ', 201)),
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

    [TestMethod]
    public async Task DraftRequiresSummaryDisclosureBeforeReturningContent()
    {
        var host = BrandStudioSkill.CreateHost(CreateEvidenceLedger());
        var context = Context(DisclosureLevel.Existence);

        var result = await host.InvokeAsync(
            Invocation(context, DisclosureLevel.Existence),
            context,
            CancellationToken.None);

        Assert.AreEqual(SkillResultStatus.Denied, result.Status);
        Assert.AreEqual("disclosure-insufficient", result.Failure?.Code);
        Assert.IsNull(result.Output);
    }

    private static SkillExecutionContext Context(
        DisclosureLevel maximumDisclosure = DisclosureLevel.Summary) =>
        new(
            TenantId,
            AppUserId,
            PrincipalId,
            BrandStudioSkill.Purpose,
            Authorization(maximumDisclosure));

    private static SkillInvocation Invocation(
        SkillExecutionContext context,
        DisclosureLevel requestedDisclosure = DisclosureLevel.Summary) =>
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
            requestedDisclosure,
            "brand/drafts",
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["claim"] = JsonSerializer.SerializeToElement(Claim),
                ["evidenceReference"] =
                    JsonSerializer.SerializeToElement(EvidenceReference),
                ["audience"] = JsonSerializer.SerializeToElement("professional"),
            },
            InMemorySkillHost.ComputeManifestDigest(BrandStudioSkill.Manifest));

    private static ExecutionAuthorizationContext Authorization(
        DisclosureLevel maximumDisclosure)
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
            maximumDisclosure,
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
            maximumDisclosure,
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
                maximumDisclosure,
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

    private static InMemorySemanticAssertionLedger CreateEvidenceLedger()
    {
        var sourceId =
            new ProvenanceSourceId(Guid.Parse("01991c58-c7b0-7f5b-8c54-4c68ae976308"));
        var subjectId =
            new SemanticSubjectId(Guid.Parse("01991c58-c7b0-7f5b-8c54-4c68ae976309"));
        var assertionId =
            new ProfileAssertionId(Guid.Parse("01991c58-c7b0-7f5b-8c54-4c68ae976310"));
        var sourceDigest = new string('a', 64);
        var context = new SemanticRequestContext(
            new(TenantId),
            new(AppUserId),
            new(PrincipalId),
            BrandStudioSkill.Purpose);
        var ledger = new InMemorySemanticAssertionLedger();
        ledger.AppendSource(
            context,
            new(
                SemanticProfileContract.Version,
                sourceId,
                1,
                context.TenantId,
                context.AppUserId,
                context.PrincipalId,
                "owner-approved-evidence",
                EvidenceReference,
                sourceDigest,
                Now.AddMinutes(-2),
                context.PrincipalId,
                context.Purpose,
                "owner-entry",
                "1"));
        var assertion = SemanticRecordDigest.Seal(new(
            SemanticProfileContract.Version,
            assertionId,
            1,
            context.TenantId,
            context.AppUserId,
            context.PrincipalId,
            context.PrincipalId,
            subjectId,
            "and:brandClaim",
            new(
                SemanticValueKind.Text,
                Claim,
                "http://www.w3.org/2001/XMLSchema#string",
                "en",
                null),
            SemanticDataClass.BrandDraft,
            EpistemicStatus.UserStated,
            VerificationState.UserStated,
            AssertionReviewState.UserApproved,
            null,
            [new(sourceId, sourceDigest, "decisive")],
            [],
            SemanticHandlingPolicy.PrivateByDefault(
                SensitivityClass.Personal,
                [context.Purpose],
                new(
                    ExportDisposition.Include,
                    DeleteDisposition.Tombstone,
                    AuditDisposition.ContentMinimized,
                    Now.AddYears(1))),
            Now.AddMinutes(-1),
            null,
            Now.AddMinutes(-1),
            null,
            new(null, null, null),
            string.Empty,
            ImmutableDictionary<string, JsonElement>.Empty));
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            ledger.Append(context, assertion).Outcome);
        return ledger;
    }
}
