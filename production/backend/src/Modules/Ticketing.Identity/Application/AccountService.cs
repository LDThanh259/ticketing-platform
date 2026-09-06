using System.Text.Json;
using System.Collections.Concurrent;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Ticketing.Core.Resources;
using Ticketing.Identity.Infrastructure;
using Ticketing.Identity.Infrastructure.Persistence.Auth;

namespace Ticketing.Identity.Application;

public interface IAccountService
{
    Task<AccountActionResult> RegisterAsync(RegisterAccountRequest request, CancellationToken cancellationToken = default);
    Task<AccountActionResult> ResendConfirmationAsync(ResendConfirmationRequest request, CancellationToken cancellationToken = default);
    Task<AccountActionResult> ConfirmEmailAsync(ConfirmEmailRequest request, CancellationToken cancellationToken = default);
    Task<AccountActionResult> ForgotPasswordAsync(ForgotPasswordRequest request, CancellationToken cancellationToken = default);
    Task<AccountActionResult> ResetPasswordAsync(ResetPasswordRequest request, CancellationToken cancellationToken = default);
    Task<AccountActionResult> ChangePasswordAsync(ChangePasswordRequest request, CancellationToken cancellationToken = default);
    Task<AccountLoginResult> LoginAsync(LoginAccountRequest request, CancellationToken cancellationToken = default);
}

public sealed record RegisterAccountRequest(string Email, string Password, string? DisplayName, string TermsVersion);
public sealed record ResendConfirmationRequest(string Email);
public sealed record ConfirmEmailRequest(Guid UserId, string Token);
public sealed record ForgotPasswordRequest(string Email);
public sealed record ResetPasswordRequest(Guid UserId, string Token, string NewPassword);
public sealed record ChangePasswordRequest(Guid UserId, string CurrentPassword, string NewPassword);
public sealed record LoginAccountRequest(string Email, string Password, string ContinueUrl = "/");
public sealed record AccountActionResult(int Status, int Code, string Message);
public sealed record AccountLoginResult(int Status, int Code, string Message, Guid? UserId = null, string? Email = null, string ContinueUrl = "/");

