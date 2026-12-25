using Microsoft.EntityFrameworkCore;

namespace Ticketing.Identity.Infrastructure.Persistence;

/// <summary>
/// EF Core DbContext cho Identity module.
/// Quản lý: users, sessions, organizations, roles, permissions, role_permissions,
/// user_roles, user_permissions, organization_members, audit_logs, outbox_events.
/// Schema: public (sẽ chuyển sang identity.* khi tách schema theo module).
/// </summary>
public sealed class IdentityDbContext : DbContext
{
    public IdentityDbContext(DbContextOptions<IdentityDbContext> options) : base(options) { }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        base.OnConfiguring(optionsBuilder);
        optionsBuilder.ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
    }

    public DbSet<UserEntity> Users => Set<UserEntity>();
    public DbSet<SessionEntity> Sessions => Set<SessionEntity>();
    public DbSet<OrganizationEntity> Organizations => Set<OrganizationEntity>();
    public DbSet<OrganizationMemberEntity> OrganizationMembers => Set<OrganizationMemberEntity>();
    public DbSet<RoleEntity> Roles => Set<RoleEntity>();
    public DbSet<PermissionEntity> Permissions => Set<PermissionEntity>();
    public DbSet<RolePermissionEntity> RolePermissions => Set<RolePermissionEntity>();
    public DbSet<UserRoleEntity> UserRoles => Set<UserRoleEntity>();
    public DbSet<UserPermissionEntity> UserPermissions => Set<UserPermissionEntity>();
    public DbSet<AuditLogEntity> AuditLogs => Set<AuditLogEntity>();
    public DbSet<OutboxEventEntity> OutboxEvents => Set<OutboxEventEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("identity");

        modelBuilder.Entity<UserEntity>(b =>
        {
            b.ToTable("users");
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).HasColumnName("id");
            b.Property(e => e.ExternalSubject).HasColumnName("external_subject").IsRequired();
            b.Property(e => e.Email).HasColumnName("email");
            b.Property(e => e.DisplayName).HasColumnName("display_name");
            b.Property(e => e.Status).HasColumnName("status").IsRequired().HasDefaultValue("active");
            b.Property(e => e.SecurityStamp).HasColumnName("security_stamp");
            b.Property(e => e.LockedUntil).HasColumnName("lockout_end");
            b.Property(e => e.LockReason).HasColumnName("lock_reason");
            b.Property(e => e.BanReason).HasColumnName("ban_reason");
            b.Property(e => e.FailedLoginCount).HasColumnName("access_failed_count").IsRequired().HasDefaultValue(0);
            b.Property(e => e.LastFailedLoginAt).HasColumnName("last_failed_login_at");
            b.Property(e => e.LastLoginAt).HasColumnName("last_login_at");
            b.Property(e => e.RowVersion).HasColumnName("row_version").IsRequired().HasDefaultValue(1);
            b.Property(e => e.CreatedAt).HasColumnName("created_at").IsRequired();
            b.Property(e => e.UpdatedAt).HasColumnName("updated_at").IsRequired().HasDefaultValueSql("now()");
            b.HasIndex(e => e.ExternalSubject).IsUnique().HasDatabaseName("users_external_subject_uq");
            b.ToTable("users", t => t.HasCheckConstraint("users_status_chk", "status IN ('active', 'locked', 'banned', 'disabled', 'pending')"));
        });

        modelBuilder.Entity<SessionEntity>(b =>
        {
            b.ToTable("sessions");
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).HasColumnName("id");
            b.Property(e => e.IdHash).HasColumnName("id_hash").IsRequired();
            b.Property(e => e.UserId).HasColumnName("user_id");
            b.Property(e => e.GuestId).HasColumnName("guest_id");
            b.Property(e => e.ExternalSubject).HasColumnName("external_subject");
            b.Property(e => e.AuthStrength).HasColumnName("auth_strength").IsRequired().HasDefaultValue("oidc");
            b.Property(e => e.AccessTokenEncrypted).HasColumnName("access_token_encrypted");
            b.Property(e => e.RefreshTokenEncrypted).HasColumnName("refresh_token_encrypted");
            b.Property(e => e.IdTokenEncrypted).HasColumnName("id_token_encrypted");
            b.Property(e => e.CsrfTokenHash).HasColumnName("csrf_token_hash");
            b.Property(e => e.ExpiresAt).HasColumnName("expires_at").IsRequired();
            b.Property(e => e.RevokedAt).HasColumnName("revoked_at");
            b.Property(e => e.LastSeenAt).HasColumnName("last_seen_at").IsRequired();
            b.Property(e => e.CreatedAt).HasColumnName("created_at").IsRequired();
            b.Property(e => e.RowVersion).HasColumnName("row_version").IsRequired().HasDefaultValue(1);
            b.HasIndex(e => e.IdHash).IsUnique().HasDatabaseName("sessions_id_hash_uq");
            b.HasIndex(e => new { e.ExpiresAt }).HasDatabaseName("sessions_expires_at_idx")
                .HasFilter("revoked_at IS NULL");
            b.HasIndex(e => e.UserId).HasDatabaseName("sessions_user_id_idx")
                .HasFilter("user_id IS NOT NULL");
            b.ToTable("sessions", t =>
            {
                t.HasCheckConstraint("sessions_owner_chk", "user_id IS NOT NULL OR guest_id IS NOT NULL");
            });
        });

        modelBuilder.Entity<OrganizationEntity>(b =>
        {
            b.ToTable("organizations");
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).HasColumnName("id");
            b.Property(e => e.LegalName).HasColumnName("legal_name").IsRequired();
            b.Property(e => e.DisplayName).HasColumnName("display_name").IsRequired();
            b.Property(e => e.Status).HasColumnName("status").IsRequired().HasDefaultValue("active");
            b.Property(e => e.Version).HasColumnName("version").IsRequired().HasDefaultValue(1);
            b.Property(e => e.Slug).HasColumnName("slug");
            b.Property(e => e.CreatedAt).HasColumnName("created_at").IsRequired();
            b.Property(e => e.UpdatedAt).HasColumnName("updated_at").IsRequired();
            b.HasIndex(e => e.Slug).IsUnique().HasDatabaseName("organizations_slug_uq")
                .HasFilter("slug IS NOT NULL");
        });

        modelBuilder.Entity<OrganizationMemberEntity>(b =>
        {
            b.ToTable("organization_members");
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).HasColumnName("id");
            b.Property(e => e.OrgId).HasColumnName("org_id").IsRequired();
            b.Property(e => e.UserId).HasColumnName("user_id").IsRequired();
            b.Property(e => e.Status).HasColumnName("status").IsRequired().HasDefaultValue("active");
            b.Property(e => e.JoinedAt).HasColumnName("joined_at").IsRequired();
            b.Property(e => e.UpdatedAt).HasColumnName("updated_at").IsRequired().HasDefaultValueSql("now()");
            b.Property(e => e.RowVersion).HasColumnName("row_version").IsRequired().HasDefaultValue(1);
            b.Property(e => e.MembershipGeneration).HasColumnName("membership_generation").IsRequired().HasDefaultValue(1);
            b.Property(e => e.SuspendedAt).HasColumnName("suspended_at");
            b.HasIndex(e => new { e.OrgId, e.UserId }).IsUnique().HasDatabaseName("organization_members_org_user_uq");
            b.HasIndex(e => e.UserId).HasDatabaseName("organization_members_user_id_idx");
            b.HasOne<OrganizationEntity>().WithMany().HasForeignKey(e => e.OrgId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<UserEntity>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Cascade);
            b.ToTable("organization_members", t =>
            {
                t.HasCheckConstraint("organization_members_status_chk", "status IN ('active', 'suspended', 'left')");
                t.HasCheckConstraint("organization_members_generation_chk", "membership_generation >= 1");
                t.HasCheckConstraint("organization_members_suspended_at_chk", "(status = 'suspended') = (suspended_at IS NOT NULL)");
            });
        });

        modelBuilder.Entity<RoleEntity>(b =>
        {
            b.ToTable("roles");
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).HasColumnName("id");
            b.Property(e => e.Name).HasColumnName("name").IsRequired();
            b.Property(e => e.Description).HasColumnName("description");
            b.Property(e => e.Scope).HasColumnName("scope").IsRequired().HasDefaultValue("global");
            b.Property(e => e.IsSystem).HasColumnName("is_system").IsRequired().HasDefaultValue(false);
            b.Property(e => e.PermissionVersion).HasColumnName("permission_version").IsRequired().HasDefaultValue(1);
            b.Property(e => e.RowVersion).HasColumnName("row_version").IsRequired().HasDefaultValue(1);
            b.Property(e => e.CreatedAt).HasColumnName("created_at").IsRequired();
            b.Property(e => e.UpdatedAt).HasColumnName("updated_at").IsRequired().HasDefaultValueSql("now()");
            b.HasIndex(e => e.Name).IsUnique().HasDatabaseName("roles_name_uq");
            b.HasIndex(e => e.Scope).HasDatabaseName("roles_scope_idx");
            b.ToTable("roles", t => t.HasCheckConstraint("roles_scope_chk", "scope IN ('global', 'organization')"));
        });

        modelBuilder.Entity<PermissionEntity>(b =>
        {
            b.ToTable("permissions");
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).HasColumnName("id");
            b.Property(e => e.Key).HasColumnName("key").IsRequired();
            b.Property(e => e.Module).HasColumnName("module").IsRequired();
            b.Property(e => e.Scope).HasColumnName("scope").IsRequired().HasDefaultValue("both");
            b.Property(e => e.Description).HasColumnName("description");
            b.Property(e => e.CreatedAt).HasColumnName("created_at").IsRequired();
            b.Property(e => e.UpdatedAt).HasColumnName("updated_at").IsRequired().HasDefaultValueSql("now()");
            b.HasIndex(e => e.Key).IsUnique().HasDatabaseName("permissions_key_uq");
            b.HasIndex(e => e.Module).HasDatabaseName("permissions_module_idx");
            b.ToTable("permissions", t => t.HasCheckConstraint("permissions_scope_chk", "scope IN ('global', 'organization', 'both')"));
        });

        modelBuilder.Entity<RolePermissionEntity>(b =>
        {
            b.ToTable("role_permissions");
            b.HasKey(e => new { e.RoleId, e.PermissionId });
            b.Property(e => e.RoleId).HasColumnName("role_id");
            b.Property(e => e.PermissionId).HasColumnName("permission_id");
            b.Property(e => e.CreatedAt).HasColumnName("created_at").IsRequired();
            b.HasOne<RoleEntity>().WithMany().HasForeignKey(e => e.RoleId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<PermissionEntity>().WithMany().HasForeignKey(e => e.PermissionId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UserRoleEntity>(b =>
        {
            b.ToTable("user_roles");
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).HasColumnName("id");
            b.Property(e => e.UserId).HasColumnName("user_id").IsRequired();
            b.Property(e => e.RoleId).HasColumnName("role_id").IsRequired();
            b.Property(e => e.OrgId).HasColumnName("org_id");
            b.Property(e => e.AssignedBy).HasColumnName("assigned_by");
            b.Property(e => e.AssignedAt).HasColumnName("assigned_at").IsRequired();
            b.Property(e => e.RowVersion).HasColumnName("row_version").IsRequired().HasDefaultValue(1);
            b.HasIndex(e => new { e.UserId, e.RoleId }).IsUnique().HasDatabaseName("user_roles_global_uq")
                .HasFilter("org_id IS NULL");
            b.HasIndex(e => new { e.UserId, e.RoleId, e.OrgId }).IsUnique().HasDatabaseName("user_roles_org_uq")
                .HasFilter("org_id IS NOT NULL");
            b.HasOne<UserEntity>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<RoleEntity>().WithMany().HasForeignKey(e => e.RoleId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<OrganizationEntity>().WithMany().HasForeignKey(e => e.OrgId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<UserPermissionEntity>(b =>
        {
            b.ToTable("user_permissions");
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).HasColumnName("id");
            b.Property(e => e.UserId).HasColumnName("user_id").IsRequired();
            b.Property(e => e.PermissionId).HasColumnName("permission_id").IsRequired();
            b.Property(e => e.OrgId).HasColumnName("org_id");
            b.Property(e => e.Effect).HasColumnName("effect").IsRequired().HasDefaultValue("allow");
            b.Property(e => e.AssignedBy).HasColumnName("assigned_by");
            b.Property(e => e.AssignedAt).HasColumnName("assigned_at").IsRequired();
            b.Property(e => e.RowVersion).HasColumnName("row_version").IsRequired().HasDefaultValue(1);
            b.HasIndex(e => new { e.UserId, e.PermissionId }).IsUnique().HasDatabaseName("user_permissions_global_uq")
                .HasFilter("org_id IS NULL");
            b.HasIndex(e => new { e.UserId, e.PermissionId, e.OrgId }).IsUnique().HasDatabaseName("user_permissions_org_uq")
                .HasFilter("org_id IS NOT NULL");
            b.HasOne<UserEntity>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<PermissionEntity>().WithMany().HasForeignKey(e => e.PermissionId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<OrganizationEntity>().WithMany().HasForeignKey(e => e.OrgId).OnDelete(DeleteBehavior.Restrict);
            b.ToTable("user_permissions", t => t.HasCheckConstraint("user_permissions_effect_chk", "effect IN ('allow', 'deny')"));
        });

        modelBuilder.Entity<AuditLogEntity>(b =>
        {
            b.ToTable("audit_logs");
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).HasColumnName("id");
            b.Property(e => e.ActorUserId).HasColumnName("actor_user_id");
            b.Property(e => e.Action).HasColumnName("action").IsRequired();
            b.Property(e => e.TargetType).HasColumnName("target_type");
            b.Property(e => e.TargetId).HasColumnName("target_id");
            b.Property(e => e.MetadataJson).HasColumnName("metadata_json");
            b.Property(e => e.IpAddress).HasColumnName("ip_address");
            b.Property(e => e.UserAgent).HasColumnName("user_agent");
            b.Property(e => e.CreatedAt).HasColumnName("created_at").IsRequired();
            b.HasIndex(e => e.ActorUserId).HasDatabaseName("audit_logs_actor_user_id_idx");
            b.HasIndex(e => e.CreatedAt).HasDatabaseName("audit_logs_created_at_idx");
            b.HasOne<UserEntity>().WithMany().HasForeignKey(e => e.ActorUserId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<OutboxEventEntity>(b =>
        {
            b.ToTable("outbox_events");
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).HasColumnName("id");
            b.Property(e => e.EventType).HasColumnName("event_type").IsRequired();
            b.Property(e => e.PayloadJson).HasColumnName("payload_json").IsRequired();
            b.Property(e => e.Status).HasColumnName("status").IsRequired().HasDefaultValue("pending");
            b.Property(e => e.RetryCount).HasColumnName("retry_count").IsRequired().HasDefaultValue(0);
            b.Property(e => e.CreatedAt).HasColumnName("created_at").IsRequired();
            b.Property(e => e.PublishedAt).HasColumnName("published_at");
            b.HasIndex(e => new { e.Status, e.CreatedAt }).HasDatabaseName("outbox_events_status_created_at_idx");
            b.ToTable("outbox_events", t => t.HasCheckConstraint("outbox_events_status_chk", "status IN ('pending', 'published', 'failed')"));
        });
    }
}

public sealed class UserEntity
{
    public Guid Id { get; set; }
    public string ExternalSubject { get; set; } = null!;
    public string? Email { get; set; }
    public string? DisplayName { get; set; }
    public string Status { get; set; } = "active";
    public string? SecurityStamp { get; set; }
    public DateTime? LockedUntil { get; set; }
    public string? LockReason { get; set; }
    public string? BanReason { get; set; }
    public int FailedLoginCount { get; set; }
    public DateTime? LastFailedLoginAt { get; set; }
    public DateTime? LastLoginAt { get; set; }
    public int RowVersion { get; set; } = 1;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class SessionEntity
{
    public Guid Id { get; set; }
    public string IdHash { get; set; } = null!;
    public Guid? UserId { get; set; }
    public Guid? GuestId { get; set; }
    public string? ExternalSubject { get; set; }
    public string AuthStrength { get; set; } = "oidc";
    public string? AccessTokenEncrypted { get; set; }
    public string? RefreshTokenEncrypted { get; set; }
    public string? IdTokenEncrypted { get; set; }
    public string? CsrfTokenHash { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public DateTime LastSeenAt { get; set; } = DateTime.UtcNow;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public int RowVersion { get; set; } = 1;
}

public sealed class OrganizationEntity
{
    public Guid Id { get; set; }
    public string LegalName { get; set; } = null!;
    public string DisplayName { get; set; } = null!;
    public string Status { get; set; } = "active";
    public int Version { get; set; } = 1;
    public string? Slug { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class OrganizationMemberEntity
{
    public Guid Id { get; set; }
    public Guid OrgId { get; set; }
    public Guid UserId { get; set; }
    public string Status { get; set; } = "active";
    public DateTime JoinedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public int RowVersion { get; set; } = 1;
    /// <summary>Tăng mỗi lần thành viên đã rời quay lại tổ chức; xem <c>OrganizationMemberTransition</c>.</summary>
    public int MembershipGeneration { get; set; } = 1;
    /// <summary>Thời điểm bắt đầu tạm ngưng hiện tại; null khi không tạm ngưng.</summary>
    public DateTime? SuspendedAt { get; set; }
}

public sealed class RoleEntity
{
    public Guid Id { get; set; }
    public string Name { get; set; } = null!;
    public string? Description { get; set; }
    public string Scope { get; set; } = "global";
    public bool IsSystem { get; set; }
    public int PermissionVersion { get; set; } = 1;
    public int RowVersion { get; set; } = 1;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class PermissionEntity
{
    public Guid Id { get; set; }
    public string Key { get; set; } = null!;
    public string Module { get; set; } = null!;
    public string Scope { get; set; } = "both";
    public string? Description { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class RolePermissionEntity
{
    public Guid RoleId { get; set; }
    public Guid PermissionId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class UserRoleEntity
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid RoleId { get; set; }
    public Guid? OrgId { get; set; }
    public Guid? AssignedBy { get; set; }
    public DateTime AssignedAt { get; set; } = DateTime.UtcNow;
    public int RowVersion { get; set; } = 1;
}

public sealed class UserPermissionEntity
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid PermissionId { get; set; }
    public Guid? OrgId { get; set; }
    public string Effect { get; set; } = "allow";
    public Guid? AssignedBy { get; set; }
    public DateTime AssignedAt { get; set; } = DateTime.UtcNow;
    public int RowVersion { get; set; } = 1;
}

public sealed class AuditLogEntity
{
    public Guid Id { get; set; }
    public Guid? ActorUserId { get; set; }
    public string Action { get; set; } = null!;
    public string? TargetType { get; set; }
    public string? TargetId { get; set; }
    public string? MetadataJson { get; set; }
    public string? IpAddress { get; set; }
    public string? UserAgent { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class OutboxEventEntity
{
    public Guid Id { get; set; }
    public string EventType { get; set; } = null!;
    public string PayloadJson { get; set; } = null!;
    public string Status { get; set; } = "pending";
    public int RetryCount { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? PublishedAt { get; set; }
}
