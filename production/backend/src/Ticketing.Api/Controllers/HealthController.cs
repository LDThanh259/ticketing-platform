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

    [HttpGet("version")]
    public IActionResult Version() => FormatJson(ApiResponse<object>.Ok(new
    {
        gitSha = config["GIT_SHA"] ?? "unknown"
    }));

    [HttpGet("ready")]
    public async Task<IActionResult> Ready(CancellationToken cancellationToken)
    {
        var report = await healthCheckService.CheckHealthAsync(
            registration => registration.Tags.Contains("readiness"), cancellationToken);
        if (report.Status == HealthStatus.Healthy)
        {
            return FormatJson(ApiResponse<object>.Ok(new { status = "ready" }));
        }

        return ApiProblem.Result(HttpContext, StatusCodes.Status503ServiceUnavailable, BusinessErrorCodes.InternalError, "Service is not ready.");
    }

    [HttpGet("outbox")]
    public async Task<IActionResult> Outbox(CancellationToken cancellationToken)
    {
        var report = await healthCheckService.CheckHealthAsync(
            registration => registration.Name == "outbox-worker-ready", cancellationToken);
        var statusCode = report.Status == HealthStatus.Healthy
            ? StatusCodes.Status200OK
            : StatusCodes.Status503ServiceUnavailable;
        return StatusCode(statusCode, ApiResponse<object>.Ok(new
        {
            status = report.Status.ToString().ToLowerInvariant(),
            checks = report.Entries.ToDictionary(
                entry => entry.Key,
                entry => new { status = entry.Value.Status.ToString().ToLowerInvariant(), entry.Value.Description })
        }));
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
