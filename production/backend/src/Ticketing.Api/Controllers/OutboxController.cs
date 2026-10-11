using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using Ticketing.Identity.Infrastructure;
using Ticketing.Infrastructure.Middleware;
using Ticketing.Infrastructure.Outbox;

namespace Ticketing.Api.Controllers;

[ApiController]
[Authorize(Policy = "PrivilegedMfa")]
[Route("/api/v1/outbox")]
public sealed class OutboxController : ControllerBase
{
    private readonly IOutboxRepository _outboxRepository;
    private readonly IConfiguration _config;
    private readonly IWebHostEnvironment? _environment;
    private readonly ILogger<OutboxController> _logger;
    private readonly IAuditLogService? _auditLog;
    private readonly bool _manualJson;

    public OutboxController(
        IOutboxRepository outboxRepository,
        IConfiguration config,
        IWebHostEnvironment? environment,
        ILogger<OutboxController> logger,
        IAuditLogService? auditLog)
    {
        _outboxRepository = outboxRepository;
        _config = config;
        _environment = environment;
        _logger = logger;
        _auditLog = auditLog;
        _manualJson = config.GetValue<bool>("ManualJsonFormatting", false);
    }

    [HttpPost("events")]
    public async Task<IActionResult> WriteFakeEvent([FromBody] FakeOutboxEventRequest request, CancellationToken cancellationToken)
    {
        var actor = User.FindFirstValue("sub") ?? User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.Identity?.Name ?? "unknown";
        var auditEventType = (request.EventType ?? "(null)").Replace("\r", string.Empty).Replace("\n", string.Empty);
        if (auditEventType.Length > 200) auditEventType = auditEventType[..200];

        if (_environment?.IsDevelopment() != true || !_config.GetValue<bool>("Outbox:DemoEvents:Enabled", false))
        {
            await WriteAuditAsync(actor, "outbox.demo_event.rejected", auditEventType, cancellationToken);
            _logger.LogWarning("Outbox event injection rejected because demo events are disabled. Actor={Actor}, EventType={EventType}", actor, auditEventType);
            return NotFound();
        }

        if (string.IsNullOrWhiteSpace(request.EventType)
            || request.EventType.Length <= "demo.".Length
            || request.EventType.Length > 200
            || !request.EventType.StartsWith("demo.", StringComparison.Ordinal)
            || request.EventType.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('.' or '_' or '-')))
        {
            await WriteAuditAsync(actor, "outbox.demo_event.rejected", auditEventType, cancellationToken);
            _logger.LogWarning("Outbox event injection rejected; only demo.* types are accepted. Actor={Actor}, EventType={EventType}", actor, auditEventType);
            return ApiProblem.Result(HttpContext, StatusCodes.Status400BadRequest, BusinessErrorCodes.ValidationError, "Only demo.* event types are accepted.");
        }

        await WriteAuditAsync(actor, "outbox.demo_event.requested", auditEventType, cancellationToken);
        await _outboxRepository.WriteAsync(
            request.AggregateType ?? "demo",
            request.AggregateId ?? Guid.NewGuid().ToString("n"),
            request.EventType,
            request.Payload ?? new { source = "api" },
            cancellationToken);
        _logger.LogInformation("Demo outbox event accepted. Actor={Actor}, EventType={EventType}", actor, auditEventType);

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

    private Task WriteAuditAsync(string actor, string action, string eventType, CancellationToken cancellationToken)
    {
        if (_auditLog is null) return Task.CompletedTask;
        Guid? actorId = Guid.TryParse(actor, out var parsedActorId) ? parsedActorId : null;
        return _auditLog.WriteAsync(new AuditLogEntry(
            Guid.NewGuid(),
            actorId,
            action,
            "outbox_event",
            eventType,
            AuditLog.Metadata(("actor", actor)),
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            Request.Headers["User-Agent"].ToString(),
            DateTime.UtcNow), cancellationToken);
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
