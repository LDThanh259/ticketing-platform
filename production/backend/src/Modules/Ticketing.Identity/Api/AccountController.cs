using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Core.Models.Responses;
using Ticketing.Identity.Application;
using Ticketing.Infrastructure.Middleware;

namespace Ticketing.Identity.Api;

[ApiController]
[Route("api/v1/account")]
public sealed class AccountController(IAccountService accounts, IConfiguration config) : ControllerBase
{
    private readonly bool _manualJson = config.GetValue<bool>("ManualJsonFormatting", false);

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

    [HttpPost("change-password")]
    public Task<IActionResult> ChangePassword(ChangePasswordRequest request, CancellationToken cancellationToken) =>
        ToResult(accounts.ChangePasswordAsync(request, cancellationToken));

    [HttpPost("login")]
    public async Task<IActionResult> Login(LoginAccountRequest request, CancellationToken cancellationToken)
    {
        if (!IsRelativeUrl(request.ContinueUrl))
        {
            return ApiProblem.Result(HttpContext, StatusCodes.Status400BadRequest, BusinessErrorCodes.ValidationError, "continueUrl is invalid.");
        }

        var result = await accounts.LoginAsync(request, cancellationToken);
        if (result.Status >= 400 || result.UserId is null)
        {
            return ApiProblem.Result(HttpContext, result.Status, result.Code, result.Message);
        }

        var principal = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim("sub", result.UserId.Value.ToString()),
            new Claim(ClaimTypes.Email, result.Email ?? request.Email),
            new Claim("auth_strength", "password")
        ], "ticketing_auth"));
        await HttpContext.SignInAsync("ticketing_auth", principal, new AuthenticationProperties
        {
            IsPersistent = false,
            ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(30)
        });

        return StatusCode(StatusCodes.Status200OK, ApiResponse<object>.Ok(new { continueUrl = result.ContinueUrl }, result.Message));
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
            return Content(System.Text.Json.JsonSerializer.Serialize(response), "application/json");
        }

        return StatusCode(result.Status, response);
    }

    private static bool IsRelativeUrl(string url) =>
        !string.IsNullOrWhiteSpace(url) && url.StartsWith('/') && !url.StartsWith("//");
}
