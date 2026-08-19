using Microsoft.AspNetCore.Mvc;
using Ticketing.Infrastructure.Middleware;
using Ticketing.Infrastructure.Outbox;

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
}

public sealed class FakeOutboxEventRequest
{
    public string? AggregateType { get; init; }
    public string? AggregateId { get; init; }
    public string EventType { get; init; } = "demo.event";
    public object? Payload { get; init; }
}
