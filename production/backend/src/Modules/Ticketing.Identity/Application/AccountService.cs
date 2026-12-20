using System.Text.Json;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Ticketing.Core.Resources;
using Ticketing.Identity.Infrastructure;
using Ticketing.Identity.Infrastructure.Persistence.Auth;
using Ticketing.Infrastructure.Outbox;

namespace Ticketing.Identity.Application;

public interface IAccountService
{
    Task<AccountActionResult> RegisterAsync(RegisterAccountRequest request, CancellationToken cancellationToken = default);
    Task<AccountActionResult> ResendConfirmationAsync(ResendConfirmationRequest request, CancellationToken cancellationToken = default);
    Task<AccountActionResult> ConfirmEmailAsync(ConfirmEmailRequest request, CancellationToken cancellationToken = default);
    Task<AccountActionResult> ForgotPasswordAsync(ForgotPasswordRequest request, CancellationToken cancellationToken = default);
    Task<AccountActionResult> ResetPasswordAsync(ResetPasswordRequest request, CancellationToken cancellationToken = default);
    Task<AccountActionResult> ChangePasswordAsync(Guid userId, ChangePasswordRequest request, CancellationToken cancellationToken = default);
    Task<bool> IsMfaEnabledAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<string?> GetSecurityStampAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<AccountLoginResult> LoginAsync(LoginAccountRequest request, CancellationToken cancellationToken = default);
    Task<MfaSetupResult> SetupMfaAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<MfaRecoveryCodesResult> ConfirmMfaAsync(Guid userId, string code, CancellationToken cancellationToken = default);
    Task<AccountLoginResult> VerifyLoginMfaAsync(VerifyLoginMfaRequest request, CancellationToken cancellationToken = default);
    Task<AccountActionResult> DisableMfaAsync(Guid userId, bool recentStrongAuth, CancellationToken cancellationToken = default);
    Task<MfaRecoveryCodesResult> RegenerateRecoveryCodesAsync(Guid userId, bool recentStrongAuth, CancellationToken cancellationToken = default);
}

public sealed record RegisterAccountRequest(string Email, string Password, string? DisplayName, string TermsVersion);
public sealed record ResendConfirmationRequest(string Email);
public sealed record ConfirmEmailRequest(Guid UserId, string Token);
public sealed record ForgotPasswordRequest(string Email);
public sealed record ResetPasswordRequest(Guid UserId, string Token, string NewPassword);
public sealed record ChangePasswordRequest(Guid UserId, string CurrentPassword, string NewPassword);
public sealed record LoginAccountRequest(string Email, string Password, string ContinueUrl = "/");
public sealed record VerifyLoginMfaRequest(string ChallengeId, string Code);
public sealed record AccountActionResult(int Status, int Code, string Message);
public sealed record AccountLoginResult(int Status, int Code, string Message, Guid? UserId = null, string? Email = null, string ContinueUrl = "/", bool RequiresMfa = false, string? MfaChallengeId = null);
public sealed record MfaSetupResult(int Status, int Code, string Message, string? SharedKey = null, string? AuthenticatorUri = null);
public sealed record MfaRecoveryCodesResult(int Status, int Code, string Message, IReadOnlyList<string>? RecoveryCodes = null);

public sealed class MfaChallengeStore
{
    private sealed record Challenge(Guid UserId, string Email, string ContinueUrl, DateTimeOffset ExpiresAt);
    private readonly ConcurrentDictionary<string, Challenge> _challenges = new(StringComparer.Ordinal);

    public string Create(Guid userId, string email, string continueUrl)
    {
        var id = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        _challenges[id] = new Challenge(userId, email, continueUrl, DateTimeOffset.UtcNow.AddMinutes(5));
        return id;
    }

    public (Guid UserId, string Email, string ContinueUrl)? Redeem(string id)
    {
        if (!_challenges.TryRemove(id, out var challenge) || challenge.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            return null;
        }

        return (challenge.UserId, challenge.Email, challenge.ContinueUrl);
    }
}

