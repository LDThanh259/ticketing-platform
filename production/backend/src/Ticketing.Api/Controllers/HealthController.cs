using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Ticketing.Infrastructure.Middleware;

namespace Ticketing.Api.Controllers;

[ApiController]
[Route("/health")]
public sealed class HealthController(
    HealthCheckService healthCheckService,
    IConfiguration config) : ControllerBase
{
    private readonly bool _manualJson = config.GetValue<bool>("ManualJsonFormatting", false);

    [HttpGet("live")]
    public IActionResult Live() => FormatJson(ApiResponse<object>.Ok(new { status = "live" }));

    [HttpGet("ready")]
    public async Task<IActionResult> Ready(CancellationToken cancellationToken)
    {
        var report = await healthCheckService.CheckHealthAsync(cancellationToken);
        if (report.Status == HealthStatus.Healthy)
        {
            return FormatJson(ApiResponse<object>.Ok(new { status = "ready" }));
        }

        return ApiProblem.Result(HttpContext, StatusCodes.Status503ServiceUnavailable, BusinessErrorCodes.InternalError, "Service is not ready.");
    }

    private IActionResult FormatJson(ApiResponse<object> data)
    {
        if (_manualJson)
        {
            var json = System.Text.Json.JsonSerializer.Serialize(data);
            return Content(json, "application/json");
        }

        return Ok(data);
    }
}
