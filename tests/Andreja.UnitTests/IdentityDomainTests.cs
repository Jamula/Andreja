using Andreja.Modules.Identity;

namespace Andreja.UnitTests;

[TestClass]
public sealed class IdentityDomainTests
{
    [TestMethod]
    public void IdentityIdsUseGuidVersionSeven()
    {
        Assert.AreEqual(7, TenantId.New().Value.Version);
        Assert.AreEqual(7, AppUserId.New().Value.Version);
        Assert.AreEqual(7, ExternalIdentityId.New().Value.Version);
        Assert.AreEqual(7, MembershipId.New().Value.Version);
        Assert.AreEqual(7, PrincipalId.New().Value.Version);
        Assert.AreEqual(7, ContactId.New().Value.Version);
    }

    [TestMethod]
    public void ExternalIdentityRequiresHttpsIssuer()
    {
        Assert.ThrowsExactly<ArgumentException>(
            () => new ExternalIdentity(
                ExternalIdentityId.New(),
                AppUserId.New(),
                "http://issuer.example",
                "subject"));
    }

    [TestMethod]
    public void PrimaryIdentityMustBelongToUser()
    {
        var user = new AppUser(AppUserId.New(), "Owner");
        var otherIdentity = new ExternalIdentity(
            ExternalIdentityId.New(),
            AppUserId.New(),
            "https://issuer.example",
            "subject");

        Assert.ThrowsExactly<InvalidOperationException>(
            () => user.SelectPrimaryIdentity(otherIdentity));
    }

    [TestMethod]
    public void ScopedContextIsRequiredAndImmutable()
    {
        var accessor = new ScopedTenantPrincipalContext();
        Assert.ThrowsExactly<IdentityAccessDeniedException>(
            () => TenantPrincipalContext.Require(accessor));

        var context = CreateContext();
        accessor.Set(context);

        Assert.AreSame(context, TenantPrincipalContext.Require(accessor));
        Assert.ThrowsExactly<InvalidOperationException>(() => accessor.Set(CreateContext()));
    }

    [TestMethod]
    public void LastAuthenticationPathCannotBeRevoked()
    {
        var paths = new AuthenticationPathState(
            PasskeyCount: 1,
            ExternalIdentityCount: 0,
            UnusedRecoveryCodeCount: 0);

        Assert.ThrowsExactly<InvalidOperationException>(
            () => IdentityCredentialPolicy.EnsureCanRevokePasskey(paths));
    }

    [TestMethod]
    [DataRow(false, true, true, true)]
    [DataRow(false, false, true, true)]
    [DataRow(false, true, false, true)]
    [DataRow(false, true, true, false)]
    public void BootstrapFailsUnlessEveryRequirementIsSatisfied(
        bool initialized,
        bool https,
        bool originAccepted,
        bool tokenVerified)
    {
        if (!initialized && https && originAccepted && tokenVerified)
        {
            IdentityCredentialPolicy.EnsureCanBootstrap(
                initialized,
                https,
                originAccepted,
                tokenVerified);
            return;
        }

        Assert.ThrowsExactly<InvalidOperationException>(
            () => IdentityCredentialPolicy.EnsureCanBootstrap(
                initialized,
                https,
                originAccepted,
                tokenVerified));
    }

    [TestMethod]
    public void RecoveryRequiresRateLimitCodeAndNewPasskey()
    {
        Assert.ThrowsExactly<InvalidOperationException>(
            () => IdentityCredentialPolicy.EnsureCanRecover(
                rateLimitAcquired: false,
                recoveryCodeVerified: true,
                newPasskeyAttestation: "attestation"));
        Assert.ThrowsExactly<InvalidOperationException>(
            () => IdentityCredentialPolicy.EnsureCanRecover(
                rateLimitAcquired: true,
                recoveryCodeVerified: false,
                newPasskeyAttestation: "attestation"));
        Assert.ThrowsExactly<ArgumentException>(
            () => IdentityCredentialPolicy.EnsureCanRecover(
                rateLimitAcquired: true,
                recoveryCodeVerified: true,
                newPasskeyAttestation: string.Empty));
    }

    [TestMethod]
    public void RecoveryPathAllowsPasskeyRevocation()
    {
        var paths = new AuthenticationPathState(
            PasskeyCount: 1,
            ExternalIdentityCount: 0,
            UnusedRecoveryCodeCount: 1);

        IdentityCredentialPolicy.EnsureCanRevokePasskey(paths);
    }

    [TestMethod]
    public void IdentityLinkRequiresRecentAuthenticationAndProviderProof()
    {
        var now = DateTimeOffset.UtcNow;
        var staleRequest = new ExternalIdentityLinkRequest(
            new Uri("https://issuer.example"),
            "subject",
            "proof",
            "challenge",
            now.AddHours(-1));

        Assert.ThrowsExactly<InvalidOperationException>(
            () => IdentityCredentialPolicy.EnsureCanLinkExternalIdentity(
                staleRequest,
                now,
                TimeSpan.FromMinutes(10)));

        var missingProof = staleRequest with
        {
            ProviderProof = string.Empty,
            AuthenticatedAt = now,
        };
        Assert.ThrowsExactly<ArgumentException>(
            () => IdentityCredentialPolicy.EnsureCanLinkExternalIdentity(
                missingProof,
                now,
                TimeSpan.FromMinutes(10)));
    }

