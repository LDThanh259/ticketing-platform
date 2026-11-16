using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Ticketing.Identity.Infrastructure.Persistence.Auth;

namespace Ticketing.Identity.Infrastructure;

/// <summary>
/// Bootstrap admin (Phase 11): đảm bảo user Identity:BootstrapAdminEmail tồn tại
/// với status = active và được gán role 'admin' (global). Idempotent + an toàn khi
/// nhiều pod chạy cùng lúc (upsert + ON CONFLICT DO NOTHING).
/// </summary>
public interface IBootstrapAdminService
{
    Task BootstrapAsync(CancellationToken cancellationToken = default);
}

public sealed class PostgresBootstrapAdminService(
    IConfiguration configuration,
    TicketingIdentityOptions options,
    IServiceScopeFactory? scopeFactory = null) : IBootstrapAdminService
{
    public async Task BootstrapAsync(CancellationToken cancellationToken = default)
    {
        var email = Normalize(options.BootstrapAdminEmail);
        if (email is null)
        {
            return;
        }

        Guid userId = Guid.Empty;

        // D5: Ensure admin account in UserManager<ApplicationUser> with secure credential state
        if (scopeFactory is not null)
        {
            using var scope = scopeFactory.CreateScope();
            var userManager = scope.ServiceProvider.GetService<UserManager<ApplicationUser>>();
            if (userManager is not null)
            {
                var appUser = await userManager.FindByEmailAsync(email);
                if (appUser is null)
                {
                    appUser = new ApplicationUser
                    {
                        Id = Guid.NewGuid(),
                        UserName = email,
                        NormalizedUserName = userManager.NormalizeName(email),
                        Email = email,
                        NormalizedEmail = userManager.NormalizeEmail(email),
                        EmailConfirmed = true,
                        LockoutEnabled = true,
                        PasswordResetRequired = true,
                        CreatedAt = DateTime.UtcNow,
                        UpdatedAt = DateTime.UtcNow
                    };
                    await userManager.CreateAsync(appUser);
                }
                userId = appUser.Id;
            }
        }

        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var adminRoleId = await FindAdminRoleIdAsync(connection, transaction, cancellationToken);

        if (userId == Guid.Empty)
        {
            userId = await FindUserIdAsync(connection, transaction, email, cancellationToken)
                ?? await CreateOrAdoptUserAsync(connection, transaction, email, cancellationToken);
        }
        else
        {
            await using var upsert = new NpgsqlCommand(
                """
                INSERT INTO identity.users (id, external_subject, email, display_name, status, created_at, updated_at)
                VALUES (@id, @subject, @email, @display, 'active', now(), now())
                ON CONFLICT (id) DO UPDATE SET
                    external_subject = EXCLUDED.external_subject,
                    email = EXCLUDED.email,
                    display_name = EXCLUDED.display_name,
                    updated_at = now();
                """,
                connection, transaction);
            upsert.Parameters.AddWithValue("id", userId);
            upsert.Parameters.AddWithValue("subject", userId.ToString());
            upsert.Parameters.AddWithValue("email", email);
            upsert.Parameters.AddWithValue("display", DisplayName(email));
            await upsert.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var assign = new NpgsqlCommand(
            """
            INSERT INTO identity.user_roles (id, user_id, role_id, org_id, assigned_by, assigned_at, row_version)
            VALUES (@id, @user, @role, NULL, NULL, now(), 1)
            ON CONFLICT DO NOTHING;
            """,
            connection, transaction);
        assign.Parameters.AddWithValue("id", Guid.NewGuid());
        assign.Parameters.AddWithValue("user", userId);
        assign.Parameters.AddWithValue("role", adminRoleId);
        await assign.ExecuteNonQueryAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }

    private static string? Normalize(string? email) =>
        string.IsNullOrWhiteSpace(email) ? null : email.Trim().ToLowerInvariant();

    private static async Task<Guid> FindAdminRoleIdAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand(
            "SELECT id FROM identity.roles WHERE name = 'admin' AND scope = 'global' LIMIT 1;",
            connection, transaction);
        var scalar = await cmd.ExecuteScalarAsync(cancellationToken);
        return scalar is Guid id
            ? id
            : throw new InvalidOperationException("Seed roles not found: 'admin' role is missing. Run IIdentitySeeder before bootstrap admin.");
    }

    private static async Task<Guid?> FindUserIdAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string email,
        CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand(
            """
            SELECT id FROM identity.users
            WHERE external_subject = @subject
               OR (email = @email AND (external_subject IS NULL OR external_subject = ''))
            LIMIT 1;
            """,
            connection, transaction);
        cmd.Parameters.AddWithValue("subject", email);
        cmd.Parameters.AddWithValue("email", email);
        var scalar = await cmd.ExecuteScalarAsync(cancellationToken);
        return scalar is Guid id ? id : null;
    }

    private static async Task<Guid> CreateOrAdoptUserAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string email,
        CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand(
            """
            INSERT INTO identity.users (id, external_subject, email, display_name, status, created_at, updated_at)
            VALUES (@id, @subject, @email, @display, 'active', now(), now())
            ON CONFLICT (external_subject) DO UPDATE SET
                email = EXCLUDED.email,
                display_name = EXCLUDED.display_name,
                updated_at = now()
            RETURNING id;
            """,
            connection, transaction);
        cmd.Parameters.AddWithValue("id", Guid.NewGuid());
        cmd.Parameters.AddWithValue("subject", email);
        cmd.Parameters.AddWithValue("email", email);
        cmd.Parameters.AddWithValue("display", DisplayName(email));
        var scalar = await cmd.ExecuteScalarAsync(cancellationToken);
        return scalar is Guid id
            ? id
            : throw new InvalidOperationException("Bootstrap admin user upsert failed.");
    }

    private static string DisplayName(string email)
    {
        var at = email.IndexOf('@');
        return at > 0 ? email[..at] : email;
    }
}

