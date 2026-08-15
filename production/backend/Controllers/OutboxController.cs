using Microsoft.AspNetCore.Mvc;
using Ticketing.Api.Outbox;

namespace Ticketing.Api.Controllers;

[ApiController]
[Route("/api/v1/outbox")]
public sealed class OutboxController(IOutboxRepository outboxRepository) : ControllerBase
{
    [HttpPost("events")]
    public async Task<IActionResult> WriteFakeEvent([FromBody] FakeOutboxEventRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.EventType))
        {
            return BadRequest(new { error = "eventType is required" });
        }

        await outboxRepository.WriteAsync(
            request.AggregateType ?? "demo",
            request.AggregateId ?? Guid.NewGuid().ToString("n"),
            request.EventType,
            request.Payload ?? new { source = "api" },
            cancellationToken);

        return Accepted(new { queued = true });
    }

    [HttpGet("backlog")]
    public async Task<IActionResult> GetBacklog(CancellationToken cancellationToken)
    {
        var count = await outboxRepository.GetBacklogCountAsync(cancellationToken);
        return Ok(new { backlog = count });
    }
}

public sealed class FakeOutboxEventRequest
{
    public string? AggregateType { get; init; }
    public string? AggregateId { get; init; }
    public string EventType { get; init; } = "demo.event";
    public object? Payload { get; init; }
}
