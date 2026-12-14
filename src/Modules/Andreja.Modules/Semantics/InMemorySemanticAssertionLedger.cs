using Andreja.Platform.Contracts.Semantics;
using System.Security.Cryptography;
using System.Text;

namespace Andreja.Modules.Semantics;

public sealed class InMemorySemanticAssertionLedger
{
    private static readonly HashSet<string> AuditReasonCodes =
        new HashSet<string>(StringComparer.Ordinal)
        {
            "app-user-denied",
            "corrected",
            "created",
            "deleted-content-removed",
            "expired",
            "exported",
            "inference-accepted",
            "inference-must-remain-hypothesis",
            "inference-rejected",
            "input-invalidated",
            "invalid-assertion",
            "invalid-confidence",
            "invalid-correction-cycle",
            "invalid-correction-lineage",
            "invalid-derivation",
            "invalid-extension",
            "invalid-lineage",
            "invalid-predicate",
            "invalid-provenance",
            "invalid-value",
            "assertion-expired",
            "assertion-not-yet-valid",
            "missing-evidence",
            "principal-denied",
            "purpose-denied",
            "raw-lineage-not-allowed",
            "record-digest-mismatch",
            "retention-expired",
            "retracted",
            "sensitive-inference-exposure-denied",
            "superseded",
            "tenant-denied",
            "unsupported-contract-version",
            "user-statement-not-approved",
        };
    private readonly object gate = new();
    private readonly Dictionary<ProvenanceSourceId, ProvenanceSource> sources = [];
    private readonly Dictionary<ProfileAssertionId, ProfileAssertion> assertions = [];
    private readonly Dictionary<ProfileAssertionId, AssertionLifecycleState> states = [];
    private readonly Dictionary<ProfileAssertionId, SemanticAssertionTombstone> tombstones = [];
    private readonly List<SemanticAuditEntry> audit = [];

    public IReadOnlyList<SemanticAuditEntry> Audit
    {
        get
        {
            lock (gate)
            {
                return audit.ToArray();
            }
        }
    }

    private void ExpireDueAssertions(
        SemanticRequestContext context,
        DateTimeOffset occurredAt)
    {
        var scopedAssertions = assertions.Values
            .Where(assertion => ValidateScope(context, assertion) is null)
            .OrderBy(assertion => assertion.AssertionId.Value)
            .ToArray();
        foreach (var assertion in scopedAssertions.Where(
            assertion => assertion.Handling.Retention.RetainUntil <= occurredAt))
        {
            if (!assertions.ContainsKey(assertion.AssertionId))
            {
                continue;
            }

            if (assertion.Handling.Retention.Delete == DeleteDisposition.Tombstone)
            {
                tombstones.TryAdd(
                    assertion.AssertionId,
                    new(
                        SemanticProfileContract.Version,
                        assertion.AssertionId,
                        assertion.TenantId,
                        assertion.AppUserId,
                        assertion.PrincipalId,
                        assertion.Version,
                        assertion.RecordDigest,
                        occurredAt));
            }

            assertions.Remove(assertion.AssertionId);
            states[assertion.AssertionId] = AssertionLifecycleState.Deleted;
            InvalidateDependants(context, assertion.AssertionId, occurredAt);
            AppendAudit(
                AuditContext(context, assertion),
                assertion.AssertionId,
                assertion.Version,
                AssertionLifecycleAction.Deleted,
                SemanticEvaluationOutcome.Allowed,
                "retention-expired",
                occurredAt);
        }

        var expired = assertions.Values
            .Where(assertion =>
                states[assertion.AssertionId] == AssertionLifecycleState.Active
                && ValidateScope(context, assertion) is null
                && assertion.ValidTo <= occurredAt)
            .OrderBy(assertion => assertion.AssertionId.Value)
            .ToArray();
        foreach (var assertion in expired)
        {
            states[assertion.AssertionId] = AssertionLifecycleState.Retracted;
            AppendAudit(
                AuditContext(context, assertion),
                assertion.AssertionId,
                assertion.Version,
                AssertionLifecycleAction.Expired,
                SemanticEvaluationOutcome.Allowed,
                "expired",
                occurredAt);
            InvalidateDependants(
                context,
                assertion.AssertionId,
                occurredAt);
        }
    }

    private static bool IsExpired(
        ProfileAssertion assertion,
        DateTimeOffset occurredAt) =>
        assertion.ValidTo <= occurredAt
        || assertion.Handling.Retention.RetainUntil <= occurredAt;

    private static string? TemporalFailure(
        ProfileAssertion assertion,
        DateTimeOffset occurredAt)
    {
        if (assertion.ValidFrom > occurredAt)
        {
            return "assertion-not-yet-valid";
        }

        return IsExpired(assertion, occurredAt)
            ? "assertion-expired"
            : null;
    }