public sealed class InMemoryBootstrapAdminService(
    InMemoryRbacStore rbac,
    InMemoryUserStore users,
    IUserRoleService userRoles,
    TicketingIdentityOptions options) : IBootstrapAdminService
{
    public Task BootstrapAsync(CancellationToken cancellationToken = default)
    {
        var email = Normalize(options.BootstrapAdminEmail);
        if (email is null)
        {
            return Task.CompletedTask;
        }

        var adminRole = rbac.Roles.Values.FirstOrDefault(r =>
            string.Equals(r.Name, "admin", StringComparison.OrdinalIgnoreCase) && r.Scope == "global");
        if (adminRole is null)
        {
            throw new InvalidOperationException("Seed roles not found: 'admin' role is missing. Run IIdentitySeeder before bootstrap admin.");
        }

        var user = users.Users.Values.FirstOrDefault(u =>
                string.Equals(u.ExternalSubject, email, StringComparison.OrdinalIgnoreCase))
            ?? users.Users.Values.FirstOrDefault(u =>
                string.IsNullOrWhiteSpace(u.ExternalSubject)
                && string.Equals(u.Email, email, StringComparison.OrdinalIgnoreCase));

        if (user is null)
        {
            var newId = Guid.NewGuid();
            user = users.Seed(newId, status: "active", externalSubject: newId.ToString(), email: email, displayName: DisplayName(email));
        }
        else if (user.ExternalSubject == email)
        {
            user = user with { ExternalSubject = user.Id.ToString() };
            users.Users[user.Id] = user;
            users.UsersBySubject[user.Id.ToString()] = user.Id;
        }

        return userRoles.AssignAsync(user.Id, adminRole.Id, null, null, cancellationToken);
    }

    private static string? Normalize(string? email) =>
        string.IsNullOrWhiteSpace(email) ? null : email.Trim().ToLowerInvariant();

    private static string DisplayName(string email)
    {
        var at = email.IndexOf('@');
        return at > 0 ? email[..at] : email;
    }
}