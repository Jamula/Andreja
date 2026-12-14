using Andreja.Modules.Semantics;
using Andreja.Platform.Contracts.Semantics;
using System.Collections.Immutable;
using System.Text.Json;

namespace Andreja.UnitTests;

[TestClass]
public sealed class SemanticAssertionConformanceTests
{
    private static readonly DateTimeOffset RecordedAt =
        new(2026, 8, 24, 18, 0, 0, TimeSpan.Zero);
    private static readonly SemanticTenantId TenantId =
        new(Guid.Parse("018f0000-0000-7000-8000-000000000001"));
    private static readonly SemanticAppUserId AppUserId =
        new(Guid.Parse("018f0000-0000-7000-8000-000000000002"));
    private static readonly SemanticPrincipalId PrincipalId =
        new(Guid.Parse("018f0000-0000-7000-8000-000000000003"));
    private static readonly SemanticSubjectId SubjectId =
        new(Guid.Parse("018f0000-0000-7000-8000-000000000004"));
    private static readonly ProvenanceSourceId SourceId =
        new(Guid.Parse("018f0000-0000-7000-8000-000000000005"));
    private static readonly ProfileAssertionId AssertionId =
        new(Guid.Parse("018f0000-0000-7000-8000-000000000006"));
    private static readonly string SourceDigest = new('a', 64);
    private static readonly string TamperedDigest = new('b', 64);
    private const string Purpose = "task-management";

    [TestMethod]
    public void ContractRoundTripsWithoutCollapsingTypedIdentityOrExtensions()
    {
        var assertion = CreateAssertion();
        var json = JsonSerializer.Serialize(assertion);
        var roundTrip = JsonSerializer.Deserialize<ProfileAssertion>(json);

        Assert.IsNotNull(roundTrip);
        Assert.AreEqual(assertion.TenantId, roundTrip.TenantId);
        Assert.AreEqual(assertion.AppUserId, roundTrip.AppUserId);
        Assert.AreEqual(assertion.PrincipalId, roundTrip.PrincipalId);
        Assert.AreEqual(assertion.CreatedByPrincipalId, roundTrip.CreatedByPrincipalId);
        Assert.AreEqual(assertion.RecordDigest, roundTrip.RecordDigest);
        Assert.AreEqual(
            "bounded-extension-value",
            roundTrip.Extensions["https://skills.example.invalid/ns#bounded"].GetString());
    }

    [TestMethod]
    public void JsonLdProjectionMatchesPinnedFixture()
    {
        var ledger = CreateLedger();
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            ledger.Append(Context(), CreateAssertion()).Outcome);
        var package = ledger.Export(
            Context(),
            "tenant-local-1",
            RecordedAt.AddHours(1));

        var actual = SemanticJsonLdSerializer.Serialize(package, indented: true);
        var fixturePath = Path.Join(
            AppContext.BaseDirectory,
            "Fixtures",
            "semantic-profile-v1.jsonld");
        using var expectedDocument = JsonDocument.Parse(File.ReadAllText(fixturePath));
        using var actualDocument = JsonDocument.Parse(actual);