public sealed class AccountService(
    UserManager<ApplicationUser> users,
    AuthDbContext db,
    ISessionStore sessions,
    IAuditLogService audit) : IAccountService
{
    private const string Accepted = "Account action accepted.";
    private const string Invalid = "Email confirmation token is invalid.";

    public async Task<AccountActionResult> RegisterAsync(RegisterAccountRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Email)
            || string.IsNullOrWhiteSpace(request.Password)
            || string.IsNullOrWhiteSpace(request.TermsVersion))
        {
            return new AccountActionResult(StatusCodes.Status400BadRequest, BusinessErrorCodes.ValidationError, "Email, password and termsVersion are required.");
        }

        var email = request.Email.Trim();
        var normalizedEmail = users.NormalizeEmail(email);
        if (await users.Users.AnyAsync(u => u.NormalizedEmail == normalizedEmail, cancellationToken))
        {
            return AcceptedResult();
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            NormalizedUserName = users.NormalizeName(email),
            Email = email,
            NormalizedEmail = normalizedEmail,
            EmailConfirmed = false,
            LockoutEnabled = true,
            PasswordResetRequired = false,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        var result = await users.CreateAsync(user, request.Password);
        if (!result.Succeeded)
        {
            if (result.Errors.Any(e => e.Code.Contains("Duplicate", StringComparison.OrdinalIgnoreCase)))
            {
                return AcceptedResult();
            }

            return new AccountActionResult(
                StatusCodes.Status400BadRequest,
                BusinessErrorCodes.ValidationError,
                string.Join("; ", result.Errors.Select(e => e.Description)));
        }

        await CreatePublicUserAsync(user.Id, email, request.DisplayName, cancellationToken);
        await AssignCustomerRoleIfPresentAsync(user.Id, cancellationToken);
        await EnqueueConfirmationAsync(user, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return AcceptedResult();
    }

    public async Task<AccountActionResult> ResendConfirmationAsync(ResendConfirmationRequest request, CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(request.Email))
        {
            var normalizedEmail = users.NormalizeEmail(request.Email.Trim());
            var user = await users.Users.SingleOrDefaultAsync(u => u.NormalizedEmail == normalizedEmail, cancellationToken);
            if (user is not null && !user.EmailConfirmed)
            {
                await EnqueueConfirmationAsync(user, cancellationToken);
            }
        }

        return AcceptedResult();
    }

    public async Task<AccountActionResult> ConfirmEmailAsync(ConfirmEmailRequest request, CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var user = await users.FindByIdAsync(request.UserId.ToString());
        if (user is null || user.EmailConfirmed || string.IsNullOrWhiteSpace(request.Token))
        {
            return InvalidResult();
        }

        var result = await users.ConfirmEmailAsync(user, request.Token);
        if (!result.Succeeded)
        {
            return InvalidResult();
        }

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE users SET status = 'active', updated_at = now() WHERE id = {user.Id};",
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new AccountActionResult(StatusCodes.Status200OK, 0, "Email confirmed.");
    }

    public async Task<AccountActionResult> ForgotPasswordAsync(ForgotPasswordRequest request, CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(request.Email))
        {
            var normalizedEmail = users.NormalizeEmail(request.Email.Trim());
            var user = await users.Users.SingleOrDefaultAsync(u => u.NormalizedEmail == normalizedEmail, cancellationToken);
            if (user is not null && user.EmailConfirmed)
            {
                await EnqueuePasswordResetAsync(user, cancellationToken);
            }
        }

        return AcceptedResult();
    }

    public async Task<AccountActionResult> ResetPasswordAsync(ResetPasswordRequest request, CancellationToken cancellationToken = default)
    {
        var user = await users.FindByIdAsync(request.UserId.ToString());
        if (user is null || string.IsNullOrWhiteSpace(request.Token))
        {
            return InvalidResetResult();
        }

        var result = await users.ResetPasswordAsync(user, request.Token, request.NewPassword);
        if (!result.Succeeded)
        {
            return result.Errors.Any(e => e.Code.Contains("Password", StringComparison.OrdinalIgnoreCase))
                ? Validation(result)
                : InvalidResetResult();
        }

        await AfterPasswordChangeAsync(user.Id, "password.reset", cancellationToken);
        return new AccountActionResult(StatusCodes.Status200OK, 0, "Password reset.");
    }

    public async Task<AccountActionResult> ChangePasswordAsync(ChangePasswordRequest request, CancellationToken cancellationToken = default)
    {
        var user = await users.FindByIdAsync(request.UserId.ToString());
        if (user is null)
        {
            return InvalidResetResult();
        }

        var result = await users.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!result.Succeeded)
        {
            return Validation(result);
        }

        await users.UpdateSecurityStampAsync(user);
        await AfterPasswordChangeAsync(user.Id, "password.change", cancellationToken);
        return new AccountActionResult(StatusCodes.Status200OK, 0, "Password changed.");
    }

    public async Task<AccountLoginResult> LoginAsync(LoginAccountRequest request, CancellationToken cancellationToken = default)
    {
        var normalizedEmail = users.NormalizeEmail(request.Email.Trim());
        var user = await users.Users.SingleOrDefaultAsync(u => u.NormalizedEmail == normalizedEmail, cancellationToken);
        if (user is null || !user.EmailConfirmed || await users.IsLockedOutAsync(user))
        {
            return LoginFailed();
        }

        if (!await users.CheckPasswordAsync(user, request.Password))
        {
            await users.AccessFailedAsync(user);
            return LoginFailed();
        }

        await users.ResetAccessFailedCountAsync(user);
        return new AccountLoginResult(StatusCodes.Status200OK, 0, "Login accepted.", user.Id, user.Email, request.ContinueUrl);
    }

    private Task CreatePublicUserAsync(Guid id, string email, string? displayName, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO users (id, external_subject, email, display_name, status, created_at, updated_at)
            VALUES ({id}, {id.ToString()}, {email.ToLowerInvariant()}, {DisplayName(email, displayName)}, 'pending', now(), now());
            """,
            cancellationToken);

    private Task AssignCustomerRoleIfPresentAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO user_roles (id, user_id, role_id, org_id, assigned_by, assigned_at, row_version)
            SELECT gen_random_uuid(), {userId}, r.id, NULL, NULL, now(), 1
            FROM roles r
            WHERE r.name = 'customer' AND r.scope = 'global'
            ON CONFLICT DO NOTHING;
            """,
            cancellationToken);

    private async Task EnqueueConfirmationAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        var token = await users.GenerateEmailConfirmationTokenAsync(user);
        var payload = JsonSerializer.Serialize(new
        {
            userId = user.Id,
            email = user.Email,
            token,
            purpose = "email_confirmation"
        });

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO outbox_events (id, event_type, payload_json, status, retry_count, created_at)
            VALUES ({Guid.NewGuid()}, 'identity.email_confirmation_requested', {payload}, 'pending', 0, now());
            """,
            cancellationToken);
    }

    private async Task EnqueuePasswordResetAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        var token = await users.GeneratePasswordResetTokenAsync(user);
        var payload = JsonSerializer.Serialize(new
        {
            userId = user.Id,
            email = user.Email,
            token,
            purpose = "password_reset"
        });

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO outbox_events (id, event_type, payload_json, status, retry_count, created_at)
            VALUES ({Guid.NewGuid()}, 'identity.password_reset_requested', {payload}, 'pending', 0, now());
            """,
            cancellationToken);
    }

    private async Task AfterPasswordChangeAsync(Guid userId, string action, CancellationToken cancellationToken)
    {
        await sessions.RevokeAllForUserAsync(userId, cancellationToken);
        await audit.WriteAsync(AuditLogEntry.ForUser(userId, action, userId), cancellationToken);
    }

    private static string DisplayName(string email, string? displayName)
    {
        if (!string.IsNullOrWhiteSpace(displayName))
        {
            return displayName.Trim();
        }

        var at = email.IndexOf('@');
        return at > 0 ? email[..at] : email;
    }

    private static AccountActionResult AcceptedResult() =>
        new(StatusCodes.Status202Accepted, BusinessErrorCodes.AccountActionAccepted, Accepted);

    private static AccountActionResult InvalidResult() =>
        new(StatusCodes.Status400BadRequest, BusinessErrorCodes.AccountConfirmationInvalid, Invalid);

    private static AccountActionResult InvalidResetResult() =>
        new(StatusCodes.Status400BadRequest, BusinessErrorCodes.PasswordResetInvalid, "Password reset token is invalid.");

    private static AccountActionResult Validation(IdentityResult result) =>
        new(StatusCodes.Status400BadRequest, BusinessErrorCodes.ValidationError, string.Join("; ", result.Errors.Select(e => e.Description)));

    private static AccountLoginResult LoginFailed() =>
        new(StatusCodes.Status401Unauthorized, BusinessErrorCodes.LoginFailed, "Login failed.");
}

