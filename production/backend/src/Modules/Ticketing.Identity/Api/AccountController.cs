using System.Security.Claims;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Core.Models.Responses;
using Ticketing.Core.Resources;
using Ticketing.Identity.Application;
using Ticketing.Identity.Infrastructure;
using Ticketing.Infrastructure.Middleware;

namespace Ticketing.Identity.Api;

[ApiController]
[Route("api/v1/account")]
public sealed class AccountController(
    IAccountService accounts,
    IConfiguration config,
    MfaOptions mfaOptions,
    IUserAdminService users,
    IUserRoleService? userRoles = null) : ControllerBase
{
    private readonly bool _manualJson = config.GetValue<bool>("ManualJsonFormatting", false);

    [Authorize]
    [HttpGet("profile")]
    public async Task<IActionResult> GetProfile(CancellationToken cancellationToken)
    {
        var userId = CurrentUserId();
        if (userId is null)
        {
            return ApiProblem.Result(HttpContext, StatusCodes.Status401Unauthorized, BusinessErrorCodes.Unauthorized);
        }

        var user = await users.GetAsync(userId.Value, cancellationToken);
        if (user is null)
        {
            return ApiProblem.Result(HttpContext, StatusCodes.Status404NotFound, BusinessErrorCodes.UserNotFound);
        }

        return Ok(ApiResponse<AccountProfileDto>.Ok(new AccountProfileDto(user.DisplayName, user.Email, user.RowVersion)));
    }

    [Authorize]
    [HttpPut("profile")]
    public async Task<IActionResult> UpdateProfile(UpdateAccountProfileRequest request, CancellationToken cancellationToken)
    {
        var displayName = request.DisplayName.Trim();
        if (displayName.Length == 0)
        {
            return ApiProblem.Result(HttpContext, StatusCodes.Status400BadRequest, BusinessErrorCodes.ValidationError, "Display name is required.");
        }

        var userId = CurrentUserId();
        if (userId is null)
        {
            return ApiProblem.Result(HttpContext, StatusCodes.Status401Unauthorized, BusinessErrorCodes.Unauthorized);
        }

        var user = await users.GetAsync(userId.Value, cancellationToken);
        if (user is null)
        {
            return ApiProblem.Result(HttpContext, StatusCodes.Status404NotFound, BusinessErrorCodes.UserNotFound);
        }

        var updated = await users.UpdateAsync(
            userId.Value,
            new UserUpdateRequest(displayName, null, request.ExpectedRowVersion),
            userId.Value,
            cancellationToken);
        return Ok(ApiResponse<AccountProfileDto>.Ok(new AccountProfileDto(updated.DisplayName, updated.Email, updated.RowVersion), "Profile updated."));
    }

    [HttpPost("register")]
    public Task<IActionResult> Register(RegisterAccountRequest request, CancellationToken cancellationToken) =>
        ToResult(accounts.RegisterAsync(request, cancellationToken));

    [HttpPost("confirm-email")]
    public Task<IActionResult> ConfirmEmail(ConfirmEmailRequest request, CancellationToken cancellationToken) =>
        ToResult(accounts.ConfirmEmailAsync(request, cancellationToken));

    [HttpPost("resend-confirmation")]
    public Task<IActionResult> ResendConfirmation(ResendConfirmationRequest request, CancellationToken cancellationToken) =>
        ToResult(accounts.ResendConfirmationAsync(request, cancellationToken));

    [HttpPost("forgot-password")]
    public Task<IActionResult> ForgotPassword(ForgotPasswordRequest request, CancellationToken cancellationToken) =>
        ToResult(accounts.ForgotPasswordAsync(request, cancellationToken));

    [HttpPost("reset-password")]
    public Task<IActionResult> ResetPassword(ResetPasswordRequest request, CancellationToken cancellationToken) =>
        ToResult(accounts.ResetPasswordAsync(request, cancellationToken));

    [Authorize]
    [HttpPost("change-password")]
    public Task<IActionResult> ChangePassword(ChangePasswordRequest request, CancellationToken cancellationToken)
    {
        var userId = CurrentUserId();
        if (userId is null)
        {
            return Task.FromResult<IActionResult>(ApiProblem.Result(HttpContext, StatusCodes.Status401Unauthorized, BusinessErrorCodes.Unauthorized));
        }

        return ToResult(accounts.ChangePasswordAsync(userId.Value, request, cancellationToken));
    }

    [HttpPost("login")]
    public async Task<IActionResult> Login(LoginAccountRequest request, CancellationToken cancellationToken)
    {
        if (!IsRelativeUrl(request.ContinueUrl))
        {
            return ApiProblem.Result(HttpContext, StatusCodes.Status400BadRequest, BusinessErrorCodes.ValidationError, "continueUrl is invalid.");
        }

        var result = await accounts.LoginAsync(request, cancellationToken);
        // A pending MFA challenge intentionally has no authenticated user yet.
        if (result.Status >= 400 || (!result.RequiresMfa && result.UserId is null))
        {
            // Metric cho ops alert — không log PII/credential (xem IdentityMetrics).
            if (result.Status == StatusCodes.Status401Unauthorized || result.Code == BusinessErrorCodes.LoginFailed)
            {
                IdentityMetrics.LoginFailures.Add(1);
            }

            return ApiProblem.Result(HttpContext, result.Status, result.Code, result.Message);
        }

        if (result.RequiresMfa)
        {
            return StatusCode(StatusCodes.Status202Accepted, ApiResponse<object>.Ok(new
            {
                mfaRequired = true,
                challengeId = result.MfaChallengeId,
                continueUrl = result.ContinueUrl
            }, result.Message));
        }

        await SignInAccountAsync(result, request.Email, mfa: false);
        return StatusCode(StatusCodes.Status200OK, ApiResponse<object>.Ok(new { continueUrl = result.ContinueUrl }, result.Message));
    }

    [HttpPost("login/mfa")]
    public async Task<IActionResult> VerifyLoginMfa(VerifyLoginMfaRequest request, CancellationToken cancellationToken)
    {
        var result = await accounts.VerifyLoginMfaAsync(request, cancellationToken);
        if (result.Status >= 400 || result.UserId is null)
        {
            if (result.Status == StatusCodes.Status401Unauthorized || result.Code == BusinessErrorCodes.LoginFailed)
            {
                IdentityMetrics.LoginFailures.Add(1);
            }

            return ApiProblem.Result(HttpContext, result.Status, result.Code, result.Message);
        }

        await SignInAccountAsync(result, result.Email ?? "", mfa: true);
        return StatusCode(StatusCodes.Status200OK, ApiResponse<object>.Ok(new { continueUrl = result.ContinueUrl }, result.Message));
    }

    [Authorize]
    [HttpGet("mfa/status")]
    public async Task<IActionResult> GetMfaStatus(CancellationToken cancellationToken)
    {
        var userId = CurrentUserId();
        if (userId is null)
        {
            return ApiProblem.Result(HttpContext, StatusCodes.Status401Unauthorized, BusinessErrorCodes.Unauthorized);
        }

        if (await users.GetAsync(userId.Value, cancellationToken) is null)
        {
            return ApiProblem.Result(HttpContext, StatusCodes.Status404NotFound, BusinessErrorCodes.UserNotFound);
        }

        var enabled = await accounts.IsMfaEnabledAsync(userId.Value, cancellationToken);
        return Ok(ApiResponse<object>.Ok(new { enabled }));
    }

    [Authorize]
    [HttpPost("mfa/setup")]
    public async Task<IActionResult> SetupMfa(CancellationToken cancellationToken)
    {
        var userId = CurrentUserId();
        if (userId is null)
        {
            return ApiProblem.Result(HttpContext, StatusCodes.Status401Unauthorized, BusinessErrorCodes.Unauthorized);
        }

        var result = await accounts.SetupMfaAsync(userId.Value, cancellationToken);
        if (result.Status >= 400)
        {
            return ApiProblem.Result(HttpContext, result.Status, result.Code, result.Message);
        }

        return Ok(ApiResponse<object>.Ok(new { sharedKey = result.SharedKey, authenticatorUri = result.AuthenticatorUri }, result.Message));
    }

    [Authorize]
    [HttpPost("mfa/confirm")]
    public async Task<IActionResult> ConfirmMfa(ConfirmMfaRequest request, CancellationToken cancellationToken)
    {
        var userId = CurrentUserId();
        if (userId is null)
        {
            return ApiProblem.Result(HttpContext, StatusCodes.Status401Unauthorized, BusinessErrorCodes.Unauthorized);
        }

        var result = await accounts.ConfirmMfaAsync(userId.Value, request.Code, cancellationToken);
        return MfaCodesResult(result);
    }

    [Authorize]
    [HttpPost("mfa/disable")]
    public Task<IActionResult> DisableMfa(CancellationToken cancellationToken)
    {
        var userId = CurrentUserId();
        if (userId is null)
        {
            return Task.FromResult<IActionResult>(ApiProblem.Result(HttpContext, StatusCodes.Status401Unauthorized, BusinessErrorCodes.Unauthorized));
        }

        return ToResult(accounts.DisableMfaAsync(userId.Value, HasStrongAuth(), cancellationToken));
    }

    [Authorize]
    [HttpPost("mfa/recovery-codes/regenerate")]
    public async Task<IActionResult> RegenerateRecoveryCodes(CancellationToken cancellationToken)
    {
        var userId = CurrentUserId();
        if (userId is null)
        {
            return ApiProblem.Result(HttpContext, StatusCodes.Status401Unauthorized, BusinessErrorCodes.Unauthorized);
        }

        var result = await accounts.RegenerateRecoveryCodesAsync(userId.Value, HasStrongAuth(), cancellationToken);
        return MfaCodesResult(result);
    }

    private async Task SignInAccountAsync(AccountLoginResult result, string fallbackEmail, bool mfa)
    {
        var userId = result.UserId ?? throw new InvalidOperationException("Cannot sign in without user id.");
        var securityStamp = await accounts.GetSecurityStampAsync(userId, HttpContext.RequestAborted);
        if (string.IsNullOrWhiteSpace(securityStamp))
        {
            throw new InvalidOperationException("Cannot sign in without a current security stamp.");
        }

        var claims = new List<Claim>
        {
            new Claim("sub", userId.ToString()),
            new Claim("security_stamp", securityStamp),
            new Claim(ClaimTypes.Email, result.Email ?? fallbackEmail),
            // D1: Canonical subject is always the user's GUID string
            new Claim("external_subject", userId.ToString()),
            new Claim("auth_strength", mfa ? "mfa" : "password"),
            new Claim("amr", "pwd")
        };
        if (mfa)
        {
            claims.Add(new Claim("acr", "phr"));
            claims.Add(new Claim("amr", "otp"));
        }

        if (userRoles is not null)
        {
            var assignments = await userRoles.ListForUserAsync(userId);
            foreach (var a in assignments.Where(x => x.OrgId is null))
            {
                claims.Add(new Claim("roles", a.RoleName));
            }
        }

        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "ticketing_auth"));
        await HttpContext.SignInAsync("ticketing_auth", principal, new AuthenticationProperties
        {
            IsPersistent = false,
            ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(30)
        });
    }

    private async Task<IActionResult> ToResult(Task<AccountActionResult> task)
    {
        var result = await task;
        if (result.Status >= 400)
        {
            return ApiProblem.Result(HttpContext, result.Status, result.Code, result.Message);
        }

        var response = ApiResponse<object>.Ok(new { code = result.Code }, result.Message);
        if (_manualJson)
        {
            return new JsonResult(response) { StatusCode = result.Status };
        }

        return StatusCode(result.Status, response);
    }

    private static bool IsRelativeUrl(string url) =>
        !string.IsNullOrWhiteSpace(url) && url.StartsWith('/') && !url.StartsWith("//");

    private Guid? CurrentUserId() =>
        Guid.TryParse(User.FindFirstValue("sub"), out var id) ? id : null;

    private bool HasStrongAuth() =>
        AuthenticationStrengthEvaluator.Evaluate(User, mfaOptions).IsStrong;

    private IActionResult MfaCodesResult(MfaRecoveryCodesResult result)
    {
        if (result.Status >= 400)
        {
            return ApiProblem.Result(HttpContext, result.Status, result.Code, result.Message);
        }

        return StatusCode(result.Status, ApiResponse<object>.Ok(new { recoveryCodes = result.RecoveryCodes }, result.Message));
    }
}

public sealed record ConfirmMfaRequest(string Code);
public sealed record AccountProfileDto(string? DisplayName, string? Email, int RowVersion);
public sealed record UpdateAccountProfileRequest(
    [param: Required, StringLength(100, MinimumLength = 1)] string DisplayName,
    [param: Range(1, int.MaxValue)] int ExpectedRowVersion);