    [TestMethod]
    public void ExternalIdentityLinkPolicyBindsVerifiedClaimsAndChallenge()
    {
        var now = DateTimeOffset.UtcNow;
        var request = CreateLinkRequest(now);
        var verifiedIdentity = new VerifiedExternalIdentity(
            new Uri("https://issuer.example/"),
            "subject",
            "challenge",
            now);

        IdentityCredentialPolicy.EnsureCanLinkExternalIdentity(
            request,
            verifiedIdentity,
            identityAlreadyLinked: false,
            linkChallengeAlreadyUsed: false,
            now,
            TimeSpan.FromMinutes(10));
    }

    [TestMethod]
    public void ExternalIdentityLinkPolicyRejectsMismatchReplayAndCollisionWithoutEnumeration()
    {
        var now = DateTimeOffset.UtcNow;
        var request = CreateLinkRequest(now);
        var verifiedIdentity = new VerifiedExternalIdentity(
            request.Issuer,
            request.Subject,
            request.LinkChallenge,
            now);

        var mismatch = Assert.ThrowsExactly<InvalidOperationException>(
            () => IdentityCredentialPolicy.EnsureCanLinkExternalIdentity(
                request,
                verifiedIdentity with { Subject = "different-subject" },
                identityAlreadyLinked: false,
                linkChallengeAlreadyUsed: false,
                now,
                TimeSpan.FromMinutes(10)));
        var replay = Assert.ThrowsExactly<InvalidOperationException>(
            () => IdentityCredentialPolicy.EnsureCanLinkExternalIdentity(
                request,
                verifiedIdentity,
                identityAlreadyLinked: false,
                linkChallengeAlreadyUsed: true,
                now,
                TimeSpan.FromMinutes(10)));
        var collision = Assert.ThrowsExactly<InvalidOperationException>(
            () => IdentityCredentialPolicy.EnsureCanLinkExternalIdentity(
                request,
                verifiedIdentity,
                identityAlreadyLinked: true,
                linkChallengeAlreadyUsed: false,
                now,
                TimeSpan.FromMinutes(10)));

        Assert.AreEqual(mismatch.Message, replay.Message);
        Assert.AreEqual(mismatch.Message, collision.Message);
    }

    [TestMethod]
    public void ExternalIdentityLinkPolicyRejectsStaleVerification()
    {
        var now = DateTimeOffset.UtcNow;
        var request = CreateLinkRequest(now);
        var verifiedIdentity = new VerifiedExternalIdentity(
            request.Issuer,
            request.Subject,
            request.LinkChallenge,
            now.AddMinutes(-11));

        Assert.ThrowsExactly<InvalidOperationException>(
            () => IdentityCredentialPolicy.EnsureCanLinkExternalIdentity(
                request,
                verifiedIdentity,
                identityAlreadyLinked: false,
                linkChallengeAlreadyUsed: false,
                now,
                TimeSpan.FromMinutes(10)));
    }

    [TestMethod]
    public void ExternalIdentityRevocationRequiresAnotherUsablePath()
    {
        var onlyPath = new AuthenticationPathState(
            PasskeyCount: 0,
            ExternalIdentityCount: 1,
            UnusedRecoveryCodeCount: 0);
        var alternatePath = onlyPath with { UnusedRecoveryCodeCount = 1 };

        Assert.ThrowsExactly<InvalidOperationException>(
            () => IdentityCredentialPolicy.EnsureCanRevokeExternalIdentity(onlyPath));
        IdentityCredentialPolicy.EnsureCanRevokeExternalIdentity(alternatePath);
    }

    [TestMethod]
    public void TenantMembershipPolicyRequiresActiveOwnerAndMatchingTenant()
    {
        var tenant = CreateTenant();
        var owner = CreateMembership(tenant, MembershipRole.Owner);
        var member = CreateMembership(tenant, MembershipRole.Member);
        var otherTenantTarget = CreateMembership(CreateTenant(), MembershipRole.Member);

        Assert.ThrowsExactly<IdentityAccessDeniedException>(
            () => TenantMembershipLifecyclePolicy.EnsureCanSuspendMembership(
                tenant,
                member,
                member));
        Assert.ThrowsExactly<IdentityAccessDeniedException>(
            () => TenantMembershipLifecyclePolicy.EnsureCanSuspendMembership(
                tenant,
                owner,
                otherTenantTarget));
    }

