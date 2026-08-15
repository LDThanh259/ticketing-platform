using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Api.Middleware;
using Ticketing.Api.Outbox;

namespace Ticketing.Api.Controllers;

[ApiController]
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
            return ApiProblem.Result(HttpContext, StatusCodes.Status400BadRequest, "validation_error", "eventType is required.");
        }

        await _outboxRepository.WriteAsync(
            request.AggregateType ?? "demo",
            request.AggregateId ?? Guid.NewGuid().ToString("n"),
            request.EventType,
            request.Payload ?? new { source = "api" },
            cancellationToken);

        var payload = new { queued = true };
        if (_manualJson)
        {
            return new ContentResult
            {
                StatusCode = StatusCodes.Status202Accepted,
                ContentType = "application/json",
                Content = JsonSerializer.Serialize(payload)
            };
        }

        return Accepted(payload);
    }

    [HttpGet("backlog")]
    public async Task<IActionResult> GetBacklog(CancellationToken cancellationToken)
    {
        var count = await _outboxRepository.GetBacklogCountAsync(cancellationToken);
        var payload = new { backlog = count };
        if (_manualJson)
        {
            return Content(JsonSerializer.Serialize(payload), "application/json");
        }

        return Ok(payload);
    }
}

public sealed class FakeOutboxEventRequest
{
    public string? AggregateType { get; init; }
    public string? AggregateId { get; init; }
    public string EventType { get; init; } = "demo.event";
    public object? Payload { get; init; }
}
