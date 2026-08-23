using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Catalog.Api.DTOs;
using Ticketing.Catalog.Application;
using Ticketing.Catalog.Application.Commands;
using Ticketing.Catalog.Application.Dtos;
using Ticketing.Infrastructure.Middleware;
using Ticketing.Identity;

namespace Ticketing.Catalog.Api.Controllers;

/// <summary>
/// Quản lý TicketType — tạo (GA/Reserved Seating) và đóng bán sớm.
/// KHÔNG có endpoint sửa capacity (quyết định 5).
/// </summary>
[ApiController]
[Authorize(Policy = "RequirePermission")]
[Route("api/catalog")]
public class TicketTypesController : ControllerBase
{
    private readonly ICurrentUserContext _currentUser;
    private readonly ILogger<TicketTypesController> _logger;

    public TicketTypesController(
        ICurrentUserContext currentUser,
        ILogger<TicketTypesController> logger)
    {
        _currentUser = currentUser;
        _logger = logger;
    }

    /// <summary>
    /// POST /api/catalog/shows/{showId}/ticket-types — tạo TicketType (GA hoặc Reserved).
    /// </summary>
    [RequirePermission("catalog.tickettypes.manage")]
    [HttpPost("shows/{showId:guid}/ticket-types")]
    public async Task<ActionResult<ApiResponse<TicketTypeDto>>> CreateTicketType(
        Guid showId,
        [FromBody] CreateTicketTypeRequest request,
        [FromServices] CreateTicketTypeCommandHandler handler,
        CancellationToken ct)
    {
        var userId = _currentUser.UserId;
        if (userId is null) return Unauthorized();

        var command = new CreateTicketTypeCommand(
            showId, userId.Value,
            request.SeatMapSectionId, request.Name, request.Price, request.Capacity,
            request.MinPerOrder, request.MaxPerOrder,
            request.Description, request.ImageMediaId,
            request.SaleStartAt, request.SaleEndAt);

        var ticketType = await handler.HandleAsync(command, ct);
        return Ok(ApiResponse<TicketTypeDto>.Ok(ticketType.ToDto(), "Ticket type created."));
    }

    /// <summary>
    /// POST /api/catalog/ticket-types/{id}/close — đóng bán sớm.
    /// </summary>
    [RequirePermission("catalog.tickettypes.manage")]
    [HttpPost("ticket-types/{id:guid}/close")]
    public async Task<ActionResult<ApiResponse<TicketTypeDto>>> CloseTicketType(
        Guid id,
        [FromServices] CloseTicketTypeCommandHandler handler,
        CancellationToken ct)
    {
        var userId = _currentUser.UserId;
        if (userId is null) return Unauthorized();

        var ticketType = await handler.HandleAsync(new CloseTicketTypeCommand(id, userId.Value), ct);
        return Ok(ApiResponse<TicketTypeDto>.Ok(ticketType.ToDto(), "Ticket type closed."));
    }
}