        Assert.IsTrue(JsonElement.DeepEquals(
            expectedDocument.RootElement,
            actualDocument.RootElement));
        Assert.Contains("\"@context\"", actual, StringComparison.Ordinal);
        Assert.DoesNotContain("credential", actual, StringComparison.OrdinalIgnoreCase);
    }

    [TestMethod]
    public void ConflictingAssertionsCoexistUntilExplicitCorrectionOrRetraction()
    {
        var ledger = CreateLedger();
        var morning = CreateAssertion();
        var afternoon = CreateAssertion(
            ProfileAssertionId.New(),
            lexicalValue: "afternoon");
        Assert.AreEqual(SemanticEvaluationOutcome.Allowed, ledger.Append(Context(), morning).Outcome);
        Assert.AreEqual(SemanticEvaluationOutcome.Allowed, ledger.Append(Context(), afternoon).Outcome);
        Assert.AreEqual(
            2,
            ledger.FindActiveAt(
                Context(),
                SubjectId,
                "and:preferredTime",
                RecordedAt.AddMinutes(2)).Count);

        var correction = CreateAssertion(
            ProfileAssertionId.New(),
            lexicalValue: "early-morning",
            lineage: new(morning.AssertionId, morning.AssertionId, null));
        var corrected = ledger.Correct(
            Change(morning),
            correction);
        var retracted = ledger.Retract(Change(afternoon));

        Assert.AreEqual(SemanticEvaluationOutcome.Allowed, corrected.Outcome);
        Assert.AreEqual(SemanticEvaluationOutcome.Allowed, retracted.Outcome);
        var active = Assert.ContainsSingle(
            ledger.FindActiveAt(
                Context(),
                SubjectId,
                "and:preferredTime",
                RecordedAt.AddMinutes(2)));
        Assert.AreEqual("early-morning", active.Value.LexicalValue);
        Assert.IsTrue(ledger.Audit.Any(item => item.Action == AssertionLifecycleAction.Corrected));
        Assert.IsTrue(ledger.Audit.Any(item => item.Action == AssertionLifecycleAction.Superseded));
        Assert.IsTrue(ledger.Audit.Any(item => item.Action == AssertionLifecycleAction.Retracted));
    }

    [TestMethod]
    [DataRow("corrects")]
    [DataRow("supersedes")]
    [DataRow("retracts")]
    public void RawAppendRejectsForgedLineage(string lineageKind)
    {
        var ledger = CreateLedger();
        var original = CreateAssertion();
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            ledger.Append(Context(), original).Outcome);
        var lineage = lineageKind switch
        {
            "corrects" => new AssertionLineage(original.AssertionId, null, null),
            "supersedes" => new AssertionLineage(null, original.AssertionId, null),
            "retracts" => new AssertionLineage(null, null, original.AssertionId),
            _ => throw new ArgumentOutOfRangeException(nameof(lineageKind)),
        };
        var forged = CreateAssertion(ProfileAssertionId.New(), lineage: lineage);

        var result = ledger.Append(Context(), forged);

        Assert.AreEqual(SemanticEvaluationOutcome.Invalid, result.Outcome);
        Assert.AreEqual("raw-lineage-not-allowed", result.Reason);
        Assert.AreEqual(
            original.AssertionId,
            Assert.ContainsSingle(
                ledger.FindActiveAt(
                    Context(),
                    SubjectId,
                    original.Predicate,
                    RecordedAt.AddMinutes(2))).AssertionId);
    }

    [TestMethod]
    public void DuplicateCorrectionRetiresPredecessorExactlyOnce()
    {
        var ledger = CreateLedger();
        var original = CreateAssertion();
        var correction = CreateCorrection(original, "early-morning");
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            ledger.Append(Context(), original).Outcome);

        var first = ledger.Correct(Change(original), correction);
        var duplicate = ledger.Correct(Change(original), correction);

        Assert.AreEqual(SemanticEvaluationOutcome.Allowed, first.Outcome);
        Assert.AreEqual(SemanticEvaluationOutcome.NotFound, duplicate.Outcome);
        Assert.AreEqual(
            correction.AssertionId,
            Assert.ContainsSingle(
                ledger.FindActiveAt(
                    Context(),
                    SubjectId,
                    original.Predicate,
                    RecordedAt.AddMinutes(2))).AssertionId);
        Assert.AreEqual(
            1,
            ledger.Audit.Count(entry =>
                entry.AssertionId == original.AssertionId
                && entry.Action == AssertionLifecycleAction.Superseded));
    }

    [TestMethod]
    public async Task ConcurrentCorrectionsCreateExactlyOneActiveSuccessor()
    {
        var ledger = CreateLedger();
        var original = CreateAssertion();
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            ledger.Append(Context(), original).Outcome);
        var corrections = Enumerable.Range(0, 16)
            .Select(index => CreateCorrection(original, $"corrected-{index}"))
            .ToArray();
        using var start = new ManualResetEventSlim();
        var operations = corrections.Select(correction => Task.Run(() =>
        {
            start.Wait();
            return ledger.Correct(Change(original), correction);
        })).ToArray();

        start.Set();
        var results = await Task.WhenAll(operations);

        var winners = results
            .Where(result => result.Outcome == SemanticEvaluationOutcome.Allowed)
            .ToArray();
        Assert.AreEqual(1, winners.Length);
        var winner = winners[0];
        Assert.AreEqual(
            15,
            results.Count(result => result.Outcome == SemanticEvaluationOutcome.NotFound));
        Assert.AreEqual(
            winner.Assertion!.AssertionId,
            Assert.ContainsSingle(
                ledger.FindActiveAt(
                    Context(),
                    SubjectId,
                    original.Predicate,
                    RecordedAt.AddMinutes(2))).AssertionId);
    }

    [TestMethod]
    public void CorrectionRejectsInactiveCrossScopeAndCyclicPredecessors()
    {
        var inactiveLedger = CreateLedger();
        var inactive = CreateAssertion();
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            inactiveLedger.Append(Context(), inactive).Outcome);
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            inactiveLedger.Retract(Change(inactive)).Outcome);
        Assert.AreEqual(
            SemanticEvaluationOutcome.NotFound,
            inactiveLedger.Correct(
                Change(inactive),
                CreateCorrection(inactive, "inactive-correction")).Outcome);

        var crossScopeLedger = CreateLedger();
        var original = CreateAssertion();
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            crossScopeLedger.Append(Context(), original).Outcome);
        var wrongContext = Context() with { PrincipalId = SemanticPrincipalId.New() };
        Assert.AreEqual(
            SemanticEvaluationOutcome.Denied,
            crossScopeLedger.Correct(
                Change(original) with { Context = wrongContext },
                CreateCorrection(original, "cross-scope")).Outcome);
        var wrongScopeSuccessor = SemanticRecordDigest.Seal(
            CreateCorrection(original, "wrong-successor-scope") with
            {
                TenantId = SemanticTenantId.New(),
            });
        Assert.AreEqual(
            SemanticEvaluationOutcome.Invalid,
            crossScopeLedger.Correct(
                Change(original),
                wrongScopeSuccessor).Outcome);

        var cycle = CreateCorrection(original, "cycle") with
        {
            AssertionId = original.AssertionId,
        };
        cycle = SemanticRecordDigest.Seal(cycle);
        var cycleResult = crossScopeLedger.Correct(Change(original), cycle);
        Assert.AreEqual(SemanticEvaluationOutcome.Invalid, cycleResult.Outcome);
        Assert.AreEqual("invalid-correction-cycle", cycleResult.Reason);
        Assert.AreEqual(
            original.AssertionId,
            Assert.ContainsSingle(
                crossScopeLedger.FindActiveAt(
                    Context(),
                    SubjectId,
                    original.Predicate,
                    RecordedAt.AddMinutes(2))).AssertionId);
    }

    [TestMethod]
    [DataRow("and:preferredTime")]
    [DataRow("https://schema.org/startDate")]
    [DataRow("http://www.w3.org/ns/prov#value")]
    [DataRow("urn:example:preferred-time")]
    public void PredicateValidationAcceptsPinnedAndApprovedAbsoluteIris(string predicate)
    {
        var ledger = CreateLedger();

        var result = ledger.Append(Context(), CreateAssertion(predicate: predicate));

        Assert.AreEqual(SemanticEvaluationOutcome.Allowed, result.Outcome);
    }

    [TestMethod]
    [DataRow("and:")]
    [DataRow("and:bad term")]
    [DataRow("and:term:extra")]
    [DataRow("relative/path")]
    [DataRow("unknown:predicate")]
    [DataRow("javascript:alert(1)")]
    [DataRow(" https://schema.org/startDate")]
    [DataRow("https://example.invalid/bad path")]
    [DataRow("and:term\ninjected")]
    public void PredicateValidationRejectsUnsafeOrUnknownIris(string predicate)
    {
        var ledger = CreateLedger();
        var assertion = CreateAssertion(predicate: predicate);

        var result = ledger.Append(Context(), assertion);

        Assert.AreEqual(SemanticEvaluationOutcome.Invalid, result.Outcome);
        Assert.AreEqual("invalid-predicate", result.Reason);
        var package = new SemanticExportPackage(
            SemanticProfileContract.Version,
            SemanticProfileContract.JsonLdContextVersion,
            "tenant-local-1",
            RecordedAt,
            [assertion],
            [CreateSource()],
            [],
            []);
        Assert.ThrowsExactly<ArgumentException>(() =>
            SemanticJsonLdSerializer.Serialize(package));
    }

    [TestMethod]
    [DataRow("tenant", "tenant-denied")]
    [DataRow("user", "app-user-denied")]
    [DataRow("principal", "principal-denied")]
    [DataRow("purpose", "purpose-denied")]
    public void OwnershipAndPurposeMismatchesFailClosed(string mismatch, string reason)
    {
        var ledger = CreateLedger();
        var assertion = CreateAssertion();
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            ledger.Append(Context(), assertion).Outcome);
        var context = mismatch switch
        {
            "tenant" => Context() with { TenantId = SemanticTenantId.New() },
            "user" => Context() with { AppUserId = SemanticAppUserId.New() },
            "principal" => Context() with { PrincipalId = SemanticPrincipalId.New() },
            "purpose" => Context() with { Purpose = "unapproved-purpose" },
            _ => throw new ArgumentOutOfRangeException(nameof(mismatch)),
        };

        var result = ledger.Evaluate(new(
            context,
            assertion.AssertionId,
            assertion.Version,
            SemanticUseKind.OwnerRead,
            SemanticExposureLevel.Full,
            RecordedAt));

        Assert.AreEqual(SemanticEvaluationOutcome.Denied, result.Outcome);
        Assert.AreEqual(reason, result.Reason);
        Assert.IsNull(result.Assertion);
    }

    [TestMethod]
    public void ExposureUsesTheLeastAllowedLevelAndDefaultsPrivate()
    {
        var ledger = CreateLedger();
        var privateAssertion = CreateAssertion();
        Assert.AreEqual(
            SemanticExposureLevel.Denied,
            privateAssertion.Handling.ModelExposure);
        Assert.AreEqual(
            SemanticExposureLevel.Denied,
            privateAssertion.Handling.Sharing);
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            ledger.Append(Context(), privateAssertion).Outcome);

        var denied = ledger.Evaluate(new(
            Context(),
            privateAssertion.AssertionId,
            1,
            SemanticUseKind.Model,
            SemanticExposureLevel.Full,
            RecordedAt));
        Assert.AreEqual(SemanticEvaluationOutcome.Denied, denied.Outcome);

        var summaryAssertion = CreateAssertion(
            ProfileAssertionId.New(),
            handling: CreateHandling() with
            {
                ModelExposure = SemanticExposureLevel.Summary,
            });
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            ledger.Append(Context(), summaryAssertion).Outcome);
        var reduced = ledger.Evaluate(new(
            Context(),
            summaryAssertion.AssertionId,
            1,
            SemanticUseKind.Model,
            SemanticExposureLevel.Full,
            RecordedAt));
        Assert.AreEqual(SemanticExposureLevel.Summary, reduced.EffectiveExposure);
    }

    [TestMethod]
    public void SensitiveInferenceIsAReviewableHypothesisAndNotExportedByDefault()
    {
        var ledger = CreateLedger();
        var hypothesis = CreateAssertion(
            ProfileAssertionId.New(),
            epistemicStatus: EpistemicStatus.Inferred,
            verificationState: VerificationState.Unverified,
            reviewState: AssertionReviewState.PendingUserReview,
            confidence: new(0.64m, "bounded-rule", "1", "Two cited inputs matched."),
            handling: CreateHandling(
                SensitivityClass.Sensitive,
                ExportDisposition.Include));
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            ledger.Append(Context(), hypothesis).Outcome);

        var defaultExport = ledger.Export(
            Context(),
            "tenant-local-1",
            RecordedAt.AddMinutes(1));
        var explicitExport = ledger.Export(
            Context(),
            "tenant-local-1",
            RecordedAt.AddMinutes(2),
            new(IncludeSensitiveInferences: true));

        Assert.IsEmpty(defaultExport.Assertions);
        Assert.ContainsSingle(explicitExport.Assertions);
        Assert.AreEqual(EpistemicStatus.Inferred, explicitExport.Assertions[0].EpistemicStatus);
        Assert.AreEqual(
            AssertionReviewState.PendingUserReview,
            explicitExport.Assertions[0].ReviewState);
    }

    [TestMethod]
    public void TemporalBoundariesExcludeFutureExpiredAndRetentionExpiredAssertions()
    {
        var futureLedger = CreateLedger();
        var future = CreateAssertion(
            validFrom: RecordedAt.AddMinutes(5),
            validTo: RecordedAt.AddMinutes(15));
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            futureLedger.Append(Context(), future).Outcome);
        Assert.AreEqual(
            SemanticEvaluationOutcome.NotFound,
            futureLedger.Evaluate(Use(
                future,
                SemanticUseKind.OwnerRead,
                RecordedAt)).Outcome);
        Assert.IsEmpty(futureLedger.FindActiveAt(
            Context(),
            SubjectId,
            future.Predicate,
            RecordedAt));
        var validFrom = future.ValidFrom
            ?? throw new AssertFailedException("The future assertion needs ValidFrom.");
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            futureLedger.Evaluate(Use(
                future,
                SemanticUseKind.OwnerRead,
                validFrom)).Outcome);
        Assert.ContainsSingle(futureLedger.FindActiveAt(
            Context(),
            SubjectId,
            future.Predicate,
            validFrom));
        var futureDerived = CreateAssertion(
            ProfileAssertionId.New(),
            lexicalValue: "future-derived",
            epistemicStatus: EpistemicStatus.Inferred,
            verificationState: VerificationState.Unverified,
            reviewState: AssertionReviewState.PendingUserReview,
            confidence: new(0.5m, "bounded-rule", "1", "Derived from future input."),
            derivedFrom: [future.AssertionId]);
        var futureGrandchild = CreateAssertion(
            ProfileAssertionId.New(),
            lexicalValue: "future-grandchild",
            epistemicStatus: EpistemicStatus.Inferred,
            verificationState: VerificationState.Unverified,
            reviewState: AssertionReviewState.PendingUserReview,
            confidence: new(0.5m, "bounded-rule", "1", "Transitively derived."),
            derivedFrom: [futureDerived.AssertionId]);
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            futureLedger.Append(Context(), futureDerived).Outcome);
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            futureLedger.Append(Context(), futureGrandchild).Outcome);
        Assert.AreEqual(
            SemanticEvaluationOutcome.NotFound,
            futureLedger.Evaluate(Use(
                futureGrandchild,
                SemanticUseKind.OwnerRead,
                RecordedAt)).Outcome);
        Assert.IsEmpty(futureLedger.Export(
            Context(),
            "tenant-local-1",
            RecordedAt).Assertions);

        var validityLedger = CreateLedger();
        var validity = CreateAssertion(validTo: RecordedAt.AddMinutes(10));
        var validTo = validity.ValidTo
            ?? throw new AssertFailedException("The validity assertion needs ValidTo.");
        var dependant = CreateAssertion(
            ProfileAssertionId.New(),
            lexicalValue: "derived",
            epistemicStatus: EpistemicStatus.Inferred,
            verificationState: VerificationState.Unverified,
            reviewState: AssertionReviewState.PendingUserReview,
            confidence: new(0.5m, "bounded-rule", "1", "Derived from cited input."),
            derivedFrom: [validity.AssertionId]);
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            validityLedger.Append(Context(), validity).Outcome);
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            validityLedger.Append(Context(), dependant).Outcome);
        Assert.AreEqual(
            SemanticEvaluationOutcome.NotFound,
            validityLedger.Evaluate(Use(
                validity,
                SemanticUseKind.OwnerRead,
                validTo)).Outcome);
        Assert.AreEqual(
            SemanticEvaluationOutcome.NotFound,
            validityLedger.Evaluate(Use(
                dependant,
                SemanticUseKind.OwnerRead,
                validTo)).Outcome);
        Assert.IsEmpty(validityLedger.Export(
            Context(),
            "tenant-local-1",
            validTo).Assertions);

        var retentionLedger = CreateLedger();
        var retention = CreateAssertion(
            lexicalValue: "PRIVATE-RETENTION-CONTENT",
            handling: CreateHandling(retainUntil: RecordedAt.AddMinutes(10)));
        var retainUntil = retention.Handling.Retention.RetainUntil
            ?? throw new AssertFailedException("The retention assertion needs RetainUntil.");
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            retentionLedger.Append(Context(), retention).Outcome);
        Assert.AreEqual(
            SemanticEvaluationOutcome.NotFound,
            retentionLedger.Evaluate(Use(
                retention,
                SemanticUseKind.OwnerRead,
                retainUntil)).Outcome);
        var purgeAudit = retentionLedger.Audit.Single(entry =>
            entry.AssertionId == retention.AssertionId
            && entry.Action == AssertionLifecycleAction.Deleted);
        Assert.AreEqual("retention-expired", purgeAudit.ReasonCode);
        Assert.AreEqual(
            SemanticEvaluationOutcome.NotFound,
            retentionLedger.Delete(Change(
                retention,
                occurredAt: retainUntil)).Outcome);
        var retentionExport = retentionLedger.Export(
            Context(),
            "tenant-local-1",
            retainUntil.AddMinutes(1));
        Assert.ContainsSingle(retentionExport.Tombstones);
        Assert.DoesNotContain(
            "PRIVATE-RETENTION-CONTENT",
            JsonSerializer.Serialize(retentionExport),
            StringComparison.Ordinal);

        var profilePurpose = SemanticProfileContract.PersonalProfilePurpose;
        var brandPurpose = SemanticProfileContract.BrandDraftPurpose;
        var crossPurposeLedger = CreateLedger(profilePurpose);
        var brandSourceId = new ProvenanceSourceId(Guid.CreateVersion7());
        crossPurposeLedger.AppendSource(
            Context(brandPurpose),
            CreateSource(
                purpose: brandPurpose,
                sourceId: brandSourceId));
        var profileInput = CreateAssertion(
            validTo: RecordedAt.AddMinutes(10),
            handling: CreateHandling(purposes: [profilePurpose]));
        var brandDerived = CreateAssertion(
            ProfileAssertionId.New(),
            lexicalValue: "brand proposal",
            epistemicStatus: EpistemicStatus.Inferred,
            verificationState: VerificationState.Unverified,
            reviewState: AssertionReviewState.PendingUserReview,
            confidence: new(0.5m, "bounded-rule", "1", "Derived for a draft."),
            handling: CreateHandling(purposes: [brandPurpose]),
            derivedFrom: [profileInput.AssertionId],
            sourceId: brandSourceId);
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            crossPurposeLedger.Append(Context(profilePurpose), profileInput).Outcome);
        var crossPurposeResult =
            crossPurposeLedger.Append(Context(brandPurpose), brandDerived);
        Assert.AreEqual(
            SemanticEvaluationOutcome.Invalid,
            crossPurposeResult.Outcome);
        Assert.AreEqual("invalid-derivation", crossPurposeResult.Reason);
    }

    [TestMethod]
    public void OwnerInspectionShowsMinimumSourceMetadataOnlyAtFullDisclosure()
    {
        var ledger = CreateLedger();
        var assertion = CreateAssertion();
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            ledger.Append(Context(), assertion).Outcome);

        var full = ledger.InspectOwner(Use(
            assertion,
            SemanticUseKind.OwnerRead,
            RecordedAt,
            SemanticExposureLevel.Full));
        var summary = ledger.InspectOwner(Use(
            assertion,
            SemanticUseKind.OwnerRead,
            RecordedAt,
            SemanticExposureLevel.Summary));
        var wrongScope = ledger.InspectOwner(Use(
            assertion,
            SemanticUseKind.OwnerRead,
            RecordedAt,
            SemanticExposureLevel.Full,
            Context() with { PrincipalId = SemanticPrincipalId.New() }));
        var modelInspection = ledger.InspectOwner(Use(
            assertion,
            SemanticUseKind.Model,
            RecordedAt,
            SemanticExposureLevel.Full));

        var source = Assert.ContainsSingle(full.Sources);
        Assert.AreEqual(SourceId, source.SourceId);
        Assert.AreEqual("receipt:local-minimized-reference", source.SourceReference);
        Assert.AreEqual("user-entry", source.Method);
        Assert.IsEmpty(summary.Sources);
        Assert.IsNull(summary.Assertion);
        Assert.AreEqual(SemanticEvaluationOutcome.Denied, wrongScope.Outcome);
        Assert.IsEmpty(wrongScope.Sources);
        Assert.AreEqual(SemanticEvaluationOutcome.Invalid, modelInspection.Outcome);
        Assert.IsEmpty(modelInspection.Sources);
    }

    [TestMethod]
    public void SourceVisibilityIsBoundToTheCurrentPurposeForInspectionAndExport()
    {
        var alternatePurpose = SemanticProfileContract.PersonalProfilePurpose;
        var ledger = CreateLedger();
        var assertion = CreateAssertion(
            handling: CreateHandling(purposes: [Purpose, alternatePurpose]));
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            ledger.Append(Context(), assertion).Outcome);

        var alternateInspection = ledger.InspectOwner(Use(
            assertion,
            SemanticUseKind.OwnerRead,
            RecordedAt,
            context: Context(alternatePurpose)));
        var alternateExport = ledger.Export(
            Context(alternatePurpose),
            "tenant-local-1",
            RecordedAt.AddMinutes(1));

        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            alternateInspection.Outcome);
        Assert.IsEmpty(alternateInspection.Sources);
        Assert.ContainsSingle(alternateExport.Assertions);
        Assert.IsEmpty(alternateExport.Sources);
    }

    [TestMethod]
    public void InferenceAcceptanceCreatesDistinctOwnerAssertionAndDoesNotPromoteHypothesis()
    {
        var ledger = CreateLedger();
        var hypothesis = CreateAssertion(
            epistemicStatus: EpistemicStatus.Inferred,
            verificationState: VerificationState.Unverified,
            reviewState: AssertionReviewState.PendingUserReview,
            confidence: new(0.8m, "bounded-rule", "1", "Two cited inputs matched."));
        var accepted = CreateAssertion(
            ProfileAssertionId.New(),
            lineage: new(null, null, null, hypothesis.AssertionId));
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            ledger.Append(Context(), hypothesis).Outcome);

        var result = ledger.AcceptInference(Change(hypothesis), accepted);

        Assert.AreEqual(SemanticEvaluationOutcome.Allowed, result.Outcome);
        Assert.AreNotEqual(hypothesis.AssertionId, result.Assertion!.AssertionId);
        Assert.AreEqual(EpistemicStatus.UserStated, result.Assertion.EpistemicStatus);
        Assert.AreEqual(
            hypothesis.AssertionId,
            result.Assertion.Lineage.AcceptsAssertionId);
        Assert.AreEqual(
            SemanticEvaluationOutcome.NotFound,
            ledger.Evaluate(Use(
                hypothesis,
                SemanticUseKind.OwnerRead,
                RecordedAt.AddMinutes(2))).Outcome);
        Assert.IsTrue(ledger.Audit.Any(entry =>
            entry.AssertionId == hypothesis.AssertionId
            && entry.Action == AssertionLifecycleAction.InferenceAccepted));
        Assert.Contains(
            "\"and:accepts\"",
            SemanticJsonLdSerializer.Serialize(
                ledger.Export(
                    Context(),
                    "tenant-local-1",
                    RecordedAt.AddMinutes(3))),
            StringComparison.Ordinal);
    }

    [TestMethod]
    public void ExplicitExpiryRetractsAnAssertionAndItsDependants()
    {
        var ledger = CreateLedger();
        var source = CreateAssertion();
        var dependant = CreateAssertion(
            ProfileAssertionId.New(),
            lexicalValue: "derived",
            epistemicStatus: EpistemicStatus.Inferred,
            verificationState: VerificationState.Unverified,
            reviewState: AssertionReviewState.PendingUserReview,
            confidence: new(0.7m, "bounded-rule", "1", "Derived from the source."),
            derivedFrom: [source.AssertionId]);
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            ledger.Append(Context(), source).Outcome);
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            ledger.Append(Context(), dependant).Outcome);

        var result = ledger.Expire(Change(source));

        Assert.AreEqual(SemanticEvaluationOutcome.Allowed, result.Outcome);
        Assert.AreEqual(
            AssertionLifecycleAction.Expired,
            ledger.Audit.Single(entry =>
                entry.AssertionId == source.AssertionId
                && entry.Action == AssertionLifecycleAction.Expired).Action);
        Assert.AreEqual(
            SemanticEvaluationOutcome.NotFound,
            ledger.Evaluate(Use(
                dependant,
                SemanticUseKind.OwnerRead,
                RecordedAt.AddMinutes(2))).Outcome);
    }

    [TestMethod]
    public void RejectedInferenceInvalidatesDependantsAndCannotReachModelOrShare()
    {
        var ledger = CreateLedger();
        var hypothesis = CreateAssertion(
            epistemicStatus: EpistemicStatus.Inferred,
            verificationState: VerificationState.Unverified,
            reviewState: AssertionReviewState.PendingUserReview,
            confidence: new(0.8m, "bounded-rule", "1", "Two cited inputs matched."));
        var dependant = CreateAssertion(
            ProfileAssertionId.New(),
            lexicalValue: "derived",
            epistemicStatus: EpistemicStatus.Inferred,
            verificationState: VerificationState.Unverified,
            reviewState: AssertionReviewState.PendingUserReview,
            confidence: new(0.7m, "bounded-rule", "1", "Derived from the hypothesis."),
            derivedFrom: [hypothesis.AssertionId]);
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            ledger.Append(Context(), hypothesis).Outcome);
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            ledger.Append(Context(), dependant).Outcome);

        var rejected = ledger.RejectInference(Change(hypothesis));
        var model = ledger.Evaluate(Use(
            dependant,
            SemanticUseKind.Model,
            RecordedAt.AddMinutes(2)));
        var share = ledger.Evaluate(Use(
            dependant,
            SemanticUseKind.Share,
            RecordedAt.AddMinutes(2)));

        Assert.AreEqual(SemanticEvaluationOutcome.Allowed, rejected.Outcome);
        Assert.AreEqual(SemanticEvaluationOutcome.NotFound, model.Outcome);
        Assert.AreEqual(SemanticEvaluationOutcome.NotFound, share.Outcome);
        Assert.IsTrue(ledger.Audit.Any(entry =>
            entry.AssertionId == hypothesis.AssertionId
            && entry.Action == AssertionLifecycleAction.InferenceRejected));
    }

    [TestMethod]
    public void InvalidInferenceReviewTransitionsLeaveOriginalAssertionsUsable()
    {
        var ledger = CreateLedger();
        var hypothesis = CreateAssertion(
            epistemicStatus: EpistemicStatus.Inferred,
            verificationState: VerificationState.Unverified,
            reviewState: AssertionReviewState.PendingUserReview,
            confidence: new(0.8m, "bounded-rule", "1", "A reviewable hypothesis."));
        var acceptedWithoutLineage = CreateAssertion(ProfileAssertionId.New());
        var acceptedWithDifferentValue = CreateAssertion(
            ProfileAssertionId.New(),
            lexicalValue: "unrelated-value",
            lineage: new(null, null, null, hypothesis.AssertionId));
        var intermediate = CreateAssertion(
            ProfileAssertionId.New(),
            lexicalValue: "intermediate",
            epistemicStatus: EpistemicStatus.Inferred,
            verificationState: VerificationState.Unverified,
            reviewState: AssertionReviewState.PendingUserReview,
            confidence: new(0.7m, "bounded-rule", "1", "Derived from the hypothesis."),
            derivedFrom: [hypothesis.AssertionId]);
        var userAssertion = CreateAssertion(ProfileAssertionId.New());
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            ledger.Append(Context(), hypothesis).Outcome);
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            ledger.Append(Context(), intermediate).Outcome);
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            ledger.Append(Context(), userAssertion).Outcome);

        var invalidAcceptance = ledger.AcceptInference(
            Change(hypothesis),
            acceptedWithoutLineage);
        var invalidValueAcceptance = ledger.AcceptInference(
            Change(hypothesis),
            acceptedWithDifferentValue);
        var transitiveAcceptance = ledger.AcceptInference(
            Change(hypothesis),
            CreateAssertion(
                ProfileAssertionId.New(),
                lineage: new(null, null, null, hypothesis.AssertionId),
                derivedFrom: [intermediate.AssertionId]));
        var invalidRejection = ledger.RejectInference(
            Change(userAssertion));

        Assert.AreEqual(SemanticEvaluationOutcome.Invalid, invalidAcceptance.Outcome);
        Assert.AreEqual(SemanticEvaluationOutcome.Invalid, invalidValueAcceptance.Outcome);
        Assert.AreEqual(SemanticEvaluationOutcome.Invalid, transitiveAcceptance.Outcome);
        Assert.AreEqual(
            "invalid-inference-acceptance",
            invalidAcceptance.Reason);
        Assert.AreEqual(SemanticEvaluationOutcome.Invalid, invalidRejection.Outcome);
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            ledger.Evaluate(Use(
                hypothesis,
                SemanticUseKind.OwnerRead,
                RecordedAt.AddMinutes(2))).Outcome);
    }

    [TestMethod]
    public void VersionedEnumValuesPreserveExistingNumericContracts()
    {
        Assert.AreEqual(3, (int)SemanticDataClass.Task);
        Assert.AreEqual(4, (int)SemanticDataClass.Contact);
        Assert.AreEqual(4, (int)AssertionLifecycleAction.Deleted);
        Assert.AreEqual(5, (int)AssertionLifecycleAction.Exported);
        Assert.AreEqual(6, (int)AssertionLifecycleAction.AccessDenied);
    }

    [TestMethod]
    [DataRow(
        SemanticProfileContract.PersonalProfilePurpose,
        SemanticDataClass.Profile)]
    [DataRow(
        SemanticProfileContract.LifeContextPurpose,
        SemanticDataClass.LifeContext)]
    [DataRow(
        SemanticProfileContract.LifeContextPurpose,
        SemanticDataClass.Opportunity)]
    [DataRow(
        SemanticProfileContract.RelationshipsPurpose,
        SemanticDataClass.Relationship)]
    [DataRow(
        SemanticProfileContract.BrandDraftPurpose,
        SemanticDataClass.BrandDraft)]
    public void SemanticSkillPurposesAreExplicitAndRemainScopeBound(
        string purpose,
        SemanticDataClass dataClass)
    {
        var ledger = CreateLedger(purpose);
        var assertion = CreateAssertion(
            handling: CreateHandling(purposes: [purpose]),
            dataClass: dataClass);

        var result = ledger.Append(Context(purpose), assertion);

        Assert.AreEqual(SemanticEvaluationOutcome.Allowed, result.Outcome);
        Assert.AreEqual(
            SemanticEvaluationOutcome.Denied,
            ledger.Evaluate(new(
                Context(purpose) with { TenantId = SemanticTenantId.New() },
                assertion.AssertionId,
                assertion.Version,
                SemanticUseKind.OwnerRead,
                SemanticExposureLevel.Full,
                RecordedAt)).Outcome);
    }

    [TestMethod]
    [DataRow(AssertionReviewState.UserApproved)]
    [DataRow(AssertionReviewState.UserRejected)]
    public void AppendCannotPromoteOrPreRejectAnInference(
        AssertionReviewState reviewState)
    {
        var ledger = CreateLedger();
        var assertion = CreateAssertion(
            epistemicStatus: EpistemicStatus.Inferred,
            verificationState: VerificationState.Unverified,
            reviewState: reviewState,
            confidence: new(0.5m, "bounded-rule", "1", "A cited hypothesis."));

        var result = ledger.Append(Context(), assertion);

        Assert.AreEqual(SemanticEvaluationOutcome.Invalid, result.Outcome);
        Assert.AreEqual("inference-must-remain-hypothesis", result.Reason);
    }

    [TestMethod]
    public void RetractionInvalidatesDependentHypothesesTransitively()
    {
        var ledger = CreateLedger();
        var stated = CreateAssertion();
        var inferred = CreateAssertion(
            ProfileAssertionId.New(),
            lexicalValue: "suggested-time",
            epistemicStatus: EpistemicStatus.Inferred,
            verificationState: VerificationState.Unverified,
            reviewState: AssertionReviewState.PendingUserReview,
            confidence: new(0.8m, "bounded-rule", "1", "The stated preference matched."),
            derivedFrom: [stated.AssertionId]);
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            ledger.Append(Context(), stated).Outcome);
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            ledger.Append(Context(), inferred).Outcome);

        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            ledger.Retract(Change(stated)).Outcome);
        var evaluation = ledger.Evaluate(new(
            Context(),
            inferred.AssertionId,
            inferred.Version,
            SemanticUseKind.OwnerRead,
            SemanticExposureLevel.Full,
            RecordedAt.AddMinutes(2)));

        Assert.AreEqual(SemanticEvaluationOutcome.NotFound, evaluation.Outcome);
        Assert.IsTrue(ledger.Audit.Any(
            item =>
                item.AssertionId == inferred.AssertionId
                && item.ReasonCode == "input-invalidated"));
    }

    [TestMethod]
    public void DeleteRemovesContentFromSerializedAuditExportAndTombstones()
    {
        const string lexicalMarker = "PRIVATE-LEXICAL-VALUE";
        const string predicateMarker = "private-predicate-marker";
        const string sourceMarker = "receipt:PRIVATE-SOURCE-REFERENCE";
        const string evidenceMarker = "PRIVATE-EVIDENCE-TEXT";
        const string explanationMarker = "PRIVATE-CONFIDENCE-EXPLANATION";
        const string extensionMarker = "PRIVATE-EXTENSION-VALUE";
        const string reasonMarker = "PRIVATE-REASON-CONTENT";
        var ledger = new InMemorySemanticAssertionLedger();
        var source = CreateSource(sourceReference: sourceMarker);
        ledger.AppendSource(Context(), source);
        var assertion = CreateAssertion(
            lexicalValue: lexicalMarker,
            predicate: $"https://example.invalid/vocab/{predicateMarker}",
            confidence: new(1m, "user-entry", "1", explanationMarker),
            evidenceRole: evidenceMarker,
            extensionValue: extensionMarker,
            handling: CreateHandling(
                SensitivityClass.Sensitive,
                deleteDisposition: DeleteDisposition.Tombstone));
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            ledger.Append(Context(), assertion).Outcome);

        var deleted = ledger.Delete(Change(assertion, reasonMarker));
        var package = ledger.Export(
            Context(),
            "tenant-local-1",
            RecordedAt.AddHours(1));

        Assert.AreEqual(SemanticEvaluationOutcome.Allowed, deleted.Outcome);
        Assert.IsNull(deleted.Assertion);
        Assert.IsEmpty(package.Assertions);
        var tombstone = Assert.ContainsSingle(package.Tombstones);
        Assert.AreEqual(assertion.RecordDigest, tombstone.LastRecordDigest);
        var serialized = JsonSerializer.Serialize(new
        {
            LedgerAudit = ledger.Audit,
            Export = package,
            JsonLd = SemanticJsonLdSerializer.Serialize(package),
        });
        foreach (var forbidden in new[]
        {
            lexicalMarker,
            predicateMarker,
            sourceMarker,
            SourceDigest,
            evidenceMarker,
            explanationMarker,
            extensionMarker,
            reasonMarker,
        })
        {
            Assert.DoesNotContain(forbidden, serialized, StringComparison.Ordinal);
        }
    }

    [TestMethod]
    public void AdversarialPurposeIsRejectedAndNormalizedInSerializedAudit()
    {
        const string purposeMarker = "PRIVATE-PURPOSE-CONTENT";
        var adversarialPurpose = $"task-management\n{purposeMarker}";
        var ledger = CreateLedger();
        var assertion = CreateAssertion(
            handling: CreateHandling(purposes: [adversarialPurpose]));

        var result = ledger.Append(
            Context() with { Purpose = adversarialPurpose },
            assertion);
        var serialized = JsonSerializer.Serialize(ledger.Audit);

        Assert.AreEqual(SemanticEvaluationOutcome.Invalid, result.Outcome);
        Assert.AreEqual("purpose-denied", result.Reason);
        Assert.DoesNotContain(purposeMarker, serialized, StringComparison.Ordinal);
        Assert.Contains("\"Purpose\":\"invalid-purpose\"", serialized, StringComparison.Ordinal);
    }

    [TestMethod]
    public void HardDeleteDoesNotRetainTombstone()
    {
        var ledger = CreateLedger();
        var assertion = CreateAssertion(
            handling: CreateHandling(
                deleteDisposition: DeleteDisposition.HardDelete));
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            ledger.Append(Context(), assertion).Outcome);

        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            ledger.Delete(Change(assertion)).Outcome);

        Assert.IsEmpty(ledger.Export(
            Context(),
            "tenant-local-1",
            RecordedAt.AddHours(1)).Tombstones);
    }

    [TestMethod]
    [DataRow("digest", "record-digest-mismatch")]
    [DataRow("version", "unsupported-contract-version")]
    [DataRow("class", "invalid-assertion")]
    [DataRow("source-digest", "invalid-provenance")]
    [DataRow("extension", "invalid-extension")]
    public void TamperVersionUnknownClassAndProvenanceFailuresAreDeterministic(
        string mutation,
        string reason)
    {
        var ledger = CreateLedger();
        var assertion = CreateAssertion();
        assertion = mutation switch
        {
            "digest" => assertion with
            {
                RecordDigest = TamperedDigest,
            },
            "version" => SemanticRecordDigest.Seal(assertion with
            {
                ContractVersion = "99",
            }),
            "class" => SemanticRecordDigest.Seal(assertion with
            {
                DataClass = (SemanticDataClass)999,
            }),
            "source-digest" => SemanticRecordDigest.Seal(assertion with
            {
                Evidence =
                [
                    new(SourceId, TamperedDigest, "decisive"),
                ],
            }),
            "extension" => SemanticRecordDigest.Seal(assertion with
            {
                Extensions = new Dictionary<string, JsonElement>
                {
                    [SemanticProfileContract.JsonLdContextIri + "predicate"] =
                            assertion.Extensions.Values.Single(),
                }
                    .ToImmutableDictionary(StringComparer.Ordinal),
            }),
            _ => throw new ArgumentOutOfRangeException(nameof(mutation)),
        };

        var result = ledger.Append(Context(), assertion);

        Assert.AreEqual(SemanticEvaluationOutcome.Invalid, result.Outcome);
        Assert.AreEqual(reason, result.Reason);
    }

    [TestMethod]
    public async Task ConcurrentLifecycleUpdatesAllowExactlyOneWinner()
    {
        var ledger = CreateLedger();
        var assertion = CreateAssertion();
        Assert.AreEqual(
            SemanticEvaluationOutcome.Allowed,
            ledger.Append(Context(), assertion).Outcome);
        var request = Change(assertion);
        using var start = new ManualResetEventSlim();
        var operations = Enumerable.Range(0, 16).Select(_ => Task.Run(() =>
        {
            start.Wait();
            return ledger.Retract(request);
        })).ToArray();

        start.Set();
        var results = await Task.WhenAll(operations);

        Assert.AreEqual(
            1,
            results.Count(result => result.Outcome == SemanticEvaluationOutcome.Allowed));
        Assert.AreEqual(
            15,
            results.Count(result => result.Outcome == SemanticEvaluationOutcome.NotFound));
    }

    [TestMethod]
    public void ProvenanceIsAppendOnlyAndEvidenceDigestMustMatch()
    {
        var ledger = new InMemorySemanticAssertionLedger();
        var source = CreateSource();
        ledger.AppendSource(Context(), source);

        Assert.ThrowsExactly<InvalidOperationException>(() => ledger.AppendSource(Context(), source));
    }

    private static InMemorySemanticAssertionLedger CreateLedger(
        string purpose = Purpose)
    {
        var ledger = new InMemorySemanticAssertionLedger();
        ledger.AppendSource(Context(purpose), CreateSource(purpose: purpose));
        return ledger;
    }

    private static ProvenanceSource CreateSource(
        string sourceReference = "receipt:local-minimized-reference",
        string purpose = Purpose,
        ProvenanceSourceId? sourceId = null) =>
        new(
            SemanticProfileContract.Version,
            sourceId ?? SourceId,
            1,
            TenantId,
            AppUserId,
            PrincipalId,
            "interaction-receipt",
            sourceReference,
            SourceDigest,
            RecordedAt.AddMinutes(-1),
            PrincipalId,
            purpose,
            "user-entry",
            "1");

    private static ProfileAssertion CreateAssertion(
        ProfileAssertionId? assertionId = null,
        string lexicalValue = "morning",
        EpistemicStatus epistemicStatus = EpistemicStatus.UserStated,
        VerificationState verificationState = VerificationState.UserStated,
        AssertionReviewState reviewState = AssertionReviewState.UserApproved,
        AssertionConfidence? confidence = null,
        SemanticHandlingPolicy? handling = null,
        AssertionLineage? lineage = null,
        IEnumerable<ProfileAssertionId>? derivedFrom = null,
        string predicate = "and:preferredTime",
        string evidenceRole = "decisive",
        string extensionValue = "bounded-extension-value",
        DateTimeOffset? validFrom = null,
        DateTimeOffset? validTo = null,
        SemanticDataClass dataClass = SemanticDataClass.Preference,
        ProvenanceSourceId? sourceId = null)
    {
        using var extension = JsonDocument.Parse(JsonSerializer.Serialize(extensionValue));
        var assertion = new ProfileAssertion(
            SemanticProfileContract.Version,
            assertionId ?? AssertionId,
            1,
            TenantId,
            AppUserId,
            PrincipalId,
            PrincipalId,
            SubjectId,
            predicate,
            new(
                SemanticValueKind.Text,
                lexicalValue,
                "http://www.w3.org/2001/XMLSchema#string",
                "en",
                null),
            dataClass,
            epistemicStatus,
            verificationState,
            reviewState,
            confidence,
            [new(sourceId ?? SourceId, SourceDigest, evidenceRole)],
            [.. derivedFrom ?? []],
            handling ?? CreateHandling(),
            RecordedAt,
            null,
            validFrom ?? RecordedAt,
            validTo,
            lineage ?? new(null, null, null),
            string.Empty,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["https://skills.example.invalid/ns#bounded"] =
                        extension.RootElement.Clone(),
            }
                .ToImmutableDictionary(StringComparer.Ordinal));
        return SemanticRecordDigest.Seal(assertion);
    }

    private static SemanticHandlingPolicy CreateHandling(
        SensitivityClass sensitivity = SensitivityClass.Personal,
        ExportDisposition exportDisposition = ExportDisposition.Include,
        DeleteDisposition deleteDisposition = DeleteDisposition.Tombstone,
        IEnumerable<string>? purposes = null,
        DateTimeOffset? retainUntil = null) =>
        SemanticHandlingPolicy.PrivateByDefault(
            sensitivity,
            purposes ?? [Purpose],
            new(
                exportDisposition,
                deleteDisposition,
                AuditDisposition.ContentMinimized,
                retainUntil ?? RecordedAt.AddYears(1)));

    private static SemanticRequestContext Context(string purpose = Purpose) =>
        new(TenantId, AppUserId, PrincipalId, purpose);

    private static ProfileAssertion CreateCorrection(
        ProfileAssertion predecessor,
        string lexicalValue) =>
        CreateAssertion(
            ProfileAssertionId.New(),
            lexicalValue,
            lineage: new(
                predecessor.AssertionId,
                predecessor.AssertionId,
                null));

    private static AssertionChangeRequest Change(
        ProfileAssertion assertion,
        string reason = "user-request",
        DateTimeOffset? occurredAt = null) =>
        new(
            Context(),
            assertion.AssertionId,
            assertion.Version,
            occurredAt ?? RecordedAt.AddMinutes(1),
            reason);

    private static SemanticUseRequest Use(
        ProfileAssertion assertion,
        SemanticUseKind use,
        DateTimeOffset occurredAt,
        SemanticExposureLevel exposure = SemanticExposureLevel.Full,
        SemanticRequestContext? context = null) =>
        new(
            context ?? Context(),
            assertion.AssertionId,
            assertion.Version,
            use,
            exposure,
            occurredAt);
}
