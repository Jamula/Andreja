namespace Andreja.Modules.Identity;

public static class TenantMembershipLifecyclePolicy
{
    public static void EnsureCanSuspendTenant(Tenant tenant, Membership actor)
    {
        EnsureActiveOwner(tenant, actor);
        if (tenant.Status != TenantStatus.Active)
        {
            throw new InvalidOperationException("Only an active tenant can be suspended.");
        }
    }

    public static void EnsureCanResumeTenant(Tenant tenant, Membership actor)
    {
        EnsureActiveOwner(tenant, actor);
        if (tenant.Status != TenantStatus.Suspended)
        {
            throw new InvalidOperationException("Only a suspended tenant can be resumed.");
        }
    }

    public static void EnsureCanBeginTenantDeletion(Tenant tenant, Membership actor)
    {
        EnsureActiveOwner(tenant, actor);
        if (tenant.Status != TenantStatus.Suspended)
        {
            throw new InvalidOperationException("A tenant must be suspended before deletion begins.");
        }
    }

    public static void EnsureCanSuspendMembership(
        Tenant tenant,
        Membership actor,
        Membership target)
    {
        EnsureActiveOwner(tenant, actor);
        EnsureSameTenant(tenant, target);
        if (tenant.Status != TenantStatus.Active || target.Status != MembershipStatus.Active)
        {
            throw new InvalidOperationException("Only an active membership in an active tenant can be suspended.");
        }
    }

    public static void EnsureCanReactivateMembership(
        Tenant tenant,
        Membership actor,
        Membership target)
    {
        EnsureActiveOwner(tenant, actor);
        EnsureSameTenant(tenant, target);
        if (tenant.Status != TenantStatus.Active || target.Status != MembershipStatus.Suspended)
        {
            throw new InvalidOperationException(
                "Only a suspended membership in an active tenant can be reactivated.");
        }
    }

    public static void EnsureCanDeprovisionMembership(
        Tenant tenant,
        Membership actor,
        Membership target,
        int activeOwnerCount)
    {
        EnsureActiveOwner(tenant, actor);
        EnsureSameTenant(tenant, target);
        if (activeOwnerCount < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(activeOwnerCount),
                "The active tenant must have an owner.");
        }

        if (tenant.Status is not (TenantStatus.Active or TenantStatus.Deleting)
            || target.Status is not (MembershipStatus.Active or MembershipStatus.Suspended))
        {
            throw new InvalidOperationException("The membership cannot be deprovisioned in its current state.");
        }

        if (target.Role == MembershipRole.Owner
            && target.Status == MembershipStatus.Active
            && activeOwnerCount == 1
            && tenant.Status != TenantStatus.Deleting)
        {
            throw new InvalidOperationException(
                "The last active owner cannot be deprovisioned outside tenant deletion.");
        }
    }

    private static void EnsureActiveOwner(Tenant tenant, Membership actor)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        ArgumentNullException.ThrowIfNull(actor);
        if (actor.TenantId != tenant.Id
            || actor.Role != MembershipRole.Owner
            || actor.Status != MembershipStatus.Active)
        {
            throw new IdentityAccessDeniedException("Tenant membership mutation is not permitted.");
        }
    }

    private static void EnsureSameTenant(Tenant tenant, Membership target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.TenantId != tenant.Id)
        {
            throw new IdentityAccessDeniedException("Tenant membership mutation is not permitted.");
        }
    }
}
