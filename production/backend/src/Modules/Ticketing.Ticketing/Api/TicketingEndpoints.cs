using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Ticketing.Core.Abstractions;
using Ticketing.Ticketing.Application;

namespace Ticketing.Ticketing.Api;

/// <summary>
/// API đọc vé của chính buyer. KHÔNG có endpoint phát hành vé: vé chỉ được tạo bởi
/// consumer <c>payment.confirmed</c> (TICKETING-001) sau khi backend xác nhận order Paid.
///
/// Đường dẫn `/api/v1/me/tickets` khớp đúng path đã có trong docs/api/openapi.yaml
/// (`/me/tickets` dưới server `/api/v1`) — không tạo route thay thế.
///
/// Không endpoint nào ở đây nhận `actorId` từ client: server luôn resolve chủ vé từ session.
/// </summary>
public static class TicketingEndpoints
{
    /// <summary>Token vé là bí mật của chủ vé: không để proxy/CDN giữ lại.</summary>
    private const string NoStore = "no-store";

    public static IEndpointRouteBuilder MapTicketingEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/me/tickets", ListMyTickets)
            .RequireAuthorization()
            .WithTags("Tickets");

        // TICKETING-002 (D7 — đề xuất agent): endpoint riêng, sinh token theo yêu cầu.
        // Không nhúng token vào danh sách vé để mỗi lần mở danh sách không phát hành token mới.
        app.MapGet("/api/v1/me/tickets/{ticketId:guid}/qr", GetMyTicketQr)
            .RequireAuthorization()
            .RequireRateLimiting("ticket-qr")
            .WithTags("Tickets");

        return app;
    }

    private static async Task<IResult> ListMyTickets(
        int? limit, string? cursor, TicketQueries queries, ICurrentUserContext user,
        CancellationToken ct)
    {
        if (user.UserId is not Guid actor) return Results.Unauthorized();
        var page = await queries.ListMyTicketsAsync(actor, limit, cursor, ct);
        return Results.Ok(new
        {
            items = page.Items,
            nextCursor = page.NextCursor,
            hasMore = page.HasMore
        });
    }

    private static async Task<IResult> GetMyTicketQr(
        Guid ticketId, HttpContext http, TicketQrQueries queries, ICurrentUserContext user,
        CancellationToken ct)
    {
        if (user.UserId is not Guid actor) return Results.Unauthorized();

        var (outcome, view) = await queries.IssueAsync(actor, ticketId, ct);
        if (outcome != QrIssueOutcome.Ok) return TicketingProblem.Result(http, outcome);

        // Token không được lưu ở proxy/CDN/browser cache.
        http.Response.Headers.CacheControl = NoStore;
        http.Response.Headers.Pragma = "no-cache";
        return Results.Ok(view);
    }
}