    [TestMethod]
    public void TenantMembershipLifecycleSuspendsAndReactivatesMembership()
    {
        var tenant = CreateTenant();
        var owner = CreateMembership(tenant, MembershipRole.Owner);
        var member = CreateMembership(tenant, MembershipRole.Member);

        TenantMembershipLifecyclePolicy.EnsureCanSuspendMembership(tenant, owner, member);
        member.Suspend();
        Assert.AreEqual(MembershipStatus.Suspended, member.Status);

        TenantMembershipLifecyclePolicy.EnsureCanReactivateMembership(tenant, owner, member);
        member.Reactivate();
        Assert.AreEqual(MembershipStatus.Active, member.Status);
    }

    [TestMethod]
    public void TenantMembershipLifecycleProtectsLastOwnerUntilTenantDeletion()
    {
        var tenant = CreateTenant();
        var owner = CreateMembership(tenant, MembershipRole.Owner);

        Assert.ThrowsExactly<InvalidOperationException>(
            () => TenantMembershipLifecyclePolicy.EnsureCanDeprovisionMembership(
                tenant,
                owner,
                owner,
                activeOwnerCount: 1));

        TenantMembershipLifecyclePolicy.EnsureCanSuspendTenant(tenant, owner);
        tenant.Suspend();
        TenantMembershipLifecyclePolicy.EnsureCanBeginTenantDeletion(tenant, owner);
        tenant.BeginDeletion();
        TenantMembershipLifecyclePolicy.EnsureCanDeprovisionMembership(
            tenant,
            owner,
            owner,
            activeOwnerCount: 1);
        owner.Deprovision();

        Assert.AreEqual(TenantStatus.Deleting, tenant.Status);
        Assert.AreEqual(MembershipStatus.Revoked, owner.Status);
    }

    [TestMethod]
    public void TenantMembershipLifecycleDeprovisionIsTerminal()
    {
        var membership = CreateMembership(CreateTenant(), MembershipRole.Member);

        membership.Suspend();
        membership.Deprovision();

        Assert.AreEqual(MembershipStatus.Revoked, membership.Status);
        Assert.ThrowsExactly<InvalidOperationException>(() => membership.Reactivate());
        Assert.ThrowsExactly<InvalidOperationException>(() => membership.Deprovision());
    }

    [TestMethod]
    public void TenantLifecycleRequiresSuspensionAndForbidsResumeAfterDeletion()
    {
        var tenant = CreateTenant();
        var owner = CreateMembership(tenant, MembershipRole.Owner);

        Assert.ThrowsExactly<InvalidOperationException>(
            () => TenantMembershipLifecyclePolicy.EnsureCanBeginTenantDeletion(tenant, owner));
        Assert.ThrowsExactly<InvalidOperationException>(() => tenant.BeginDeletion());

        TenantMembershipLifecyclePolicy.EnsureCanSuspendTenant(tenant, owner);
        tenant.Suspend();
        TenantMembershipLifecyclePolicy.EnsureCanBeginTenantDeletion(tenant, owner);
        tenant.BeginDeletion();

        Assert.AreEqual(TenantStatus.Deleting, tenant.Status);
        Assert.ThrowsExactly<InvalidOperationException>(() => tenant.Resume());
    }

    [TestMethod]
    public void PrincipalRequiresIdsAndTrimsDisplayName()
    {
        var tenant = TenantId.New();
        var user = AppUserId.New();
        var principal = PrincipalId.New();

        Assert.ThrowsExactly<ArgumentException>(
            () => new Principal(new PrincipalId(Guid.Empty), tenant, user, "Owner"));
        Assert.ThrowsExactly<ArgumentException>(
            () => new Principal(principal, new TenantId(Guid.Empty), user, "Owner"));
        Assert.ThrowsExactly<ArgumentException>(
            () => new Principal(principal, tenant, new AppUserId(Guid.Empty), "Owner"));
        Assert.ThrowsExactly<ArgumentException>(
            () => new Principal(principal, tenant, user, " "));

        var created = new Principal(principal, tenant, user, "  Owner  ");
        Assert.AreEqual(principal, created.Id);
        Assert.AreEqual(tenant, created.TenantId);
        Assert.AreEqual(user, created.AppUserId);
        Assert.AreEqual("Owner", created.DisplayName);
    }

    private static ExternalIdentityLinkRequest CreateLinkRequest(DateTimeOffset authenticatedAt) =>
        new(
            new Uri("https://issuer.example"),
            "subject",
            "proof",
            "challenge",
            authenticatedAt);

    private static Tenant CreateTenant() =>
        new(TenantId.New(), "SYNTHETIC", "Synthetic tenant", "local");

    private static Membership CreateMembership(Tenant tenant, MembershipRole role) =>
        new(
            MembershipId.New(),
            tenant.Id,
            AppUserId.New(),
            PrincipalId.New(),
            role);

    private static TenantPrincipalContext CreateContext() =>
        new(TenantId.New(), AppUserId.New(), PrincipalId.New(), "unit-test");
}