    public void AppendSource(
        SemanticRequestContext context,
        ProvenanceSource source)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(source);
        ValidateSource(context, source);
        lock (gate)
        {
            if (!sources.TryAdd(source.SourceId, source))
            {
                throw new InvalidOperationException("Provenance sources are append-only.");
            }
        }
    }

    public SemanticEvaluationResult Append(
        SemanticRequestContext context,
        ProfileAssertion assertion)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(assertion);
        lock (gate)
        {
            return AppendCore(context, assertion, allowLineage: false);
        }
    }

    public bool HasApprovedOwnerClaim(
        SemanticRequestContext context,
        string claim,
        string evidenceReference,
        DateTimeOffset occurredAt)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(claim);
        ArgumentException.ThrowIfNullOrWhiteSpace(evidenceReference);
        lock (gate)
        {
            ExpireDueAssertions(context, occurredAt);
            return assertions.Values.Any(assertion =>
                IsCurrentAt(assertion, occurredAt)
                && ValidateScope(context, assertion) is null
                && assertion.Handling.AllowedPurposes.Contains(
                    context.Purpose,
                    StringComparer.Ordinal)
                && assertion.DataClass == SemanticDataClass.BrandDraft
                && assertion.EpistemicStatus == EpistemicStatus.UserStated
                && assertion.VerificationState == VerificationState.UserStated
                && assertion.ReviewState == AssertionReviewState.UserApproved
                && string.Equals(
                    assertion.Value.LexicalValue,
                    claim,
                    StringComparison.Ordinal)
                && assertion.Evidence.Any(evidence =>
                    sources.TryGetValue(evidence.SourceId, out var source)
                    && source.TenantId == context.TenantId
                    && source.AppUserId == context.AppUserId
                    && source.PrincipalId == context.PrincipalId
                    && string.Equals(
                        source.Purpose,
                        context.Purpose,
                        StringComparison.Ordinal)
                    && string.Equals(
                        source.SourceDigest,
                        evidence.SourceDigest,
                        StringComparison.Ordinal)
                    && string.Equals(
                        source.SourceReference,
                        evidenceReference,
                        StringComparison.Ordinal)));
        }
    }

    public SemanticEvaluationResult Correct(
        AssertionChangeRequest request,
        ProfileAssertion correction)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(correction);
        lock (gate)
        {
            ExpireDueAssertions(request.Context, request.OccurredAt);
            var current = AuthorizeChange(request);
            if (current.Outcome != SemanticEvaluationOutcome.Allowed)
            {
                return current;
            }

            if (correction.Lineage is null
                || correction.Lineage.CorrectsAssertionId != request.AssertionId
                || correction.Lineage.SupersedesAssertionId != request.AssertionId
                || correction.Lineage.RetractsAssertionId is not null
                || correction.Lineage.AcceptsAssertionId is not null
                || correction.AssertionId == request.AssertionId
                || correction.DerivedFromAssertionIds.IsDefault
                || correction.DerivedFromAssertionIds.Contains(request.AssertionId)
                || correction.Version != 1
                || correction.SubjectId != current.Assertion!.SubjectId
                || !string.Equals(
                    correction.Predicate,
                    current.Assertion.Predicate,
                    StringComparison.Ordinal)
                || correction.DataClass != current.Assertion.DataClass)
            {
                return Denied(
                    SemanticEvaluationOutcome.Invalid,
                    correction.AssertionId == request.AssertionId
                        ? "invalid-correction-cycle"
                        : "invalid-correction-lineage");
            }

            var append = AppendCore(request.Context, correction, allowLineage: true);
            if (append.Outcome != SemanticEvaluationOutcome.Allowed)
            {
                return append;
            }

            states[request.AssertionId] = AssertionLifecycleState.Superseded;
            AppendAudit(
                request.Context,
                request.AssertionId,
                request.ExpectedVersion,
                AssertionLifecycleAction.Corrected,
                SemanticEvaluationOutcome.Allowed,
                "corrected",
                request.OccurredAt);
            AppendAudit(
                request.Context,
                request.AssertionId,
                request.ExpectedVersion,
                AssertionLifecycleAction.Superseded,
                SemanticEvaluationOutcome.Allowed,
                "superseded",
                request.OccurredAt);
            InvalidateDependants(
                request.Context,
                request.AssertionId,
                request.OccurredAt);
            return append;
        }
    }

    public SemanticEvaluationResult AcceptInference(
        AssertionChangeRequest request,
        ProfileAssertion acceptedAssertion)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(acceptedAssertion);
        lock (gate)
        {
            ExpireDueAssertions(request.Context, request.OccurredAt);
            var current = AuthorizeChange(request);
            if (current.Outcome != SemanticEvaluationOutcome.Allowed
                || current.Assertion is null)
            {
                return current;
            }

            var inference = current.Assertion;
            if (inference.EpistemicStatus != EpistemicStatus.Inferred
                || inference.ReviewState != AssertionReviewState.PendingUserReview
                || acceptedAssertion.Lineage is null
                || acceptedAssertion.Lineage.AcceptsAssertionId != request.AssertionId
                || acceptedAssertion.Lineage.CorrectsAssertionId is not null
                || acceptedAssertion.Lineage.SupersedesAssertionId is not null
                || acceptedAssertion.Lineage.RetractsAssertionId is not null
                || acceptedAssertion.AssertionId == request.AssertionId
                || acceptedAssertion.EpistemicStatus != EpistemicStatus.UserStated
                || acceptedAssertion.VerificationState != VerificationState.UserStated
                || acceptedAssertion.ReviewState != AssertionReviewState.UserApproved
                || acceptedAssertion.Version != 1
                || acceptedAssertion.SubjectId != inference.SubjectId
                || !string.Equals(
                    acceptedAssertion.Predicate,
                    inference.Predicate,
                    StringComparison.Ordinal)
                || acceptedAssertion.Value != inference.Value
                || acceptedAssertion.DataClass != inference.DataClass
                || acceptedAssertion.DerivedFromAssertionIds.IsDefault
                || acceptedAssertion.DerivedFromAssertionIds.Any(
                    inputId => DependsOn(inputId, request.AssertionId)))
            {
                return Denied(
                    SemanticEvaluationOutcome.Invalid,
                    "invalid-inference-acceptance");
            }

            var append = AppendCore(request.Context, acceptedAssertion, allowLineage: true);
            if (append.Outcome != SemanticEvaluationOutcome.Allowed)
            {
                return append;
            }

            states[request.AssertionId] = AssertionLifecycleState.Superseded;
            AppendAudit(
                request.Context,
                request.AssertionId,
                request.ExpectedVersion,
                AssertionLifecycleAction.InferenceAccepted,
                SemanticEvaluationOutcome.Allowed,
                "inference-accepted",
                request.OccurredAt);
            InvalidateDependants(
                request.Context,
                request.AssertionId,
                request.OccurredAt);
            return append;
        }
    }

    public SemanticEvaluationResult RejectInference(AssertionChangeRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (gate)
        {
            ExpireDueAssertions(request.Context, request.OccurredAt);
            var current = AuthorizeChange(request);
            if (current.Outcome != SemanticEvaluationOutcome.Allowed
                || current.Assertion is null)
            {
                return current;
            }

            if (current.Assertion.EpistemicStatus != EpistemicStatus.Inferred
                || current.Assertion.ReviewState != AssertionReviewState.PendingUserReview)
            {
                return Denied(
                    SemanticEvaluationOutcome.Invalid,
                    "inference-review-state-invalid");
            }

            states[request.AssertionId] = AssertionLifecycleState.Retracted;
            InvalidateDependants(
                request.Context,
                request.AssertionId,
                request.OccurredAt);
            AppendAudit(
                request.Context,
                request.AssertionId,
                request.ExpectedVersion,
                AssertionLifecycleAction.InferenceRejected,
                SemanticEvaluationOutcome.Allowed,
                "inference-rejected",
                request.OccurredAt);
            return current with { Reason = "inference-rejected" };
        }
    }

    public SemanticEvaluationResult Retract(AssertionChangeRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (gate)
        {
            ExpireDueAssertions(request.Context, request.OccurredAt);
            var current = AuthorizeChange(request);
            if (current.Outcome != SemanticEvaluationOutcome.Allowed)
            {
                return current;
            }

            states[request.AssertionId] = AssertionLifecycleState.Retracted;
            InvalidateDependants(
                request.Context,
                request.AssertionId,
                request.OccurredAt);
            AppendAudit(
                request.Context,
                request.AssertionId,
                request.ExpectedVersion,
                AssertionLifecycleAction.Retracted,
                SemanticEvaluationOutcome.Allowed,
                "retracted",
                request.OccurredAt);
            return current with { Reason = "retracted" };
        }
    }

    public SemanticEvaluationResult Delete(AssertionChangeRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (gate)
        {
            var current = AuthorizeDeletion(request);
            if (current.Outcome != SemanticEvaluationOutcome.Allowed
                || current.Assertion is null)
            {
                return current;
            }

            var assertion = current.Assertion;
            if (assertion.Handling.Retention.Delete == DeleteDisposition.Tombstone)
            {
                var tombstone = new SemanticAssertionTombstone(
                    SemanticProfileContract.Version,
                    assertion.AssertionId,
                    assertion.TenantId,
                    assertion.AppUserId,
                    assertion.PrincipalId,
                    assertion.Version,
                    assertion.RecordDigest,
                    request.OccurredAt);
                tombstones[assertion.AssertionId] = tombstone;
            }
            assertions.Remove(assertion.AssertionId);
            states[assertion.AssertionId] = AssertionLifecycleState.Deleted;
            InvalidateDependants(
                request.Context,
                request.AssertionId,
                request.OccurredAt);
            AppendAudit(
                request.Context,
                request.AssertionId,
                request.ExpectedVersion,
                AssertionLifecycleAction.Deleted,
                SemanticEvaluationOutcome.Allowed,
                "deleted-content-removed",
                request.OccurredAt);
            return new(
                SemanticEvaluationOutcome.Allowed,
                SemanticExposureLevel.Denied,
                null,
                "deleted");
        }
    }

    public SemanticEvaluationResult Expire(AssertionChangeRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (gate)
        {
            ExpireDueAssertions(request.Context, request.OccurredAt);
            var current = AuthorizeChange(request);
            if (current.Outcome != SemanticEvaluationOutcome.Allowed)
            {
                return current;
            }

            states[request.AssertionId] = AssertionLifecycleState.Retracted;
            InvalidateDependants(
                request.Context,
                request.AssertionId,
                request.OccurredAt);
            AppendAudit(
                request.Context,
                request.AssertionId,
                request.ExpectedVersion,
                AssertionLifecycleAction.Expired,
                SemanticEvaluationOutcome.Allowed,
                "expired",
                request.OccurredAt);
            return current with { Reason = "expired" };
        }
    }

    public SemanticEvaluationResult Evaluate(SemanticUseRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (gate)
        {
            if (!assertions.TryGetValue(request.AssertionId, out var assertion))
            {
                return Denied(SemanticEvaluationOutcome.NotFound, "assertion-not-active");
            }

            if (!Enum.IsDefined(request.Use)
                || !Enum.IsDefined(request.RequestedExposure))
            {
                return Denied(SemanticEvaluationOutcome.Invalid, "invalid-use-request");
            }

            var scopeFailure = ValidateScope(request.Context, assertion);
            if (scopeFailure is not null)
            {
                AppendAudit(
                    request.Context,
                    request.AssertionId,
                    assertion.Version,
                    AssertionLifecycleAction.AccessDenied,
                    SemanticEvaluationOutcome.Denied,
                    scopeFailure,
                    request.OccurredAt);
                return Denied(SemanticEvaluationOutcome.Denied, scopeFailure);
            }

            var temporalFailure = TemporalFailure(assertion, request.OccurredAt);
            ExpireDueAssertions(request.Context, request.OccurredAt);
            if (!IsCurrentAt(assertion, request.OccurredAt))
            {
                return Denied(
                    SemanticEvaluationOutcome.NotFound,
                    temporalFailure ?? "assertion-input-not-current");
            }

            if (request.ExpectedVersion != assertion.Version)
            {
                return Denied(SemanticEvaluationOutcome.Conflict, "version-conflict");
            }

            if (!assertion.Handling.AllowedPurposes.Contains(
                request.Context.Purpose,
                StringComparer.Ordinal))
            {
                return Denied(SemanticEvaluationOutcome.Denied, "purpose-denied");
            }

            var maximum = request.Use switch
            {
                SemanticUseKind.OwnerRead or SemanticUseKind.Delete => SemanticExposureLevel.Full,
                SemanticUseKind.Model => assertion.Handling.ModelExposure,
                SemanticUseKind.Share => assertion.Handling.Sharing,
                SemanticUseKind.Export => ExportMaximum(assertion, request.IncludeSensitiveInference),
                _ => SemanticExposureLevel.Denied,
            };
            var effective = (SemanticExposureLevel)Math.Min(
                (int)request.RequestedExposure,
                (int)maximum);
            if (effective == SemanticExposureLevel.Denied)
            {
                return Denied(SemanticEvaluationOutcome.Denied, "exposure-denied");
            }

            return Allowed(assertion, effective, "least-exposure-applied");
        }
    }

    public SemanticOwnerInspection InspectOwner(SemanticUseRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (gate)
        {
            if (request.Use != SemanticUseKind.OwnerRead)
            {
                return new(
                    SemanticEvaluationOutcome.Invalid,
                    SemanticExposureLevel.Denied,
                    null,
                    [],
                    "owner-inspection-required");
            }

            var evaluation = Evaluate(request);
            if (evaluation.Outcome != SemanticEvaluationOutcome.Allowed
                || evaluation.Assertion is null
                || evaluation.EffectiveExposure != SemanticExposureLevel.Full)
            {
                return new(
                    evaluation.Outcome,
                    evaluation.EffectiveExposure,
                    null,
                    [],
                    evaluation.Reason);
            }

            var sourceIds = evaluation.Assertion.Evidence
                .Select(evidence => evidence.SourceId)
                .ToHashSet();
            var visibleSources = sources.Values
                .Where(source =>
                    source.TenantId == request.Context.TenantId
                    && source.AppUserId == request.Context.AppUserId
                    && source.PrincipalId == request.Context.PrincipalId
                    && string.Equals(
                        source.Purpose,
                        request.Context.Purpose,
                        StringComparison.Ordinal)
                    && sourceIds.Contains(source.SourceId))
                .OrderBy(source => source.SourceId.Value)
                .ToArray();
            return new(
                evaluation.Outcome,
                evaluation.EffectiveExposure,
                evaluation.Assertion,
                [.. visibleSources],
                evaluation.Reason);
        }
    }

    public SemanticExportPackage Export(
        SemanticRequestContext context,
        string tenantReference,
        DateTimeOffset exportedAt,
        SemanticExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantReference);
        options ??= new();

        lock (gate)
        {
            ExpireDueAssertions(context, exportedAt);
            var exportedAssertions = assertions.Values
                .Where(assertion => IsCurrentAt(assertion, exportedAt))
                .Where(assertion => ValidateScope(context, assertion) is null)
                .Where(assertion => assertion.Handling.AllowedPurposes.Contains(
                    context.Purpose,
                    StringComparer.Ordinal))
                .Where(assertion =>
                    ExportMaximum(assertion, options.IncludeSensitiveInferences)
                    != SemanticExposureLevel.Denied)
                .OrderBy(assertion => assertion.AssertionId.Value)
                .ToArray();
            var sourceIds = exportedAssertions
                .SelectMany(assertion => assertion.Evidence)
                .Select(item => item.SourceId)
                .ToHashSet();
            var exportedSources = sources.Values
                .Where(source => source.TenantId == context.TenantId)
                .Where(source => source.AppUserId == context.AppUserId)
                .Where(source => source.PrincipalId == context.PrincipalId)
                .Where(source => string.Equals(
                    source.Purpose,
                    context.Purpose,
                    StringComparison.Ordinal))
                .Where(source => sourceIds.Contains(source.SourceId))
                .OrderBy(source => source.SourceId.Value)
                .ToArray();
            var exportedTombstones = tombstones.Values
                .Where(item =>
                    item.TenantId == context.TenantId
                    && item.AppUserId == context.AppUserId
                    && item.PrincipalId == context.PrincipalId)
                .OrderBy(item => item.AssertionId.Value)
                .ToArray();
            var exportedAudit = audit
                .Where(item =>
                    item.TenantId == context.TenantId
                    && item.AppUserId == context.AppUserId
                    && item.PrincipalId == context.PrincipalId)
                .OrderBy(item => item.OccurredAt)
                .ThenBy(item => item.AuditId.Value)
                .ToArray();

            foreach (var assertion in exportedAssertions)
            {
                AppendAudit(
                    context,
                    assertion.AssertionId,
                    assertion.Version,
                    AssertionLifecycleAction.Exported,
                    SemanticEvaluationOutcome.Allowed,
                    "exported",
                    exportedAt);
            }

            return new(
                SemanticProfileContract.Version,
                SemanticProfileContract.JsonLdContextVersion,
                tenantReference,
                exportedAt,
                [.. exportedAssertions],
                [.. exportedSources],
                [.. exportedTombstones],
                [.. exportedAudit]);
        }
    }

    public IReadOnlyList<ProfileAssertion> FindActive(
        SemanticRequestContext context,
        SemanticSubjectId subjectId,
        string predicate) =>
        FindActiveAt(context, subjectId, predicate, DateTimeOffset.UtcNow);

    public IReadOnlyList<ProfileAssertion> FindActiveAt(
        SemanticRequestContext context,
        SemanticSubjectId subjectId,
        string predicate,
        DateTimeOffset occurredAt)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(predicate);
        lock (gate)
        {
            ExpireDueAssertions(context, occurredAt);
            return assertions.Values
                .Where(assertion => assertion.SubjectId == subjectId)
                .Where(assertion => string.Equals(
                    assertion.Predicate,
                    predicate,
                    StringComparison.Ordinal))
                .Where(assertion => IsCurrentAt(assertion, occurredAt))
                .Where(assertion => ValidateScope(context, assertion) is null)
                .Where(assertion => assertion.Handling.AllowedPurposes.Contains(
                    context.Purpose,
                    StringComparer.Ordinal))
                .OrderBy(assertion => assertion.AssertionId.Value)
                .ToArray();
        }
    }

    private SemanticEvaluationResult AuthorizeChange(AssertionChangeRequest request)
    {
        if (!assertions.TryGetValue(request.AssertionId, out var assertion)
            || states[request.AssertionId] != AssertionLifecycleState.Active)
        {
            return Denied(SemanticEvaluationOutcome.NotFound, "assertion-not-active");
        }

        var scopeFailure = ValidateScope(request.Context, assertion);
        if (scopeFailure is not null)
        {
            return Denied(SemanticEvaluationOutcome.Denied, scopeFailure);
        }

        if (request.ExpectedVersion != assertion.Version)
        {
            return Denied(SemanticEvaluationOutcome.Conflict, "version-conflict");
        }

        if (!assertion.Handling.AllowedPurposes.Contains(
            request.Context.Purpose,
            StringComparer.Ordinal))
        {
            return Denied(SemanticEvaluationOutcome.Denied, "purpose-denied");
        }

        return Allowed(assertion, SemanticExposureLevel.Full, "authorized");
    }

    private SemanticEvaluationResult AuthorizeDeletion(AssertionChangeRequest request)
    {
        if (!assertions.TryGetValue(request.AssertionId, out var assertion))
        {
            return Denied(SemanticEvaluationOutcome.NotFound, "assertion-not-active");
        }

        var scopeFailure = ValidateScope(request.Context, assertion);
        if (scopeFailure is not null)
        {
            return Denied(SemanticEvaluationOutcome.Denied, scopeFailure);
        }

        if (request.ExpectedVersion != assertion.Version)
        {
            return Denied(SemanticEvaluationOutcome.Conflict, "version-conflict");
        }

        if (!assertion.Handling.AllowedPurposes.Contains(
            request.Context.Purpose,
            StringComparer.Ordinal))
        {
            return Denied(SemanticEvaluationOutcome.Denied, "purpose-denied");
        }

        return Allowed(assertion, SemanticExposureLevel.Full, "authorized");
    }

    private string? ValidateAssertion(
        SemanticRequestContext context,
        ProfileAssertion assertion)
    {
        if (!string.Equals(
            assertion.ContractVersion,
            SemanticProfileContract.Version,
            StringComparison.Ordinal))
        {
            return "unsupported-contract-version";
        }

        if (assertion.AssertionId.Value == Guid.Empty
            || assertion.SubjectId.Value == Guid.Empty
            || assertion.Version != 1
            || assertion.Value is null
            || assertion.Lineage is null
            || assertion.Handling is null
            || assertion.Extensions is null
            || !Enum.IsDefined(assertion.DataClass)
            || !Enum.IsDefined(assertion.EpistemicStatus)
            || !Enum.IsDefined(assertion.VerificationState)
            || !Enum.IsDefined(assertion.ReviewState)
            || !Enum.IsDefined(assertion.Handling.Sensitivity)
            || !Enum.IsDefined(assertion.Handling.ModelExposure)
            || !Enum.IsDefined(assertion.Handling.Sharing)
            || !Enum.IsDefined(assertion.Handling.Retention.Export)
            || !Enum.IsDefined(assertion.Handling.Retention.Delete)
            || !Enum.IsDefined(assertion.Handling.Retention.Audit)
            || assertion.Handling.Retention.RetainUntil < assertion.RecordedAt
            || assertion.ValidTo <= assertion.ValidFrom
            || (assertion.Handling.Retention.RetainUntil is not null
                && assertion.ValidFrom is not null
                && assertion.Handling.Retention.RetainUntil <= assertion.ValidFrom))
        {
            return "invalid-assertion";
        }

        if (!SemanticProfileContract.IsValidPredicate(assertion.Predicate))
        {
            return "invalid-predicate";
        }

        var scopeFailure = ValidateScope(context, assertion);
        if (scopeFailure is not null)
        {
            return scopeFailure;
        }

        if (assertion.EpistemicStatus == EpistemicStatus.Inferred
            && (assertion.Confidence is null
                || assertion.ReviewState != AssertionReviewState.PendingUserReview
                || assertion.VerificationState != VerificationState.Unverified))
        {
            return "inference-must-remain-hypothesis";
        }

        if (assertion.EpistemicStatus == EpistemicStatus.UserStated
            && (assertion.VerificationState != VerificationState.UserStated
                || assertion.ReviewState != AssertionReviewState.UserApproved))
        {
            return "user-statement-not-approved";
        }

        if (assertion.Confidence is { } confidence
            && (confidence.Value is < 0 or > 1
                || string.IsNullOrWhiteSpace(confidence.Method)
                || string.IsNullOrWhiteSpace(confidence.MethodVersion)
                || string.IsNullOrWhiteSpace(confidence.Explanation)))
        {
            return "invalid-confidence";
        }

        if (!SemanticProfileContract.IsAllowedPurpose(context.Purpose)
            || assertion.Handling.AllowedPurposes.IsDefaultOrEmpty
            || assertion.Handling.AllowedPurposes.Any(
                purpose => !SemanticProfileContract.IsAllowedPurpose(purpose))
            || !assertion.Handling.AllowedPurposes.Contains(
                context.Purpose,
                StringComparer.Ordinal))
        {
            return "purpose-denied";
        }

        if (assertion.EpistemicStatus == EpistemicStatus.Inferred
            && assertion.Handling.Sensitivity >= SensitivityClass.Sensitive
            && (assertion.Handling.ModelExposure != SemanticExposureLevel.Denied
                || assertion.Handling.Sharing != SemanticExposureLevel.Denied))
        {
            return "sensitive-inference-exposure-denied";
        }

        if (!IsValueValid(assertion.Value))
        {
            return "invalid-value";
        }

        if (assertion.Evidence.IsDefaultOrEmpty)
        {
            return "missing-evidence";
        }

        if (assertion.Evidence.Any(evidence =>
            !IsEvidenceValid(context, assertion, evidence)))
        {
            return "invalid-provenance";
        }

        var lineageIds = new[]
        {
            assertion.Lineage.CorrectsAssertionId,
            assertion.Lineage.SupersedesAssertionId,
            assertion.Lineage.RetractsAssertionId,
            assertion.Lineage.AcceptsAssertionId,
        };
        if (lineageIds
            .Where(id => id is not null)
            .Any(lineageId => !IsLineageValid(assertion, lineageId!.Value)))
        {
            return "invalid-lineage";
        }

        if (assertion.DerivedFromAssertionIds.IsDefault
            || assertion.DerivedFromAssertionIds.Any(
                inputId => !IsDerivationValid(assertion, inputId)))
        {
            return "invalid-derivation";
        }

        if (assertion.Extensions.Any(extension => !IsExtensionValid(extension)))
        {
            return "invalid-extension";
        }

        var expectedDigest = SemanticRecordDigest.Compute(assertion);
        if (!string.Equals(expectedDigest, assertion.RecordDigest, StringComparison.Ordinal))
        {
            return "record-digest-mismatch";
        }

        return null;
    }

    private SemanticEvaluationResult AppendCore(
        SemanticRequestContext context,
        ProfileAssertion assertion,
        bool allowLineage)
    {
        if (!allowLineage
            && assertion.Lineage is not null
            && HasLineage(assertion))
        {
            AppendAudit(
                context,
                assertion.AssertionId,
                assertion.Version,
                AssertionLifecycleAction.AccessDenied,
                SemanticEvaluationOutcome.Invalid,
                "raw-lineage-not-allowed",
                assertion.RecordedAt);
            return Denied(
                SemanticEvaluationOutcome.Invalid,
                "raw-lineage-not-allowed");
        }

        var validation = ValidateAssertion(context, assertion);
        if (validation is not null)
        {
            AppendAudit(
                context,
                assertion.AssertionId,
                assertion.Version,
                AssertionLifecycleAction.AccessDenied,
                SemanticEvaluationOutcome.Invalid,
                validation,
                assertion.RecordedAt);
            return Denied(SemanticEvaluationOutcome.Invalid, validation);
        }

        if (states.ContainsKey(assertion.AssertionId)
            || !assertions.TryAdd(assertion.AssertionId, assertion))
        {
            return Denied(SemanticEvaluationOutcome.Conflict, "assertion-already-exists");
        }

        states.Add(assertion.AssertionId, AssertionLifecycleState.Active);
        AppendAudit(
            context,
            assertion.AssertionId,
            assertion.Version,
            AssertionLifecycleAction.Created,
            SemanticEvaluationOutcome.Allowed,
            "created",
            assertion.RecordedAt);
        return Allowed(assertion, SemanticExposureLevel.Full, "created");
    }

    private static bool HasLineage(ProfileAssertion assertion) =>
        assertion.Lineage.CorrectsAssertionId is not null
        || assertion.Lineage.SupersedesAssertionId is not null
        || assertion.Lineage.RetractsAssertionId is not null
        || assertion.Lineage.AcceptsAssertionId is not null;

    private bool IsEvidenceValid(
        SemanticRequestContext context,
        ProfileAssertion assertion,
        AssertionEvidence evidence) =>
        sources.TryGetValue(evidence.SourceId, out var source)
        && source.TenantId == assertion.TenantId
        && source.AppUserId == assertion.AppUserId
        && source.PrincipalId == assertion.PrincipalId
        && string.Equals(source.Purpose, context.Purpose, StringComparison.Ordinal)
        && string.Equals(
            source.SourceDigest,
            evidence.SourceDigest,
            StringComparison.Ordinal)
        && !string.IsNullOrWhiteSpace(evidence.Role);

    private bool IsLineageValid(
        ProfileAssertion assertion,
        ProfileAssertionId lineageId) =>
        assertions.TryGetValue(lineageId, out var predecessor)
        && predecessor.TenantId == assertion.TenantId
        && predecessor.AppUserId == assertion.AppUserId
        && predecessor.PrincipalId == assertion.PrincipalId;

    private bool IsDerivationValid(
        ProfileAssertion assertion,
        ProfileAssertionId inputId) =>
        assertions.TryGetValue(inputId, out var input)
        && states[inputId] == AssertionLifecycleState.Active
        && input.TenantId == assertion.TenantId
        && input.AppUserId == assertion.AppUserId
        && input.PrincipalId == assertion.PrincipalId
        && assertion.Handling.AllowedPurposes.All(
            purpose => input.Handling.AllowedPurposes.Contains(
                purpose,
                StringComparer.Ordinal));

    private bool DependsOn(
        ProfileAssertionId assertionId,
        ProfileAssertionId targetId)
    {
        if (assertionId == targetId)
        {
            return true;
        }

        return assertions.TryGetValue(assertionId, out var assertion)
            && assertion.DerivedFromAssertionIds.Any(
                inputId => DependsOn(inputId, targetId));
    }

    private bool IsCurrentAt(
        ProfileAssertion assertion,
        DateTimeOffset occurredAt)
    {
        if (!states.TryGetValue(assertion.AssertionId, out var state)
            || state != AssertionLifecycleState.Active
            || TemporalFailure(assertion, occurredAt) is not null)
        {
            return false;
        }

        return AreInputsCurrentAt(
            assertion,
            occurredAt,
            [assertion.AssertionId]);
    }

    private bool AreInputsCurrentAt(
        ProfileAssertion assertion,
        DateTimeOffset occurredAt,
        HashSet<ProfileAssertionId> path)
    {
        foreach (var inputId in assertion.DerivedFromAssertionIds)
        {
            if (!path.Add(inputId)
                || !assertions.TryGetValue(inputId, out var input)
                || !states.TryGetValue(inputId, out var inputState)
                || inputState != AssertionLifecycleState.Active
                || TemporalFailure(input, occurredAt) is not null
                || !AreInputsCurrentAt(input, occurredAt, path))
            {
                return false;
            }

            path.Remove(inputId);
        }

        return true;
    }

    private static bool IsExtensionValid(
        KeyValuePair<string, System.Text.Json.JsonElement> extension) =>
        Uri.TryCreate(extension.Key, UriKind.Absolute, out var extensionIri)
        && string.Equals(
            extensionIri.Scheme,
            Uri.UriSchemeHttps,
            StringComparison.Ordinal)
        && !extension.Key.StartsWith(
            SemanticProfileContract.JsonLdContextIri,
            StringComparison.Ordinal)
        && !extension.Key.StartsWith(
            SemanticProfileContract.ProvenanceContextIri,
            StringComparison.Ordinal)
        && extension.Value.ValueKind != System.Text.Json.JsonValueKind.Undefined;

    private static string? ValidateScope(
        SemanticRequestContext context,
        ProfileAssertion assertion)
    {
        if (context.TenantId != assertion.TenantId)
        {
            return "tenant-denied";
        }

        if (context.AppUserId != assertion.AppUserId)
        {
            return "app-user-denied";
        }

        if (context.PrincipalId != assertion.PrincipalId)
        {
            return "principal-denied";
        }

        return null;
    }

    private static SemanticExposureLevel ExportMaximum(
        ProfileAssertion assertion,
        bool includeSensitiveInference)
    {
        if (assertion.Handling.Retention.Export == ExportDisposition.Never
            || assertion.Handling.Retention.Export == ExportDisposition.ExcludeByDefault
            || (assertion.EpistemicStatus == EpistemicStatus.Inferred
                && assertion.Handling.Sensitivity >= SensitivityClass.Sensitive
                && !includeSensitiveInference))
        {
            return SemanticExposureLevel.Denied;
        }

        return SemanticExposureLevel.Full;
    }

    private static bool IsValueValid(SemanticValue value)
    {
        if (!Enum.IsDefined(value.Kind))
        {
            return false;
        }

        return value.Kind == SemanticValueKind.NodeReference
            ? value.NodeReference is { Value: var id } && id != Guid.Empty
            : value.NodeReference is null && !string.IsNullOrWhiteSpace(value.LexicalValue);
    }

    private static void ValidateSource(
        SemanticRequestContext context,
        ProvenanceSource source)
    {
        if (!string.Equals(
            source.ContractVersion,
            SemanticProfileContract.Version,
            StringComparison.Ordinal)
            || source.SourceId.Value == Guid.Empty
            || source.Version != 1
            || source.TenantId.Value == Guid.Empty
            || source.AppUserId.Value == Guid.Empty
            || source.PrincipalId.Value == Guid.Empty
            || source.ProducerPrincipalId.Value == Guid.Empty
            || source.TenantId != context.TenantId
            || source.AppUserId != context.AppUserId
            || source.PrincipalId != context.PrincipalId
            || string.IsNullOrWhiteSpace(source.SourceKind)
            || string.IsNullOrWhiteSpace(source.SourceReference)
            || source.SourceReference.Length > 256
            || source.SourceReference.Contains('\r')
            || source.SourceReference.Contains('\n')
            || string.IsNullOrWhiteSpace(source.Purpose)
            || !SemanticProfileContract.IsAllowedPurpose(source.Purpose)
            || !string.Equals(source.Purpose, context.Purpose, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(source.Method)
            || string.IsNullOrWhiteSpace(source.MethodVersion)
            || !IsSha256(source.SourceDigest))
        {
            throw new ArgumentException("The provenance source is invalid.", nameof(source));
        }
    }

    private static bool IsSha256(string digest) =>
        digest.Length == 64
        && digest.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f');

    private void AppendAudit(
        SemanticRequestContext context,
        ProfileAssertionId assertionId,
        long assertionVersion,
        AssertionLifecycleAction action,
        SemanticEvaluationOutcome outcome,
        string reason,
        DateTimeOffset occurredAt)
    {
        var auditId = new SemanticAuditId(CreateAuditId(
            assertionId,
            assertionVersion,
            action,
            outcome,
            occurredAt,
            audit.Count));
        audit.Add(new(
            auditId,
            SemanticProfileContract.Version,
            assertionId,
            assertionVersion,
            context.TenantId,
            context.AppUserId,
            context.PrincipalId,
            action,
            outcome,
            SemanticProfileContract.IsAllowedPurpose(context.Purpose)
                ? context.Purpose
                : "invalid-purpose",
            AuditReasonCodes.Contains(reason) ? reason : "redacted-reason",
            occurredAt));
    }

    private void InvalidateDependants(
        SemanticRequestContext context,
        ProfileAssertionId inputAssertionId,
        DateTimeOffset occurredAt)
    {
        var queue = new Queue<ProfileAssertionId>();
        queue.Enqueue(inputAssertionId);
        while (queue.TryDequeue(out var inputId))
        {
            var dependants = assertions.Values
                .Where(assertion =>
                    states[assertion.AssertionId] == AssertionLifecycleState.Active
                    && assertion.DerivedFromAssertionIds.Contains(inputId))
                .OrderBy(assertion => assertion.AssertionId.Value)
                .ToArray();
            foreach (var dependant in dependants)
            {
                states[dependant.AssertionId] = AssertionLifecycleState.Retracted;
                AppendAudit(
                    AuditContext(context, dependant),
                    dependant.AssertionId,
                    dependant.Version,
                    AssertionLifecycleAction.Retracted,
                    SemanticEvaluationOutcome.Allowed,
                    "input-invalidated",
                    occurredAt);
                queue.Enqueue(dependant.AssertionId);
            }
        }
    }

    private static SemanticRequestContext AuditContext(
        SemanticRequestContext context,
        ProfileAssertion assertion) =>
        assertion.Handling.AllowedPurposes.Contains(
            context.Purpose,
            StringComparer.Ordinal)
            ? context
            : context with
            {
                Purpose = assertion.Handling.AllowedPurposes[0],
            };

    private static SemanticEvaluationResult Allowed(
        ProfileAssertion assertion,
        SemanticExposureLevel exposure,
        string reason) =>
        new(SemanticEvaluationOutcome.Allowed, exposure, assertion, reason);

    private static SemanticEvaluationResult Denied(
        SemanticEvaluationOutcome outcome,
        string reason) =>
        new(outcome, SemanticExposureLevel.Denied, null, reason);

    private static Guid CreateAuditId(
        ProfileAssertionId assertionId,
        long assertionVersion,
        AssertionLifecycleAction action,
        SemanticEvaluationOutcome outcome,
        DateTimeOffset occurredAt,
        int sequence)
    {
        var material = Encoding.UTF8.GetBytes(
            $"{assertionId.Value:D}:{assertionVersion}:{action}:{outcome}:{occurredAt:O}:{sequence}");
        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(material, digest);
        return new Guid(digest[..16]);
    }
}
