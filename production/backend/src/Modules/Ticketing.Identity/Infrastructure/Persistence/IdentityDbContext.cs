using Microsoft.EntityFrameworkCore;

namespace Ticketing.Identity.Infrastructure.Persistence;

/// <summary>
/// EF Core DbContext cho Identity module.
/// Quản lý: users, sessions, organizations.
/// Schema: public (sẽ chuyển sang identity.* khi tách schema theo module).
/// </summary>
public sealed class IdentityDbContext : DbContext
{
    public IdentityDbContext(DbContextOptions<IdentityDbContext> options) : base(options) { }

    public DbSet<UserEntity> Users => Set<UserEntity>();
    public DbSet<SessionEntity> Sessions => Set<SessionEntity>();
    public DbSet<OrganizationEntity> Organizations => Set<OrganizationEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<UserEntity>(b =>
        {
            b.ToTable("users");
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).HasColumnName("id");
            b.Property(e => e.ExternalSubject).HasColumnName("external_subject").IsRequired();
            b.Property(e => e.EmailNormalized).HasColumnName("email_normalized");
            b.Property(e => e.DisplayName).HasColumnName("display_name");
            b.Property(e => e.Status).HasColumnName("status").IsRequired().HasDefaultValue("active");
            b.Property(e => e.SecurityStamp).HasColumnName("security_stamp");
            b.Property(e => e.CreatedAt).HasColumnName("created_at").IsRequired();
            b.HasIndex(e => e.ExternalSubject).IsUnique().HasDatabaseName("users_external_subject_uq");
        });

        modelBuilder.Entity<SessionEntity>(b =>
        {
            b.ToTable("sessions");
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).HasColumnName("id");
            b.Property(e => e.IdHash).HasColumnName("id_hash").IsRequired();
            b.Property(e => e.UserId).HasColumnName("user_id");
            b.Property(e => e.GuestId).HasColumnName("guest_id");
            b.Property(e => e.AuthStrength).HasColumnName("auth_strength").IsRequired().HasDefaultValue("none");
            b.Property(e => e.AccessTokenEncrypted).HasColumnName("access_token_encrypted");
            b.Property(e => e.RefreshTokenEncrypted).HasColumnName("refresh_token_encrypted");
            b.Property(e => e.IdTokenEncrypted).HasColumnName("id_token_encrypted");
            b.Property(e => e.CsrfTokenHash).HasColumnName("csrf_token_hash");
            b.Property(e => e.ExpiresAt).HasColumnName("expires_at").IsRequired();
            b.Property(e => e.RevokedAt).HasColumnName("revoked_at");
            b.Property(e => e.LastSeenAt).HasColumnName("last_seen_at").IsRequired();
            b.Property(e => e.CreatedAt).HasColumnName("created_at").IsRequired();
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
    }
}

public sealed class UserEntity
{
    public Guid Id { get; set; }
    public string ExternalSubject { get; set; } = null!;
    public string? EmailNormalized { get; set; }
    public string? DisplayName { get; set; }
    public string Status { get; set; } = "active";
    public string? SecurityStamp { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class SessionEntity
{
    public Guid Id { get; set; }
    public string IdHash { get; set; } = null!;
    public Guid? UserId { get; set; }
    public Guid? GuestId { get; set; }
    public string AuthStrength { get; set; } = "none";
    public string? AccessTokenEncrypted { get; set; }
    public string? RefreshTokenEncrypted { get; set; }
    public string? IdTokenEncrypted { get; set; }
    public string? CsrfTokenHash { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public DateTime LastSeenAt { get; set; } = DateTime.UtcNow;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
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
