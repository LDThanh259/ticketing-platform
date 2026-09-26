using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Catalog.Api.DTOs;
using Ticketing.Catalog.Application;
using Ticketing.Catalog.Application.Commands;
using Ticketing.Catalog.Application.Dtos;
using Ticketing.Infrastructure.Middleware;
using Ticketing.Identity;
using Ticketing.Identity.Infrastructure;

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
        var organizationId = OrganizationContext.TryRead(HttpContext);
        if (organizationId is null) return Forbid();

        var command = new CreateTicketTypeCommand(
            showId, userId.Value,
            request.SeatMapSectionId, request.Name, request.Price, request.Capacity,
            request.MinPerOrder, request.MaxPerOrder,
            request.Description, request.ImageMediaId,
            request.SaleStartAt, request.SaleEndAt,
            organizationId.Value, request.ClientId);

        var ticketType = await handler.HandleAsync(command, ct);
        return Ok(ApiResponse<TicketTypeDto>.Ok(ticketType.ToDto(), "Ticket type created."));
    }

    /// <summary>
    /// PUT /api/catalog/ticket-types/{id} — cập nhật liên kết khu vực sơ đồ ghế
    /// và/hoặc capacity khi sự kiện chưa xuất bản (dùng bởi Map Editor).
    /// </summary>
    [RequirePermission("catalog.tickettypes.manage")]
    [HttpPut("ticket-types/{id:guid}")]
    public async Task<ActionResult<ApiResponse<TicketTypeDto>>> UpdateTicketType(
        Guid id,
        [FromBody] UpdateTicketTypeRequest request,
        [FromServices] UpdateTicketTypeCommandHandler handler,
        CancellationToken ct)
    {
        var userId = _currentUser.UserId;
        if (userId is null) return Unauthorized();
        var organizationId = OrganizationContext.TryRead(HttpContext);
        if (organizationId is null) return Forbid();

        var ticketType = await handler.HandleAsync(new UpdateTicketTypeCommand(
            id, userId.Value,
            request.SeatMapSectionId, request.SeatMapSectionSpecified,
            request.Capacity,
            organizationId.Value,
            request.ExpectedRevision), ct);
        return Ok(ApiResponse<TicketTypeDto>.Ok(ticketType.ToDto(), "Ticket type updated."));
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
        var organizationId = OrganizationContext.TryRead(HttpContext);
        if (organizationId is null) return Forbid();

        var ticketType = await handler.HandleAsync(new CloseTicketTypeCommand(id, userId.Value, organizationId.Value), ct);
        return Ok(ApiResponse<TicketTypeDto>.Ok(ticketType.ToDto(), "Ticket type closed."));
    }
}
