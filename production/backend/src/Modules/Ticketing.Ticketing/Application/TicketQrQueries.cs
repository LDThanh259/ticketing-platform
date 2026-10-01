using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Ticketing.Core.Contracts;
using Ticketing.Ticketing.Application.Qr;
using Ticketing.Ticketing.Domain;
using Ticketing.Ticketing.Persistence;

namespace Ticketing.Ticketing.Application;

/// <summary>Kết quả cấp token vé.</summary>
public enum QrIssueOutcome
{
    /// <summary>Thành công.</summary>
    Ok = 0,

    /// <summary>Vé không tồn tại hoặc không thuộc actor hiện tại (trả 404, không lộ tồn tại).</summary>
    NotFound = 1,

    /// <summary>Vé đã bị thu hồi (TICKETING-003).</summary>
    Revoked = 2,

    /// <summary>Show không tồn tại nữa — không tính được hạn token.</summary>
    ShowUnavailable = 3,

    /// <summary>Show đã bị huỷ.</summary>
    ShowCancelled = 4,

    /// <summary>Chưa cấu hình key ký (thiếu key, quá nhiều key Active, PEM hỏng).</summary>
    NotConfigured = 5
}

/// <summary>Token vé đã ký + thông tin hiển thị an toàn.</summary>
/// <param name="TicketId">Id vé.</param>
/// <param name="ShowId">Show của vé.</param>
/// <param name="Token">Compact JWS. Client đưa vào QR image; không được log/gửi analytics.</param>
/// <param name="Kid">Key đã ký.</param>
/// <param name="ExpiresAt">Hết hạn = hết show + 24h (D5).</param>
/// <param name="SeatLabel">Nhãn ghế nếu vé reserved; <c>null</c> với vé GA (D9).</param>
/// <param name="SectionId">Section nếu vé reserved; <c>null</c> với vé GA (D9).</param>
public sealed record TicketQrView(
    Guid TicketId,
    Guid ShowId,
    string Token,
    string Kid,
    DateTimeOffset ExpiresAt,
    string? SeatLabel,
    Guid? SectionId);

/// <summary>
/// TICKETING-002 — cấp token vé cho CHÍNH chủ vé.
///
/// <para><b>Owner scope nằm trong điều kiện SQL</b>: vé của người khác và vé không tồn tại
/// trả CÙNG một kết quả (404) để không lộ sự tồn tại.</para>
///
/// <para><b>Token sinh theo yêu cầu</b> (phương án D7 do agent đề xuất): không lưu DB, không
/// cache, không log. Endpoint trả <c>Cache-Control: no-store</c> để proxy/CDN không giữ token.</para>
///
/// <para><b>Trạng thái vé là nguồn sự thật</b>: vé đã thu hồi (TICKETING-003) không được cấp
/// token mới, và token cũ cũng hỏng vì <c>tokenVersion</c> đã tăng.</para>
/// </summary>
public sealed class TicketQrQueries(
    TicketingDbContext db,
    ICatalogShowScheduleReader schedule,
    ITicketQrSigner signer,
    QrKeyRing keyRing,
    IOptions<QrSigningOptions> options)
{
    private readonly QrSigningOptions _options = options.Value;

    public async Task<(QrIssueOutcome Outcome, TicketQrView? View)> IssueAsync(
        Guid actorId, Guid ticketId, CancellationToken ct)
    {
        var ticket = await db.Tickets.AsNoTracking()
            .Where(t => t.Id == ticketId && t.ActorId == actorId)
            .Select(t => new
            {
                t.Id,
                t.ShowId,
                t.Status,
                t.TokenVersion,
                t.SeatLabel,
                t.SectionId
            })
            .SingleOrDefaultAsync(ct);

        if (ticket is null) return (QrIssueOutcome.NotFound, null);
        if (ticket.Status == TicketStatus.Revoked) return (QrIssueOutcome.Revoked, null);

        if (!keyRing.IsConfigured) return (QrIssueOutcome.NotConfigured, null);

        var show = await schedule.GetScheduleAsync(ticket.ShowId, ct);
        if (show is null) return (QrIssueOutcome.ShowUnavailable, null);
        if (show.IsCancelled) return (QrIssueOutcome.ShowCancelled, null);

        var expiresAt = new DateTimeOffset(
            DateTime.SpecifyKind(show.EndAt, DateTimeKind.Utc)).Add(_options.ExpiryBuffer);

        var signed = signer.Sign(ticket.Id, ticket.ShowId, ticket.TokenVersion, expiresAt);

        return (QrIssueOutcome.Ok, new TicketQrView(
            ticket.Id, ticket.ShowId, signed.Token, signed.Kid, signed.ExpiresAt,
            ticket.SeatLabel, ticket.SectionId));
    }
}