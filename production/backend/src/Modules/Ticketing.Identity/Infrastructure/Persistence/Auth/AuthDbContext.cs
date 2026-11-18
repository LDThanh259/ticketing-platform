using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using OpenIddict.EntityFrameworkCore.Models;

namespace Ticketing.Identity.Infrastructure.Persistence.Auth;

public sealed class AuthDbContext : IdentityUserContext<ApplicationUser, Guid>
{
    public AuthDbContext(DbContextOptions<AuthDbContext> options) : base(options)
    {
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        base.OnConfiguring(optionsBuilder);
        optionsBuilder.ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
    }

    public DbSet<OpenIddictEntityFrameworkCoreApplication<Guid>> OpenIddictApplications => Set<OpenIddictEntityFrameworkCoreApplication<Guid>>();
    public DbSet<OpenIddictEntityFrameworkCoreAuthorization<Guid>> OpenIddictAuthorizations => Set<OpenIddictEntityFrameworkCoreAuthorization<Guid>>();
    public DbSet<OpenIddictEntityFrameworkCoreScope<Guid>> OpenIddictScopes => Set<OpenIddictEntityFrameworkCoreScope<Guid>>();
    public DbSet<OpenIddictEntityFrameworkCoreToken<Guid>> OpenIddictTokens => Set<OpenIddictEntityFrameworkCoreToken<Guid>>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // AuthDbContext chỉ sở hữu 4 bảng OpenIddict trong schema `auth`.
        // Các bảng ASP.NET Identity (users/roles/user_roles/...) thuộc IdentityDbContext
        // (schema identity) -> ExcludeFromMigrations để không context nào tạo hai lần.
        builder.HasDefaultSchema("auth");
        builder.UseOpenIddict<Guid>();

        builder.Entity<ApplicationUser>(b =>
        {
            b.ToTable("users", "identity", t => t.ExcludeFromMigrations());
            b.Property(e => e.Id).HasColumnName("id");
            b.Property(e => e.UserName).HasColumnName("user_name");
            b.Property(e => e.NormalizedUserName).HasColumnName("normalized_user_name");
            b.Property(e => e.Email).HasColumnName("email");
            b.Property(e => e.NormalizedEmail).HasColumnName("normalized_email");
            b.Property(e => e.EmailConfirmed).HasColumnName("email_confirmed");
            b.Property(e => e.PasswordHash).HasColumnName("password_hash");
            b.Property(e => e.SecurityStamp).HasColumnName("security_stamp");
            b.Property(e => e.ConcurrencyStamp).HasColumnName("concurrency_stamp");
            b.Property(e => e.PhoneNumber).HasColumnName("phone_number");
            b.Property(e => e.PhoneNumberConfirmed).HasColumnName("phone_number_confirmed");
            b.Property(e => e.TwoFactorEnabled).HasColumnName("two_factor_enabled");
            b.Property(e => e.LockoutEnd).HasColumnName("lockout_end");
            b.Property(e => e.LockoutEnabled).HasColumnName("lockout_enabled");
            b.Property(e => e.AccessFailedCount).HasColumnName("access_failed_count");
            b.Property(e => e.LegacyKeycloakSubject)
                .HasColumnName("legacy_keycloak_subject")
                .HasMaxLength(512);
            b.Property(e => e.PasswordResetRequired)
                .HasColumnName("password_reset_required")
                .HasDefaultValue(true);
            b.Property(e => e.CreatedAt)
                .HasColumnName("created_at")
                .HasDefaultValueSql("now()");
            b.Property(e => e.UpdatedAt)
                .HasColumnName("updated_at")
                .HasDefaultValueSql("now()");
            b.HasIndex(e => e.NormalizedEmail)
                .IsUnique()
                .HasDatabaseName("auth_users_normalized_email_uq")
                .HasFilter("normalized_email IS NOT NULL");
            b.HasIndex(e => e.LegacyKeycloakSubject)
                .IsUnique()
                .HasDatabaseName("auth_users_legacy_keycloak_subject_uq")
                .HasFilter("legacy_keycloak_subject IS NOT NULL");
        });

        builder.Entity<IdentityUserClaim<Guid>>(b =>
        {
            b.ToTable("user_claims", "identity", t => t.ExcludeFromMigrations());
            b.Property(e => e.Id).HasColumnName("id");
            b.Property(e => e.UserId).HasColumnName("user_id");
            b.Property(e => e.ClaimType).HasColumnName("claim_type");
            b.Property(e => e.ClaimValue).HasColumnName("claim_value");
        });
        builder.Entity<IdentityUserLogin<Guid>>(b =>
        {
            b.ToTable("user_logins", "identity", t => t.ExcludeFromMigrations());
            b.Property(e => e.LoginProvider).HasColumnName("login_provider");
            b.Property(e => e.ProviderKey).HasColumnName("provider_key");
            b.Property(e => e.ProviderDisplayName).HasColumnName("provider_display_name");
            b.Property(e => e.UserId).HasColumnName("user_id");
        });
        builder.Entity<IdentityUserToken<Guid>>(b =>
        {
            b.ToTable("user_tokens", "identity", t => t.ExcludeFromMigrations());
            b.Property(e => e.UserId).HasColumnName("user_id");
            b.Property(e => e.LoginProvider).HasColumnName("login_provider");
            b.Property(e => e.Name).HasColumnName("name");
            b.Property(e => e.Value).HasColumnName("value");
        });

        builder.Entity<OpenIddictEntityFrameworkCoreApplication<Guid>>().ToTable("openiddict_applications", "auth");
        builder.Entity<OpenIddictEntityFrameworkCoreAuthorization<Guid>>().ToTable("openiddict_authorizations", "auth");
        builder.Entity<OpenIddictEntityFrameworkCoreScope<Guid>>().ToTable("openiddict_scopes", "auth");
        builder.Entity<OpenIddictEntityFrameworkCoreToken<Guid>>().ToTable("openiddict_tokens", "auth");
    }
}
