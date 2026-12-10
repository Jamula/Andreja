using Andreja.Modules.Identity;
using Andreja.Modules.OpenLoops;
using Andreja.Platform.Contracts.Proposals;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Andreja.Adapters.PostgreSql;

public sealed class AndrejaIdentityDbContext(
    DbContextOptions<AndrejaIdentityDbContext> options,
    ITenantPrincipalContextAccessor contextAccessor)
    : IdentityDbContext<AspNetIdentityUser, IdentityRole<Guid>, Guid>(options)
{
    internal const string IdentitySchema = "identity";

    public DbSet<Tenant> Tenants => Set<Tenant>();

    public DbSet<AppUser> AppUsers => Set<AppUser>();

    public DbSet<ExternalIdentity> ExternalIdentities => Set<ExternalIdentity>();

    public DbSet<Membership> Memberships => Set<Membership>();

    public DbSet<Principal> Principals => Set<Principal>();

    public DbSet<Contact> Contacts => Set<Contact>();

    public DbSet<IdentityBootstrapState> IdentityBootstrapStates =>
        Set<IdentityBootstrapState>();

    public DbSet<IdentityRecoveryCode> IdentityRecoveryCodes =>
        Set<IdentityRecoveryCode>();

    public DbSet<IdentitySecurityAuditRecord> IdentitySecurityAuditRecords =>
        Set<IdentitySecurityAuditRecord>();

    public DbSet<IdentityRecentAuthenticationGrant> IdentityRecentAuthenticationGrants =>
        Set<IdentityRecentAuthenticationGrant>();

    internal DbSet<OpenLoopTask> OpenLoopTasks => Set<OpenLoopTask>();

    internal DbSet<OpenLoopTaskAudit> OpenLoopTaskAudits => Set<OpenLoopTaskAudit>();

    internal DbSet<OpenLoopTaskReceipt> OpenLoopTaskReceipts => Set<OpenLoopTaskReceipt>();

    internal DbSet<ProposalRecord> Proposals => Set<ProposalRecord>();

    internal DbSet<ProposalAuditRecord> ProposalAudits => Set<ProposalAuditRecord>();

    internal DbSet<ProposalReceiptRecord> ProposalReceipts => Set<ProposalReceiptRecord>();

    internal DbSet<ApplicationImportRecord> ApplicationImports => Set<ApplicationImportRecord>();

    private TenantId CurrentTenantId =>
        contextAccessor.Current?.TenantId ?? new TenantId(Guid.Empty);

    protected override void OnModelCreating(ModelBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        base.OnModelCreating(builder);
        builder.HasDefaultSchema(IdentitySchema);

        ConfigureAspNetCoreIdentity(builder);
        ConfigureTenants(builder);
        ConfigureUsers(builder);
        ConfigureExternalIdentities(builder);
        ConfigurePrincipals(builder);
        ConfigureMemberships(builder);
        ConfigureContacts(builder);
        ConfigureIdentitySecurity(builder);
        ConfigureOpenLoopTasks(builder);
        ConfigureProposals(builder);
        ConfigurePortability(builder);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ValidateTenantWrites();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        ValidateTenantWrites();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private static void ConfigureAspNetCoreIdentity(ModelBuilder builder)
    {
        builder.Entity<AspNetIdentityUser>().ToTable("credential_users");
        builder.Entity<AspNetIdentityUser>()
            .Property(user => user.AppUserId)
            .HasConversion(id => id.Value, value => new AppUserId(value));
        builder.Entity<AspNetIdentityUser>()
            .HasIndex(user => user.AppUserId)
            .IsUnique();
        builder.Entity<IdentityRole<Guid>>().ToTable("roles");
        builder.Entity<IdentityUserRole<Guid>>().ToTable("user_roles");
        builder.Entity<IdentityUserClaim<Guid>>().ToTable("user_claims");
        builder.Entity<IdentityUserLogin<Guid>>().ToTable("user_logins");
        builder.Entity<IdentityRoleClaim<Guid>>().ToTable("role_claims");
        builder.Entity<IdentityUserToken<Guid>>().ToTable("user_tokens");
        builder.Entity<IdentityUserPasskey<Guid>>().ToTable("user_passkeys");

        builder.Entity<AspNetIdentityUser>()
            .HasOne<AppUser>()
            .WithOne()
            .HasForeignKey<AspNetIdentityUser>(user => user.AppUserId)
            .OnDelete(DeleteBehavior.Cascade);
    }

    private void ConfigureTenants(ModelBuilder builder)
    {
        builder.Entity<Tenant>(entity =>
        {
            entity.ToTable("tenants");
            entity.HasKey(tenant => tenant.Id);
            entity.Property(tenant => tenant.Id)
                .HasConversion(id => id.Value, value => new TenantId(value))
                .ValueGeneratedNever();
            entity.Property(tenant => tenant.NormalizedName).HasMaxLength(128);
            entity.Property(tenant => tenant.DisplayName).HasMaxLength(200);
            entity.Property(tenant => tenant.DataResidency).HasMaxLength(64);
            entity.Property(tenant => tenant.Plan).HasMaxLength(64);
            entity.HasIndex(tenant => tenant.NormalizedName).IsUnique();
            entity.HasQueryFilter(tenant => tenant.Id == CurrentTenantId);
        });
    }

    private void ConfigureUsers(ModelBuilder builder)
    {
        builder.Entity<AppUser>(entity =>
        {
            entity.ToTable("app_users");
            entity.HasKey(user => user.Id);
            entity.Property(user => user.Id)
                .HasConversion(id => id.Value, value => new AppUserId(value))
                .ValueGeneratedNever();
            entity.Property(user => user.PrimaryExternalIdentityId)
                .HasConversion(
                    id => id.HasValue ? id.Value.Value : (Guid?)null,
                    value => value.HasValue ? new ExternalIdentityId(value.Value) : null);
            entity.Property(user => user.DisplayName).HasMaxLength(200);
            entity.HasQueryFilter(
                user => Memberships.Any(
                    membership =>
                        membership.TenantId == CurrentTenantId
                        && membership.AppUserId == user.Id));
        });
    }

    private void ConfigureExternalIdentities(ModelBuilder builder)
    {
        builder.Entity<ExternalIdentity>(entity =>
        {
            entity.ToTable("external_identities");
            entity.HasKey(identity => identity.Id);
            entity.Property(identity => identity.Id)
                .HasConversion(id => id.Value, value => new ExternalIdentityId(value))
                .ValueGeneratedNever();
            entity.Property(identity => identity.AppUserId)
                .HasConversion(id => id.Value, value => new AppUserId(value));
            entity.Property(identity => identity.Issuer).HasMaxLength(512);
            entity.Property(identity => identity.Subject).HasMaxLength(512);
            entity.HasAlternateKey(identity => new { identity.AppUserId, identity.Id });
            entity.HasIndex(identity => new { identity.Issuer, identity.Subject }).IsUnique();
            entity.HasOne<AppUser>()
                .WithMany()
                .HasForeignKey(identity => identity.AppUserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasQueryFilter(
                identity => Memberships.Any(
                    membership =>
                        membership.TenantId == CurrentTenantId
                        && membership.AppUserId == identity.AppUserId));
        });

        builder.Entity<AppUser>()
            .HasOne<ExternalIdentity>()
            .WithMany()
            .HasForeignKey(user => new { user.Id, user.PrimaryExternalIdentityId })
            .HasPrincipalKey(identity => new { identity.AppUserId, identity.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }

    private void ConfigurePrincipals(ModelBuilder builder)
    {
        builder.Entity<Principal>(entity =>
        {
            entity.ToTable("principals");
            entity.HasKey(principal => principal.Id);
            entity.Property(principal => principal.Id)
                .HasConversion(id => id.Value, value => new PrincipalId(value))
                .ValueGeneratedNever();
            entity.Property(principal => principal.TenantId)
                .HasConversion(id => id.Value, value => new TenantId(value));
            entity.Property(principal => principal.AppUserId)
                .HasConversion(id => id.Value, value => new AppUserId(value));
            entity.Property(principal => principal.DisplayName).HasMaxLength(200);
            entity.HasAlternateKey(principal => new { principal.TenantId, principal.Id });
            entity.HasIndex(principal => new { principal.TenantId, principal.AppUserId }).IsUnique();
            entity.HasOne<Tenant>()
                .WithMany()
                .HasForeignKey(principal => principal.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<AppUser>()
                .WithMany()
                .HasForeignKey(principal => principal.AppUserId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasQueryFilter(principal => principal.TenantId == CurrentTenantId);
        });
    }

    private void ConfigureMemberships(ModelBuilder builder)
    {
        builder.Entity<Membership>(entity =>
        {
            entity.ToTable("memberships");
            entity.HasKey(membership => membership.Id);
            entity.Property(membership => membership.Id)
                .HasConversion(id => id.Value, value => new MembershipId(value))
                .ValueGeneratedNever();
            entity.Property(membership => membership.TenantId)
                .HasConversion(id => id.Value, value => new TenantId(value));
            entity.Property(membership => membership.AppUserId)
                .HasConversion(id => id.Value, value => new AppUserId(value));
            entity.Property(membership => membership.PrincipalId)
                .HasConversion(id => id.Value, value => new PrincipalId(value));
            entity.HasAlternateKey(membership => new { membership.TenantId, membership.Id });
            entity.HasAlternateKey(membership => new
            {
                membership.TenantId,
                membership.AppUserId,
                membership.PrincipalId,
            });
            entity.HasIndex(membership => new { membership.TenantId, membership.AppUserId }).IsUnique();
            entity.HasIndex(membership => new { membership.TenantId, membership.PrincipalId }).IsUnique();
            entity.HasOne<Tenant>()
                .WithMany()
                .HasForeignKey(membership => membership.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<AppUser>()
                .WithMany()
                .HasForeignKey(membership => membership.AppUserId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Principal>()
                .WithOne()
                .HasForeignKey<Membership>(
                    membership => new { membership.TenantId, membership.PrincipalId })
                .HasPrincipalKey<Principal>(
                    principal => new { principal.TenantId, principal.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasQueryFilter(membership => membership.TenantId == CurrentTenantId);
        });
    }

    private void ConfigureContacts(ModelBuilder builder)
    {
        builder.Entity<Contact>(entity =>
        {
            entity.ToTable("contacts");
            entity.HasKey(contact => contact.Id);
            entity.Property(contact => contact.Id)
                .HasConversion(id => id.Value, value => new ContactId(value))
                .ValueGeneratedNever();
            entity.Property(contact => contact.TenantId)
                .HasConversion(id => id.Value, value => new TenantId(value));
            entity.Property(contact => contact.LinkedPrincipalId)
                .HasConversion(
                    id => id.HasValue ? id.Value.Value : (Guid?)null,
                    value => value.HasValue ? new PrincipalId(value.Value) : null);
            entity.Property(contact => contact.NormalizedName).HasMaxLength(200);
            entity.Property(contact => contact.DisplayName).HasMaxLength(200);
            entity.HasAlternateKey(contact => new { contact.TenantId, contact.Id });
            entity.HasIndex(contact => new { contact.TenantId, contact.NormalizedName }).IsUnique();
            entity.HasOne<Tenant>()
                .WithMany()
                .HasForeignKey(contact => contact.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Principal>()
                .WithMany()
                .HasForeignKey(contact => new { contact.TenantId, contact.LinkedPrincipalId })
                .HasPrincipalKey(principal => new { principal.TenantId, principal.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasQueryFilter(contact => contact.TenantId == CurrentTenantId);
        });
    }

    private static void ConfigureIdentitySecurity(ModelBuilder builder)
    {
        builder.Entity<IdentityBootstrapState>(entity =>
        {
            entity.ToTable(
                "bootstrap_state",
                table => table.HasCheckConstraint(
                    "ck_bootstrap_state_singleton",
                    $"\"Id\" = '{IdentityBootstrapState.SingletonId:D}'::uuid"));
            entity.HasKey(state => state.Id);
            entity.Property(state => state.Id).ValueGeneratedNever();
            entity.HasOne<AspNetIdentityUser>()
                .WithOne()
            .HasForeignKey<IdentityBootstrapState>(state => state.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<IdentityRecoveryCode>(entity =>
        {
            entity.ToTable("recovery_codes");
            entity.HasKey(code => code.Id);
            entity.Property(code => code.Id).ValueGeneratedNever();
            entity.Property(code => code.LookupHash).HasMaxLength(32);
            entity.Property(code => code.Salt).HasMaxLength(16);
            entity.Property(code => code.VerificationHash).HasMaxLength(32);
            entity.HasIndex(code => code.LookupHash).IsUnique();
            entity.HasIndex(code => new { code.UserId, code.ConsumedAt, code.ExpiresAt });
            entity.HasOne<AspNetIdentityUser>()
                .WithMany()
                .HasForeignKey(code => code.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<IdentitySecurityAuditRecord>(entity =>
        {
            entity.ToTable("security_audit");
            entity.HasKey(audit => audit.Id);
            entity.Property(audit => audit.Id).ValueGeneratedNever();
            entity.Property(audit => audit.Operation).HasMaxLength(64);
            entity.HasIndex(audit => new
            {
                audit.UserId,
                audit.Operation,
                audit.OccurredAt,
            });
            entity.HasOne<AspNetIdentityUser>()
                .WithMany()
                .HasForeignKey(audit => audit.UserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<IdentityRecentAuthenticationGrant>(entity =>
        {
            entity.ToTable("recent_authentication_grants");
            entity.HasKey(grant => grant.Id);
            entity.Property(grant => grant.Id).ValueGeneratedNever();
            entity.Property(grant => grant.NonceHash).HasMaxLength(32);
            entity.HasIndex(grant => grant.NonceHash).IsUnique();
            entity.HasIndex(grant => new
            {
                grant.UserId,
                grant.ConsumedAt,
                grant.ExpiresAt,
            });
            entity.HasOne<AspNetIdentityUser>()
                .WithMany()
                .HasForeignKey(grant => grant.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }

    private void ConfigureOpenLoopTasks(ModelBuilder builder)
    {
        builder.Entity<OpenLoopTask>(entity =>
        {
            entity.ToTable("tasks", "open_loops");
            entity.HasKey(task => task.Id);
            entity.Property(task => task.TenantId)
                .HasConversion(id => id.Value, value => new TenantId(value));
            entity.Property(task => task.OwnerPrincipalId)
                .HasConversion(id => id.Value, value => new PrincipalId(value));
            entity.Property(task => task.Title).HasMaxLength(200);
            entity.Property(task => task.Details)
                .HasMaxLength(OpenLoopTask.MaximumEncodedDetailsLength);
            entity.Property(task => task.SourceKind).HasMaxLength(32);
            entity.Property(task => task.SourceReference).HasMaxLength(200);
            entity.Property(task => task.Version).IsConcurrencyToken();
            entity.Ignore(task => task.Tags);
            entity.Ignore(task => task.DisplayDetails);
            entity.Ignore(task => task.RecurrenceRule);
            entity.HasAlternateKey(task => new { task.TenantId, task.Id });
            entity.HasAlternateKey(task => new
            {
                task.TenantId,
                task.Id,
                task.OwnerPrincipalId,
            });
            entity.HasIndex(task => new { task.TenantId, task.OwnerPrincipalId, task.Status });
            entity.HasOne<Principal>()
                .WithMany()
                .HasForeignKey(task => new { task.TenantId, task.OwnerPrincipalId })
                .HasPrincipalKey(principal => new { principal.TenantId, principal.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasQueryFilter(task => task.TenantId == CurrentTenantId);
        });

        builder.Entity<OpenLoopTaskAudit>(entity =>
        {
            entity.ToTable("task_audit", "open_loops");
            entity.HasKey(audit => audit.Id);
            entity.Property(audit => audit.TenantId)
                .HasConversion(id => id.Value, value => new TenantId(value));
            entity.Property(audit => audit.ActorId)
                .HasConversion(id => id.Value, value => new PrincipalId(value));
            entity.Property(audit => audit.Operation).HasMaxLength(32);
            entity.Property(audit => audit.Outcome).HasMaxLength(32);
            entity.Property(audit => audit.SourceKind).HasMaxLength(32);
            entity.Property(audit => audit.SourceReference).HasMaxLength(200);
            entity.HasIndex(audit => new { audit.TenantId, audit.ResourceId, audit.OccurredAt });
            entity.HasQueryFilter(audit => audit.TenantId == CurrentTenantId);
        });

        builder.Entity<OpenLoopTaskReceipt>(entity =>
        {
            entity.ToTable("task_receipts", "open_loops");
            entity.HasKey(receipt => new
            {
                receipt.TenantId,
                receipt.ActorId,
                receipt.IdempotencyKey,
            });
            entity.Property(receipt => receipt.TenantId)
                .HasConversion(id => id.Value, value => new TenantId(value));
            entity.Property(receipt => receipt.ActorId)
                .HasConversion(id => id.Value, value => new PrincipalId(value));
            entity.Property(receipt => receipt.IdempotencyKey).HasMaxLength(128);
            entity.Property(receipt => receipt.Intent).HasMaxLength(256);
            entity.HasQueryFilter(receipt => receipt.TenantId == CurrentTenantId);
        });
    }

    private void ConfigureProposals(ModelBuilder builder)
    {
        builder.Entity<ProposalRecord>(entity =>
        {
            entity.ToTable("proposals", "control_plane");
            entity.HasKey(proposal => proposal.Id);
            entity.Property(proposal => proposal.TenantId)
                .HasConversion(id => id.Value, value => new TenantId(value));
            entity.Property(proposal => proposal.ActorId)
                .HasConversion(id => id.Value, value => new PrincipalId(value));
            entity.Property(proposal => proposal.ActorAppUserId)
                .HasConversion(id => id.Value, value => new AppUserId(value));
            entity.Property(proposal => proposal.SourceActorId)
                .HasConversion(id => id.Value, value => new PrincipalId(value));
            entity.Property(proposal => proposal.Purpose).HasMaxLength(64);
            entity.Property(proposal => proposal.SourceKind).HasMaxLength(32);
            entity.Property(proposal => proposal.SourceReference).HasMaxLength(200);
            entity.Property(proposal => proposal.Operation).HasMaxLength(128);
            entity.Property(proposal => proposal.ResourceReference).HasMaxLength(200);
            entity.Property(proposal => proposal.CanonicalPayload).HasMaxLength(8192);
            entity.Property(proposal => proposal.PayloadDigest).HasMaxLength(64);
            entity.Property(proposal => proposal.BeforeCanonical).HasMaxLength(8192);
            entity.Property(proposal => proposal.AfterCanonical).HasMaxLength(8192);
            entity.Property(proposal => proposal.Version).IsConcurrencyToken();
            entity.HasAlternateKey(proposal => new { proposal.TenantId, proposal.Id });
            entity.HasAlternateKey(proposal => new
            {
                proposal.TenantId,
                proposal.Id,
                proposal.ActorId,
            });
            entity.HasIndex(proposal => new
            {
                proposal.TenantId,
                proposal.ActorId,
                proposal.State,
                proposal.ExpiresAt,
            });
            entity.HasOne<Membership>()
                .WithMany()
                .HasForeignKey(proposal => new
                {
                    proposal.TenantId,
                    proposal.ActorAppUserId,
                    proposal.ActorId,
                })
                .HasPrincipalKey(membership => new
                {
                    membership.TenantId,
                    membership.AppUserId,
                    membership.PrincipalId,
                })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Principal>()
                .WithMany()
                .HasForeignKey(proposal => new { proposal.TenantId, proposal.SourceActorId })
                .HasPrincipalKey(principal => new { principal.TenantId, principal.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<OpenLoopTask>()
                .WithMany()
                .HasForeignKey(proposal => new
                {
                    proposal.TenantId,
                    proposal.ActiveTaskId,
                    proposal.ActorId,
                })
                .HasPrincipalKey(task => new
                {
                    task.TenantId,
                    task.Id,
                    task.OwnerPrincipalId,
                })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasQueryFilter(proposal => proposal.TenantId == CurrentTenantId);
        });

        builder.Entity<ProposalAuditRecord>(entity =>
        {
            entity.ToTable("proposal_audit", "control_plane");
            entity.HasKey(audit => audit.Id);
            entity.Property(audit => audit.TenantId)
                .HasConversion(id => id.Value, value => new TenantId(value));
            entity.Property(audit => audit.ActorId)
                .HasConversion(id => id.Value, value => new PrincipalId(value));
            entity.Property(audit => audit.SourceKind).HasMaxLength(32);
            entity.Property(audit => audit.SourceReference).HasMaxLength(200);
            entity.HasIndex(audit => new
            {
                audit.TenantId,
                audit.ProposalId,
                audit.OccurredAt,
            });
            entity.HasOne<Principal>()
                .WithMany()
                .HasForeignKey(audit => new { audit.TenantId, audit.ActorId })
                .HasPrincipalKey(principal => new { principal.TenantId, principal.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ProposalRecord>()
                .WithMany()
                .HasForeignKey(audit => new { audit.TenantId, audit.ProposalId })
                .HasPrincipalKey(proposal => new { proposal.TenantId, proposal.Id })
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasQueryFilter(audit => audit.TenantId == CurrentTenantId);
        });

        builder.Entity<ProposalReceiptRecord>(entity =>
        {
            entity.ToTable("proposal_receipts", "control_plane");
            entity.HasKey(receipt => new
            {
                receipt.TenantId,
                receipt.ActorId,
                receipt.IdempotencyKey,
            });
            entity.Property(receipt => receipt.TenantId)
                .HasConversion(id => id.Value, value => new TenantId(value));
            entity.Property(receipt => receipt.ActorId)
                .HasConversion(id => id.Value, value => new PrincipalId(value));
            entity.Property(receipt => receipt.IdempotencyKey).HasMaxLength(128);
            entity.Property(receipt => receipt.Intent).HasMaxLength(256);
            entity.HasOne<Principal>()
                .WithMany()
                .HasForeignKey(receipt => new { receipt.TenantId, receipt.ActorId })
                .HasPrincipalKey(principal => new { principal.TenantId, principal.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ProposalRecord>()
                .WithMany()
                .HasForeignKey(receipt => new
                {
                    receipt.TenantId,
                    receipt.ProposalId,
                    receipt.ActorId,
                })
                .HasPrincipalKey(proposal => new
                {
                    proposal.TenantId,
                    proposal.Id,
                    proposal.ActorId,
                })
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<OpenLoopTask>()
                .WithMany()
                .HasForeignKey(receipt => new
                {
                    receipt.TenantId,
                    receipt.TaskId,
                    receipt.ActorId,
                })
                .HasPrincipalKey(task => new
                {
                    task.TenantId,
                    task.Id,
                    task.OwnerPrincipalId,
                })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasQueryFilter(receipt => receipt.TenantId == CurrentTenantId);
        });
    }

    private static void ConfigurePortability(ModelBuilder builder)
    {
        builder.Entity<ApplicationImportRecord>(entity =>
        {
            entity.ToTable("application_imports", "control_plane");
            entity.HasKey(import => import.ExportId);
            entity.Property(import => import.ExportId).ValueGeneratedNever();
            entity.Property(import => import.ManifestSha256).HasMaxLength(64);
            entity.Property(import => import.TenantReference).HasMaxLength(64);
            entity.HasIndex(import => import.ManifestSha256).IsUnique();
        });
    }

    private void ValidateTenantWrites()
    {
        var tenantWrites = ChangeTracker.Entries()
            .Where(entry =>
                entry.State is EntityState.Added
                    or EntityState.Modified
                    or EntityState.Deleted)
            .Select(entry => entry.Entity switch
            {
                Tenant tenant => tenant.Id,
                Membership membership => membership.TenantId,
                Principal principal => principal.TenantId,
                Contact contact => contact.TenantId,
                OpenLoopTask task => task.TenantId,
                OpenLoopTaskAudit audit => audit.TenantId,
                OpenLoopTaskReceipt receipt => receipt.TenantId,
                ProposalRecord proposal => proposal.TenantId,
                ProposalAuditRecord audit => audit.TenantId,
                ProposalReceiptRecord receipt => receipt.TenantId,
                _ => (TenantId?)null,
            })
            .Where(tenantId => tenantId.HasValue)
            .Select(tenantId => tenantId.GetValueOrDefault())
            .ToArray();
        if (tenantWrites.Length == 0)
        {
            return;
        }

        var current = TenantPrincipalContext.Require(contextAccessor);
        foreach (var tenantId in tenantWrites)
        {
            if (tenantId != current.TenantId)
            {
                throw new IdentityAccessDeniedException(
                    "A write attempted to cross the resolved tenant boundary.");
            }
        }
    }
}