public sealed class InMemoryAccountService(
    InMemoryUserStore store,
    InMemoryRbacStore rbac,
    IUserRoleService userRoles,
    ISessionStore sessions,
    IAuditLogService audit) : IAccountService
{
    private sealed record Confirmation(Guid UserId, DateTime ExpiresAt, bool Used);
    private sealed record Reset(Guid UserId, DateTime ExpiresAt, bool Used);

    private readonly ConcurrentDictionary<string, Confirmation> _tokens = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Reset> _resetTokens = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<Guid, string> _passwords = new();
    private readonly object _registerLock = new();
    public ConcurrentBag<object> Outbox { get; } = [];

    public async Task<AccountActionResult> RegisterAsync(RegisterAccountRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Email)
            || string.IsNullOrWhiteSpace(request.Password)
            || string.IsNullOrWhiteSpace(request.TermsVersion))
        {
            return new AccountActionResult(StatusCodes.Status400BadRequest, BusinessErrorCodes.ValidationError, "Email, password and termsVersion are required.");
        }

        var email = Normalize(request.Email);
        InMemoryUserStore.UserRow? user;
        lock (_registerLock)
        {
            if (store.Users.Values.Any(u => string.Equals(u.Email, email, StringComparison.OrdinalIgnoreCase)))
            {
                return Accepted();
            }

            user = store.Seed(
                Guid.NewGuid(),
                status: "pending",
                externalSubject: email,
                email: email,
                displayName: DisplayName(email, request.DisplayName));
        }

        var customer = rbac.Roles.Values.FirstOrDefault(r => r.Name == "customer" && r.Scope == "global");
        if (customer is not null)
        {
            await userRoles.AssignAsync(user.Id, customer.Id, null, null, cancellationToken);
        }

        _passwords[user.Id] = request.Password;
        Enqueue(user.Id, email);
        return Accepted();
    }

    public Task<AccountActionResult> ResendConfirmationAsync(ResendConfirmationRequest request, CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(request.Email))
        {
            var email = Normalize(request.Email);
            var user = store.Users.Values.FirstOrDefault(u => string.Equals(u.Email, email, StringComparison.OrdinalIgnoreCase));
            if (user is not null && user.Status == "pending")
            {
                Enqueue(user.Id, email);
            }
        }

        return Task.FromResult(Accepted());
    }

    public Task<AccountActionResult> ConfirmEmailAsync(ConfirmEmailRequest request, CancellationToken cancellationToken = default)
    {
        if (!_tokens.TryGetValue(request.Token, out var token)
            || token.UserId != request.UserId
            || token.Used
            || token.ExpiresAt <= DateTime.UtcNow)
        {
            return Task.FromResult(Invalid());
        }

        _tokens[request.Token] = token with { Used = true };
        store.Update(request.UserId, user => user with { Status = "active" });
        return Task.FromResult(new AccountActionResult(StatusCodes.Status200OK, 0, "Email confirmed."));
    }

    public Task<AccountActionResult> ForgotPasswordAsync(ForgotPasswordRequest request, CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(request.Email))
        {
            var email = Normalize(request.Email);
            var user = store.Users.Values.FirstOrDefault(u => string.Equals(u.Email, email, StringComparison.OrdinalIgnoreCase));
            if (user is not null && user.Status == "active")
            {
                EnqueuePasswordReset(user.Id, email);
            }
        }

        return Task.FromResult(Accepted());
    }

    public async Task<AccountActionResult> ResetPasswordAsync(ResetPasswordRequest request, CancellationToken cancellationToken = default)
    {
        if (!_resetTokens.TryGetValue(request.Token, out var token)
            || token.UserId != request.UserId
            || token.Used
            || token.ExpiresAt <= DateTime.UtcNow)
        {
            return InvalidReset();
        }

        if (!StrongEnough(request.NewPassword))
        {
            return new AccountActionResult(StatusCodes.Status400BadRequest, BusinessErrorCodes.ValidationError, "Password is too weak.");
        }

        _resetTokens[request.Token] = token with { Used = true };
        _passwords[request.UserId] = request.NewPassword;
        await AfterPasswordChangeAsync(request.UserId, "password.reset", cancellationToken);
        return new AccountActionResult(StatusCodes.Status200OK, 0, "Password reset.");
    }

    public async Task<AccountActionResult> ChangePasswordAsync(ChangePasswordRequest request, CancellationToken cancellationToken = default)
    {
        if (!_passwords.TryGetValue(request.UserId, out var current)
            || current != request.CurrentPassword
            || !StrongEnough(request.NewPassword))
        {
            return new AccountActionResult(StatusCodes.Status400BadRequest, BusinessErrorCodes.ValidationError, "Password change failed.");
        }

        _passwords[request.UserId] = request.NewPassword;
        await AfterPasswordChangeAsync(request.UserId, "password.change", cancellationToken);
        return new AccountActionResult(StatusCodes.Status200OK, 0, "Password changed.");
    }

    public Task<AccountLoginResult> LoginAsync(LoginAccountRequest request, CancellationToken cancellationToken = default)
    {
        var email = Normalize(request.Email);
        var user = store.Users.Values.FirstOrDefault(u => string.Equals(u.Email, email, StringComparison.OrdinalIgnoreCase));
        if (user is null || user.Status != "active" || !_passwords.TryGetValue(user.Id, out var password) || password != request.Password)
        {
            return Task.FromResult(new AccountLoginResult(StatusCodes.Status401Unauthorized, BusinessErrorCodes.LoginFailed, "Login failed."));
        }

        return Task.FromResult(new AccountLoginResult(StatusCodes.Status200OK, 0, "Login accepted.", user.Id, user.Email, request.ContinueUrl));
    }

    internal string IssueExpiredToken(Guid userId)
    {
        var token = Guid.NewGuid().ToString("n");
        _tokens[token] = new Confirmation(userId, DateTime.UtcNow.AddSeconds(-1), false);
        return token;
    }

    internal string IssueExpiredResetToken(Guid userId)
    {
        var token = Guid.NewGuid().ToString("n");
        _resetTokens[token] = new Reset(userId, DateTime.UtcNow.AddSeconds(-1), false);
        return token;
    }

    private void Enqueue(Guid userId, string email)
    {
        var token = Guid.NewGuid().ToString("n");
        _tokens[token] = new Confirmation(userId, DateTime.UtcNow.AddHours(24), false);
        Outbox.Add(new { userId, email, token, purpose = "email_confirmation" });
    }

    private void EnqueuePasswordReset(Guid userId, string email)
    {
        var token = Guid.NewGuid().ToString("n");
        _resetTokens[token] = new Reset(userId, DateTime.UtcNow.AddHours(1), false);
        Outbox.Add(new { userId, email, token, purpose = "password_reset" });
    }

    private async Task AfterPasswordChangeAsync(Guid userId, string action, CancellationToken cancellationToken)
    {
        await sessions.RevokeAllForUserAsync(userId, cancellationToken);
        await audit.WriteAsync(AuditLogEntry.ForUser(userId, action, userId), cancellationToken);
    }

    private static bool StrongEnough(string password) =>
        password.Length >= 8 && password.Any(char.IsDigit) && password.Any(c => !char.IsLetterOrDigit(c));

    private static string Normalize(string email) => email.Trim().ToLowerInvariant();

    private static string DisplayName(string email, string? displayName)
    {
        if (!string.IsNullOrWhiteSpace(displayName))
        {
            return displayName.Trim();
        }

        var at = email.IndexOf('@');
        return at > 0 ? email[..at] : email;
    }

    private static AccountActionResult Accepted() =>
        new(StatusCodes.Status202Accepted, BusinessErrorCodes.AccountActionAccepted, "Account action accepted.");

    private static AccountActionResult Invalid() =>
        new(StatusCodes.Status400BadRequest, BusinessErrorCodes.AccountConfirmationInvalid, "Email confirmation token is invalid.");

    private static AccountActionResult InvalidReset() =>
        new(StatusCodes.Status400BadRequest, BusinessErrorCodes.PasswordResetInvalid, "Password reset token is invalid.");
}
