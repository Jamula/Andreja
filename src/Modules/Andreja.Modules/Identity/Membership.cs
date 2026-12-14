namespace Andreja.Modules.Identity;

public sealed class Membership
{
    private Membership()
    {
    }

    public Membership(
        MembershipId id,
        TenantId tenantId,
        AppUserId appUserId,
        PrincipalId principalId,
        MembershipRole role,
        MembershipStatus status = MembershipStatus.Active)
    {
        if (id.Value == Guid.Empty
            || tenantId.Value == Guid.Empty
            || appUserId.Value == Guid.Empty
            || principalId.Value == Guid.Empty)
        {
            throw new ArgumentException("IDs are required.");
        }

        Id = id;
        TenantId = tenantId;
        AppUserId = appUserId;
        PrincipalId = principalId;
        Role = role;
        Status = status;
    }

    public MembershipId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public AppUserId AppUserId { get; private set; }

    public PrincipalId PrincipalId { get; private set; }

    public MembershipRole Role { get; private set; }

    public MembershipStatus Status { get; private set; }

    public void Suspend()
    {
        if (Status != MembershipStatus.Active)
        {
            throw new InvalidOperationException("Only an active membership can be suspended.");
        }

        Status = MembershipStatus.Suspended;
    }

    public void Reactivate()
    {
        if (Status != MembershipStatus.Suspended)
        {
            throw new InvalidOperationException("Only a suspended membership can be reactivated.");
        }

        Status = MembershipStatus.Active;
    }

    public void Deprovision()
    {
        if (Status is not (MembershipStatus.Active or MembershipStatus.Suspended))
        {
            throw new InvalidOperationException("The membership cannot be deprovisioned in its current state.");
        }

        Status = MembershipStatus.Revoked;
    }
}
