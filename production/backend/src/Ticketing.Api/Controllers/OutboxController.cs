using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using Ticketing.Infrastructure.Middleware;
using Ticketing.Infrastructure.Outbox;

namespace Ticketing.Api.Controllers;

[ApiController]
[Authorize(Policy = "PrivilegedMfa")]
[Route("/api/v1/outbox")]
public sealed class OutboxController : ControllerBase
{
    private readonly IOutboxRepository _outboxRepository;
    private readonly bool _manualJson;

    public OutboxController(IOutboxRepository outboxRepository, IConfiguration config)
    {
        _outboxRepository = outboxRepository;
        _manualJson = config.GetValue<bool>("ManualJsonFormatting", false);
    }

    [HttpPost("events")]
    public async Task<IActionResult> WriteFakeEvent([FromBody] FakeOutboxEventRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.EventType))
        {
            return ApiProblem.Result(HttpContext, StatusCodes.Status400BadRequest, BusinessErrorCodes.ValidationError, "eventType is required.");
        }

        await _outboxRepository.WriteAsync(
            request.AggregateType ?? "demo",
            request.AggregateId ?? Guid.NewGuid().ToString("n"),
            request.EventType,
            request.Payload ?? new { source = "api" },
            cancellationToken);

        var response = ApiResponse<object>.Ok(new { queued = true });
        if (_manualJson)
        {
            return new ContentResult
            {
                StatusCode = StatusCodes.Status202Accepted,
                ContentType = "application/json",
                Content = System.Text.Json.JsonSerializer.Serialize(response)
            };
        }

        return Accepted(response);
    }

    [HttpGet("backlog")]
    public async Task<IActionResult> GetBacklog(CancellationToken cancellationToken)
    {
        var count = await _outboxRepository.GetBacklogCountAsync(cancellationToken);
        var response = ApiResponse<object>.Ok(new { backlog = count });

        if (_manualJson)
        {
            return Content(System.Text.Json.JsonSerializer.Serialize(response), "application/json");
        }

        return Ok(response);
    }

    [HttpGet("quarantine")]
    public async Task<IActionResult> ListQuarantined(
        [FromQuery] int take = 50,
        [FromQuery] int skip = 0,
        CancellationToken cancellationToken = default)
    {
        var messages = await _outboxRepository.ListQuarantinedAsync(
            Math.Clamp(take, 1, 100), Math.Max(skip, 0), cancellationToken);
        return Ok(ApiResponse<object>.Ok(new { items = messages, take = Math.Clamp(take, 1, 100), skip = Math.Max(skip, 0) }));
    }

    [HttpPost("quarantine/{id:guid}/replay")]
    public async Task<IActionResult> ReplayQuarantined(
        Guid id, [FromBody] OutboxQuarantineActionRequest request, CancellationToken cancellationToken)
    {
        var validation = ValidateAdminAction(request, out var actor, out var reason);
        if (validation is not null) return validation;
        var replayed = await _outboxRepository.ReplayQuarantinedAsync(id, actor!, reason!, cancellationToken);
        if (!replayed) return NotFound();
        return Accepted(ApiResponse<object>.Ok(new { id, queued = true }));
    }

    [HttpPost("quarantine/{id:guid}/dismiss")]
    public async Task<IActionResult> DismissQuarantined(
        Guid id, [FromBody] OutboxQuarantineActionRequest request, CancellationToken cancellationToken)
    {
        var validation = ValidateAdminAction(request, out var actor, out var reason);
        if (validation is not null) return validation;
        var dismissed = await _outboxRepository.DismissQuarantinedAsync(id, actor!, reason!, cancellationToken);
        if (!dismissed) return NotFound();
        return Ok(ApiResponse<object>.Ok(new { id, dismissed = true }));
    }

    [HttpGet("quarantine/{id:guid}/actions")]
    public async Task<IActionResult> GetAdminActions(Guid id, CancellationToken cancellationToken)
    {
        var actions = await _outboxRepository.ListAdminActionsAsync(id, cancellationToken);
        return Ok(ApiResponse<object>.Ok(new { id, items = actions }));
    }

    private IActionResult? ValidateAdminAction(
        OutboxQuarantineActionRequest request, out string? actor, out string? reason)
    {
        actor = User.FindFirstValue("sub") ?? User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.Identity?.Name;
        reason = request.Reason?.Trim();
        if (string.IsNullOrWhiteSpace(actor))
            return Unauthorized();
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > 1000)
            return ApiProblem.Result(HttpContext, StatusCodes.Status400BadRequest,
                BusinessErrorCodes.ValidationError, "A reason of 1 to 1000 characters is required.");
        return null;
    }
}

public sealed class OutboxQuarantineActionRequest
{
    public string? Reason { get; init; }
}

public sealed class FakeOutboxEventRequest
{
    public string? AggregateType { get; init; }
    public string? AggregateId { get; init; }
    public string EventType { get; init; } = "demo.event";
    public object? Payload { get; init; }
}
