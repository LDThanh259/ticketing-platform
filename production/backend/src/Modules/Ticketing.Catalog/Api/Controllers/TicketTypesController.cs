using Ticketing.Core.Contracts.EventAccess;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Catalog.Api.DTOs;
using Ticketing.Catalog.Application;
using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Application.Commands;
using Ticketing.Catalog.Application.Dtos;
using Ticketing.Core.Contracts;
using Ticketing.Core.Money;
using Ticketing.Infrastructure.Auth;
using Ticketing.Infrastructure.Middleware;

namespace Ticketing.Catalog.Api.Controllers;

/// <summary>
/// Quản lý TicketType — tạo/cập nhật (GA/Reserved Seating) và đóng bán sớm.
/// </summary>
[ApiController]
[Authorize(Policy = "RequirePermission")]
[Route("api/catalog")]
public class TicketTypesController : ControllerBase
{
    private readonly ICurrentUserContext _currentUser;
    private readonly ICatalogRepository _repository;
    private readonly ILogger<TicketTypesController> _logger;

    public TicketTypesController(
        ICurrentUserContext currentUser,
        ICatalogRepository repository,
        ILogger<TicketTypesController> logger)
    {
        _currentUser = currentUser;
        _repository = repository;
        _logger = logger;
    }

    // Hạng vé không tự mang currency — nó thuộc event. Mapper cần đơn vị đó để price
    // trong response không bị đọc sai. Handler đã bảo đảm hạng vé tồn tại; null ở đây
    // là dữ liệu hỏng, nên dùng currency legacy thay vì trả 500.
    private async Task<string> ResolveCurrencyAsync(Guid ticketTypeId, CancellationToken ct) =>
        await _repository.GetEventCurrencyByTicketTypeIdAsync(ticketTypeId, ct) ?? CurrencyCatalog.LegacyDefaultCode;

    /// <summary>
    /// POST /api/catalog/shows/{showId}/ticket-types — tạo TicketType (GA hoặc Reserved).
    /// </summary>
    [RequirePermission("catalog.tickettypes.manage")]
    [EventPermission(EventPermissions.TicketTypesManage, "showId", EventRouteKind.Show)]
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
            organizationId.Value, request.ClientId, request.SeatDefinitionIds,
            request.SalesMode, request.PlannedCapacity);

        var ticketType = await handler.HandleAsync(command, ct);
        var currency = await ResolveCurrencyAsync(ticketType.Id, ct);
        return Ok(ApiResponse<TicketTypeDto>.Ok(ticketType.ToDto(currency), "Ticket type created."));
    }

    /// <summary>
    /// PUT /api/catalog/ticket-types/{id} — cập nhật liên kết khu vực sơ đồ ghế
    /// và/hoặc capacity khi sự kiện chưa xuất bản (dùng bởi Map Editor).
    /// </summary>
    [RequirePermission("catalog.tickettypes.manage")]
    [EventPermission(EventPermissions.TicketTypesManage, "id", EventRouteKind.TicketType)]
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
            request.ExpectedRevision,
            request.SeatDefinitionIds,
            request.SeatDefinitionIdsSpecified,
            request.Name,
            request.Price,
            request.MinPerOrder,
            request.MaxPerOrder,
            request.Description,
            request.DescriptionSpecified,
            request.ImageMediaId,
            request.ImageMediaIdSpecified,
            request.SaleStartAt,
            request.SaleEndAt,
            request.SalesMode,
            request.PlannedCapacity), ct);
        var currency = await ResolveCurrencyAsync(ticketType.Id, ct);
        return Ok(ApiResponse<TicketTypeDto>.Ok(ticketType.ToDto(currency), "Ticket type updated."));
    }

    /// <summary>
    /// POST /api/catalog/ticket-types/{id}/close — đóng bán sớm.
    /// </summary>
    [RequirePermission("catalog.tickettypes.manage")]
    [EventPermission(EventPermissions.TicketTypesManage, "id", EventRouteKind.TicketType)]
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
        var currency = await ResolveCurrencyAsync(ticketType.Id, ct);
        return Ok(ApiResponse<TicketTypeDto>.Ok(ticketType.ToDto(currency), "Ticket type closed."));
    }

    /// <summary>
    /// DELETE /api/catalog/ticket-types/{id} — Xóa một hạng vé nháp chưa phát sinh bán.
    /// </summary>
    [RequirePermission("catalog.tickettypes.manage")]
    [EventPermission(EventPermissions.TicketTypesManage, "id", EventRouteKind.TicketType)]
    [HttpDelete("ticket-types/{id:guid}")]
    public async Task<ActionResult<ApiResponse<object?>>> DeleteTicketType(
        Guid id,
        [FromServices] DeleteTicketTypeCommandHandler handler,
        CancellationToken ct)
    {
        var userId = _currentUser.UserId;
        if (userId is null) return Unauthorized();
        var organizationId = OrganizationContext.TryRead(HttpContext);
        if (organizationId is null) return Forbid();

        await handler.HandleAsync(new DeleteTicketTypeCommand(id, userId.Value, organizationId.Value), ct);
        return Ok(ApiResponse<object?>.Ok(null, "Ticket type deleted."));
    }
}