public sealed class AccountService(
    UserManager<ApplicationUser> users,
    AuthDbContext db,
    ISessionStore sessions,
    MfaChallengeStore mfaChallenges,
    IAuditLogService audit,
    IOutboxRepository outbox,
    MfaOptions? mfaOptions = null,
    IUserStatusService? userStatus = null) : IAccountService
{
    private const string Accepted = "Account action accepted.";
    private const string Invalid = "Email confirmation token is invalid.";

    /// <summary>
    /// Event outbox mang hồ sơ người dùng sang module Notification (bảng mirror
    /// <c>NotificationUsers</c>) để gửi email/SMS. Xem
    /// <c>EnqueueUserProfileChangedAsync</c>.
    /// </summary>
    public const string UserProfileChangedEventType = "identity.user_profile_changed";

    public const string PasswordChangedEventType = "identity.password_changed";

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
        await EnqueueConfirmationAsync(user, transaction, cancellationToken);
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
                await EnqueueConfirmationAsync(user, transaction: null, cancellationToken);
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
            $"UPDATE identity.users SET status = 'active', updated_at = now() WHERE id = {user.Id};",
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

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var result = await users.ResetPasswordAsync(user, request.Token, request.NewPassword);
        if (!result.Succeeded)
        {
            return result.Errors.Any(e => e.Code.Contains("Password", StringComparison.OrdinalIgnoreCase))
                ? Validation(result)
                : InvalidResetResult();
        }

        // IDENTITY-MIG-012: kết thúc forced-reset campaign — user đã tự đặt mật
        // khẩu mới nên không còn bị đánh dấu bắt buộc reset.
        user.PasswordResetRequired = false;
        await users.UpdateSecurityStampAsync(user);
        await db.SaveChangesAsync(cancellationToken);
        await EnqueuePasswordChangedAsync(user, "reset", transaction, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await AfterPasswordChangeAsync(user.Id, "password.reset", cancellationToken);
        return new AccountActionResult(StatusCodes.Status200OK, 0, "Password reset.");
    }

    public async Task<AccountActionResult> ChangePasswordAsync(Guid userId, ChangePasswordRequest request, CancellationToken cancellationToken = default)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return InvalidResetResult();
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var result = await users.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!result.Succeeded)
        {
            return Validation(result);
        }

        await users.UpdateSecurityStampAsync(user);
        await EnqueuePasswordChangedAsync(user, "change", transaction, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await AfterPasswordChangeAsync(user.Id, "password.change", cancellationToken);
        return new AccountActionResult(StatusCodes.Status200OK, 0, "Password changed.");
    }

    public async Task<bool> IsMfaEnabledAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        return user is not null && await users.GetTwoFactorEnabledAsync(user);
    }

    public async Task<string?> GetSecurityStampAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        return user is null ? null : await users.GetSecurityStampAsync(user);
    }

    public async Task<AccountLoginResult> LoginAsync(LoginAccountRequest request, CancellationToken cancellationToken = default)
    {
        var normalizedEmail = users.NormalizeEmail(request.Email.Trim());
        var user = await users.Users.SingleOrDefaultAsync(u => u.NormalizedEmail == normalizedEmail, cancellationToken);
        if (user is null || !user.EmailConfirmed || await users.IsLockedOutAsync(user))
        {
            return LoginFailed();
        }

        if (userStatus is not null)
        {
            var access = await userStatus.CheckAccessAsync(user.Id, cancellationToken);
            if (access.IsBlocked || access.Status is "banned" or "disabled" or "locked" or "pending")
            {
                return LoginFailed();
            }
        }

        if (!await users.CheckPasswordAsync(user, request.Password))
        {
            await users.AccessFailedAsync(user);
            return LoginFailed();
        }

        if ((mfaOptions?.Enabled ?? true) && await users.GetTwoFactorEnabledAsync(user))
        {
            var challengeId = mfaChallenges.Create(user.Id, user.Email ?? request.Email, request.ContinueUrl);
            return new AccountLoginResult(StatusCodes.Status202Accepted, 0, "MFA required.", ContinueUrl: request.ContinueUrl, RequiresMfa: true, MfaChallengeId: challengeId);
        }

        await users.ResetAccessFailedCountAsync(user);
        if (userStatus is not null)
        {
            await userStatus.RecordSuccessfulLoginAsync(user.Id, cancellationToken);
        }

        return new AccountLoginResult(StatusCodes.Status200OK, 0, "Login accepted.", user.Id, user.Email, request.ContinueUrl);
    }

    public async Task<MfaSetupResult> SetupMfaAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return MfaValidation();
        }

        if (await users.GetTwoFactorEnabledAsync(user))
        {
            return new MfaSetupResult(StatusCodes.Status409Conflict, BusinessErrorCodes.ValidationError, "MFA is already enabled.");
        }

        await users.ResetAuthenticatorKeyAsync(user);
        var key = await users.GetAuthenticatorKeyAsync(user);
        var email = Uri.EscapeDataString(user.Email ?? user.UserName ?? user.Id.ToString());
        var issuer = Uri.EscapeDataString("Ticketing");
        var uri = $"otpauth://totp/{issuer}:{email}?secret={key}&issuer={issuer}&digits=6";
        return new MfaSetupResult(StatusCodes.Status200OK, 0, "MFA setup created.", key, uri);
    }

    public async Task<MfaRecoveryCodesResult> ConfirmMfaAsync(Guid userId, string code, CancellationToken cancellationToken = default)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null || !await users.VerifyTwoFactorTokenAsync(user, TokenOptions.DefaultAuthenticatorProvider, code))
        {
            return MfaRecoveryValidation();
        }

        await users.SetTwoFactorEnabledAsync(user, true);
        var codes = (await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 10) ?? []).ToArray();
        await audit.WriteAsync(AuditLogEntry.ForUser(user.Id, "mfa.enable", user.Id), cancellationToken);
        return new MfaRecoveryCodesResult(StatusCodes.Status200OK, 0, "MFA enabled.", codes);
    }

    public async Task<AccountLoginResult> VerifyLoginMfaAsync(VerifyLoginMfaRequest request, CancellationToken cancellationToken = default)
    {
        var challenge = mfaChallenges.Redeem(request.ChallengeId);
        if (challenge is null)
        {
            return LoginFailed();
        }

        var user = await users.FindByIdAsync(challenge.Value.UserId.ToString());
        if (user is null || await users.IsLockedOutAsync(user))
        {
            return LoginFailed();
        }

        if (userStatus is not null)
        {
            var access = await userStatus.CheckAccessAsync(user.Id, cancellationToken);
            if (access.IsBlocked || access.Status is "banned" or "disabled" or "locked" or "pending")
            {
                return LoginFailed();
            }
        }

        var ok = await users.VerifyTwoFactorTokenAsync(user, TokenOptions.DefaultAuthenticatorProvider, request.Code);
        if (!ok)
        {
            ok = (await users.RedeemTwoFactorRecoveryCodeAsync(user, request.Code)).Succeeded;
        }
        if (!ok)
        {
            // Đếm sai MFA vào cùng bộ đếm lockout với sai mật khẩu, để không thể thử mã vô hạn
            // bằng cách lấy challenge mới.
            await users.AccessFailedAsync(user);
            return LoginFailed();
        }
        await users.ResetAccessFailedCountAsync(user);

        if (userStatus is not null)
        {
            await userStatus.RecordSuccessfulLoginAsync(user.Id, cancellationToken);
        }

        await audit.WriteAsync(AuditLogEntry.ForUser(user.Id, "mfa.login", user.Id), cancellationToken);
        return new AccountLoginResult(StatusCodes.Status200OK, 0, "Login accepted.", user.Id, challenge.Value.Email, challenge.Value.ContinueUrl);
    }

    public async Task<AccountActionResult> DisableMfaAsync(Guid userId, bool recentStrongAuth, CancellationToken cancellationToken = default)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null || !recentStrongAuth)
        {
            return new AccountActionResult(StatusCodes.Status403Forbidden, BusinessErrorCodes.Forbidden, "MFA verification required.");
        }

        if (!await users.GetTwoFactorEnabledAsync(user))
        {
            return new AccountActionResult(StatusCodes.Status409Conflict, BusinessErrorCodes.ValidationError, "MFA is not enabled.");
        }

        await users.SetTwoFactorEnabledAsync(user, false);
        await users.ResetAuthenticatorKeyAsync(user);
        await audit.WriteAsync(AuditLogEntry.ForUser(user.Id, "mfa.disable", user.Id), cancellationToken);
        return new AccountActionResult(StatusCodes.Status200OK, 0, "MFA disabled.");
    }

    public async Task<MfaRecoveryCodesResult> RegenerateRecoveryCodesAsync(Guid userId, bool recentStrongAuth, CancellationToken cancellationToken = default)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null || !recentStrongAuth || !await users.GetTwoFactorEnabledAsync(user))
        {
            return new MfaRecoveryCodesResult(StatusCodes.Status403Forbidden, BusinessErrorCodes.Forbidden, "MFA verification required.");
        }

        var codes = (await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 10) ?? []).ToArray();
        await audit.WriteAsync(AuditLogEntry.ForUser(user.Id, "mfa.recovery_codes.regenerate", user.Id), cancellationToken);
        return new MfaRecoveryCodesResult(StatusCodes.Status200OK, 0, "Recovery codes regenerated.", codes);
    }

    private Task CreatePublicUserAsync(Guid id, string email, string? displayName, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO identity.users (id, user_name, normalized_user_name, email, normalized_email, external_subject, display_name, status, created_at, updated_at)
            VALUES ({id}, {email.ToLowerInvariant()}, {email.ToUpperInvariant()}, {email.ToLowerInvariant()}, {email.ToUpperInvariant()}, {id.ToString()}, {DisplayName(email, displayName)}, 'pending', now(), now())
            ON CONFLICT (id) DO UPDATE SET
                display_name = EXCLUDED.display_name,
                status = EXCLUDED.status,
                external_subject = EXCLUDED.external_subject,
                updated_at = now();
            """,
            cancellationToken);

    private Task AssignCustomerRoleIfPresentAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO identity.user_roles (id, user_id, role_id, org_id, assigned_by, assigned_at, row_version)
            SELECT gen_random_uuid(), {userId}, r.id, NULL, NULL, now(), 1
            FROM identity.roles r
            WHERE r.name = 'customer' AND r.scope = 'global'
            ON CONFLICT DO NOTHING;
            """,
            cancellationToken);

    private async Task EnqueueConfirmationAsync(ApplicationUser user, IDbContextTransaction? transaction, CancellationToken cancellationToken)
    {
        var token = await users.GenerateEmailConfirmationTokenAsync(user);
        var payload = new
        {
            userId = user.Id,
            email = user.Email,
            token,
            purpose = "email_confirmation"
        };

        if (transaction is not null && db.Database.IsRelational())
        {
            await outbox.WriteAsync(
                "identity.user",
                user.Id.ToString("D"),
                "identity.email_confirmation_requested",
                payload,
                (NpgsqlConnection)db.Database.GetDbConnection(),
                (NpgsqlTransaction)transaction.GetDbTransaction(),
                cancellationToken);
        }
        else
        {
            await outbox.WriteAsync(
                "identity.user",
                user.Id.ToString("D"),
                "identity.email_confirmation_requested",
                payload,
                cancellationToken);
        }

        await EnqueueUserProfileChangedAsync(user, transaction, cancellationToken);
    }

    /// <summary>
    /// Phát sự kiện đồng bộ hồ sơ sang module Notification.
    ///
    /// <para><b>Vì sao cần.</b> Notification gửi email/SMS bằng bảng mirror
    /// <c>NotificationUsers</c> để không phải truy vấn xuyên module. Trước đây KHÔNG có
    /// đường nào ghi bảng đó, nên mọi thông báo đi qua service đều không tìm được email/số
    /// điện thoại và kênh tương ứng bị bỏ qua trong im lặng.</para>
    ///
    /// <para><b>Vì sao đi qua outbox.</b> Ghi chung transaction với lúc tạo user: hoặc user
    /// tồn tại và sẽ có hồ sơ ở Notification, hoặc không có gì cả — không có trạng thái
    /// "đã đăng ký nhưng Notification không biết".</para>
    /// </summary>
    private async Task EnqueueUserProfileChangedAsync(ApplicationUser user, IDbContextTransaction? transaction, CancellationToken cancellationToken)
    {
        var payload = new
        {
            userId = user.Id,
            email = user.Email,
            phoneNumber = user.PhoneNumber,
            username = user.UserName
        };

        if (transaction is not null && db.Database.IsRelational())
        {
            await outbox.WriteAsync(
                "identity.user",
                user.Id.ToString("D"),
                UserProfileChangedEventType,
                payload,
                (NpgsqlConnection)db.Database.GetDbConnection(),
                (NpgsqlTransaction)transaction.GetDbTransaction(),
                cancellationToken);
            return;
        }

        await outbox.WriteAsync(
            "identity.user",
            user.Id.ToString("D"),
            UserProfileChangedEventType,
            payload,
            cancellationToken);
    }

    private async Task EnqueuePasswordResetAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        var token = await users.GeneratePasswordResetTokenAsync(user);
        await outbox.WriteAsync(
            "identity.user",
            user.Id.ToString("D"),
            "identity.password_reset_requested",
            new
        {
            userId = user.Id,
            email = user.Email,
            token,
            purpose = "password_reset"
        },
            cancellationToken);
    }

    private Task EnqueuePasswordChangedAsync(
        ApplicationUser user,
        string changeType,
        IDbContextTransaction transaction,
        CancellationToken cancellationToken)
    {
        var payload = new
        {
            userId = user.Id,
            email = user.Email,
            username = user.UserName,
            timeUtc = DateTime.UtcNow,
            changeType
        };

        return outbox.WriteAsync(
            "identity.user",
            user.Id.ToString("D"),
            PasswordChangedEventType,
            payload,
            (NpgsqlConnection)db.Database.GetDbConnection(),
            (NpgsqlTransaction)transaction.GetDbTransaction(),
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

    private static MfaSetupResult MfaValidation() =>
        new(StatusCodes.Status400BadRequest, BusinessErrorCodes.ValidationError, "MFA verification failed.");

    private static MfaRecoveryCodesResult MfaRecoveryValidation() =>
        new(StatusCodes.Status400BadRequest, BusinessErrorCodes.ValidationError, "MFA verification failed.");
}

public sealed class InMemoryAccountService(
    InMemoryUserStore store,
    InMemoryRbacStore rbac,
    IUserRoleService userRoles,
    ISessionStore sessions,
    IAuditLogService audit,
    MfaOptions? mfaOptions = null) : IAccountService
{
    private sealed record Confirmation(Guid UserId, DateTime ExpiresAt, bool Used);
    private sealed record Reset(Guid UserId, DateTime ExpiresAt, bool Used);

    private readonly ConcurrentDictionary<string, Confirmation> _tokens = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Reset> _resetTokens = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<Guid, string> _mfaSecrets = new();
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<string, byte>> _recoveryCodes = new();
    private readonly ConcurrentDictionary<Guid, string> _securityStamps = new();
    private ConcurrentDictionary<Guid, string> _passwords => store.Passwords;
    private readonly MfaChallengeStore _mfaChallenges = new();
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
        RotateSecurityStamp(request.UserId);
        await AfterPasswordChangeAsync(request.UserId, "password.reset", cancellationToken);
        return new AccountActionResult(StatusCodes.Status200OK, 0, "Password reset.");
    }

    public async Task<AccountActionResult> ChangePasswordAsync(Guid userId, ChangePasswordRequest request, CancellationToken cancellationToken = default)
    {
        if (!_passwords.TryGetValue(userId, out var current)
            || current != request.CurrentPassword
            || !StrongEnough(request.NewPassword))
        {
            return new AccountActionResult(StatusCodes.Status400BadRequest, BusinessErrorCodes.ValidationError, "Password change failed.");
        }

        _passwords[userId] = request.NewPassword;
        RotateSecurityStamp(userId);
        await AfterPasswordChangeAsync(userId, "password.change", cancellationToken);
        return new AccountActionResult(StatusCodes.Status200OK, 0, "Password changed.");
    }

    public Task<bool> IsMfaEnabledAsync(Guid userId, CancellationToken cancellationToken = default) =>
        Task.FromResult(_recoveryCodes.ContainsKey(userId));

    public Task<string?> GetSecurityStampAsync(Guid userId, CancellationToken cancellationToken = default) =>
        Task.FromResult<string?>(store.Users.ContainsKey(userId)
            ? _securityStamps.GetOrAdd(userId, static _ => Guid.NewGuid().ToString("N"))
            : null);

    public Task<AccountLoginResult> LoginAsync(LoginAccountRequest request, CancellationToken cancellationToken = default)
    {
        var email = Normalize(request.Email);
        var user = store.Users.Values.FirstOrDefault(u => string.Equals(u.Email, email, StringComparison.OrdinalIgnoreCase));
        if (user is null || user.Status != "active" || !_passwords.TryGetValue(user.Id, out var password) || password != request.Password)
        {
            return Task.FromResult(new AccountLoginResult(StatusCodes.Status401Unauthorized, BusinessErrorCodes.LoginFailed, "Login failed."));
        }

        if ((mfaOptions?.Enabled ?? true) && _recoveryCodes.ContainsKey(user.Id))
        {
            var challengeId = _mfaChallenges.Create(user.Id, user.Email ?? email, request.ContinueUrl);
            return Task.FromResult(new AccountLoginResult(StatusCodes.Status202Accepted, 0, "MFA required.", ContinueUrl: request.ContinueUrl, RequiresMfa: true, MfaChallengeId: challengeId));
        }

        return Task.FromResult(new AccountLoginResult(StatusCodes.Status200OK, 0, "Login accepted.", user.Id, user.Email, request.ContinueUrl));
    }

    public Task<MfaSetupResult> SetupMfaAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        if (!store.Users.ContainsKey(userId))
        {
            return Task.FromResult(new MfaSetupResult(StatusCodes.Status400BadRequest, BusinessErrorCodes.ValidationError, "MFA verification failed."));
        }

        if (_recoveryCodes.ContainsKey(userId))
        {
            return Task.FromResult(new MfaSetupResult(StatusCodes.Status409Conflict, BusinessErrorCodes.ValidationError, "MFA is already enabled."));
        }

        var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(20)).TrimEnd('=');
        _mfaSecrets[userId] = secret;
        return Task.FromResult(new MfaSetupResult(
            StatusCodes.Status200OK,
            0,
            "MFA setup created.",
            secret,
            $"otpauth://totp/Ticketing:{userId}?secret={Uri.EscapeDataString(secret)}&issuer=Ticketing&digits=6"));
    }

    public Task<MfaRecoveryCodesResult> ConfirmMfaAsync(Guid userId, string code, CancellationToken cancellationToken = default)
    {
        if (!_mfaSecrets.TryGetValue(userId, out var secret) || code != CurrentTotpCode(secret))
        {
            return Task.FromResult(new MfaRecoveryCodesResult(StatusCodes.Status400BadRequest, BusinessErrorCodes.ValidationError, "MFA verification failed."));
        }

        var codes = Enumerable.Range(0, 10).Select(_ => Guid.NewGuid().ToString("n")[..10]).ToArray();
        _recoveryCodes[userId] = new ConcurrentDictionary<string, byte>(codes.Select(c => new KeyValuePair<string, byte>(c, 0)));
        return Task.FromResult(new MfaRecoveryCodesResult(StatusCodes.Status200OK, 0, "MFA enabled.", codes));
    }

    public Task<AccountLoginResult> VerifyLoginMfaAsync(VerifyLoginMfaRequest request, CancellationToken cancellationToken = default)
    {
        var challenge = _mfaChallenges.Redeem(request.ChallengeId);
        if (challenge is null || !_mfaSecrets.TryGetValue(challenge.Value.UserId, out var secret))
        {
            return Task.FromResult(new AccountLoginResult(StatusCodes.Status401Unauthorized, BusinessErrorCodes.LoginFailed, "Login failed."));
        }

        var user = store.Get(challenge.Value.UserId);
        if (user is null || user.Status != "active")
        {
            return Task.FromResult(new AccountLoginResult(StatusCodes.Status401Unauthorized, BusinessErrorCodes.LoginFailed, "Login failed."));
        }

        var recoveryOk = _recoveryCodes.TryGetValue(challenge.Value.UserId, out var codes) && codes.TryRemove(request.Code, out _);
        if (request.Code != CurrentTotpCode(secret) && !recoveryOk)
        {
            return Task.FromResult(new AccountLoginResult(StatusCodes.Status401Unauthorized, BusinessErrorCodes.LoginFailed, "Login failed."));
        }

        return Task.FromResult(new AccountLoginResult(StatusCodes.Status200OK, 0, "Login accepted.", challenge.Value.UserId, challenge.Value.Email, challenge.Value.ContinueUrl));
    }

    public Task<AccountActionResult> DisableMfaAsync(Guid userId, bool recentStrongAuth, CancellationToken cancellationToken = default)
    {
        if (!recentStrongAuth)
        {
            return Task.FromResult(new AccountActionResult(StatusCodes.Status403Forbidden, BusinessErrorCodes.Forbidden, "MFA verification required."));
        }

        if (!_recoveryCodes.ContainsKey(userId))
        {
            return Task.FromResult(new AccountActionResult(StatusCodes.Status409Conflict, BusinessErrorCodes.ValidationError, "MFA is not enabled."));
        }

        _mfaSecrets.TryRemove(userId, out _);
        _recoveryCodes.TryRemove(userId, out _);
        return Task.FromResult(new AccountActionResult(StatusCodes.Status200OK, 0, "MFA disabled."));
    }

    public Task<MfaRecoveryCodesResult> RegenerateRecoveryCodesAsync(Guid userId, bool recentStrongAuth, CancellationToken cancellationToken = default)
    {
        if (!recentStrongAuth || !_mfaSecrets.ContainsKey(userId))
        {
            return Task.FromResult(new MfaRecoveryCodesResult(StatusCodes.Status403Forbidden, BusinessErrorCodes.Forbidden, "MFA verification required."));
        }

        var codes = Enumerable.Range(0, 10).Select(_ => Guid.NewGuid().ToString("n")[..10]).ToArray();
        _recoveryCodes[userId] = new ConcurrentDictionary<string, byte>(codes.Select(c => new KeyValuePair<string, byte>(c, 0)));
        return Task.FromResult(new MfaRecoveryCodesResult(StatusCodes.Status200OK, 0, "Recovery codes regenerated.", codes));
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

    internal string CurrentMfaCode(Guid userId) => CurrentTotpCode(_mfaSecrets[userId]);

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

    private void RotateSecurityStamp(Guid userId) =>
        _securityStamps[userId] = Guid.NewGuid().ToString("N");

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

    private static string CurrentTotpCode(string secret)
    {
        var window = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30;
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(secret + ":" + window));
        return (BitConverter.ToUInt32(bytes, 0) % 1_000_000).ToString("D6");
    }
}
