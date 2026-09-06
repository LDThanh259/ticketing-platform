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
}
