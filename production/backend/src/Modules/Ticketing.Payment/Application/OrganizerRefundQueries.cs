using Microsoft.EntityFrameworkCore;
using Ticketing.Payment.Domain;
using Ticketing.Payment.Persistence;

namespace Ticketing.Payment.Application;

/// <summary>
/// Đọc số tiền đã HOÀN TIỀN thực sự cho một tập đơn. <b>Chỉ đọc bảng <c>payment_attempts</c>
/// của Payment.</b>
///
/// <para><b>Vì sao không lấy hoàn tiền từ Booking.</b> Order của Booking không đổi trạng
/// thái khoản hoàn tiền bình thường — chỉ <c>LateSuccessRefundPending</c> mới được đánh dấu.
/// Tín hiệu chuẩn là <see cref="PaymentStatus.Refunded"/> + <c>RefundedAt</c>, chỉ Payment
/// được đánh dấu sau khi đã xác minh tiền về từ provider (xem
/// <c>PaymentSettlementService</c>). Giao dịch chưa settle giữ nguyên trạng thái
/// <c>Pending</c>/<c>UnknownPendingReconciliation</c> nên không bao giờ bị trừ nhầm.</para>
///
/// <para>Payment không biết show nào thuộc sự kiện nào, nên caller phải truyền xuống đúng
/// tập <c>orderIds</c> đã được Booking giới hạn theo show (xem
/// <c>OrganizerOrderQueries.ListPaidOrdersAsync</c>).</para>
/// </summary>
public sealed class OrganizerRefundQueries(PaymentDbContext db)
{
    /// <summary>Tổng đã hoàn, theo orderId. Chỉ gồm attempt ở trạng thái <c>Refunded</c>.</summary>
    public async Task<IReadOnlyDictionary<Guid, long>> GetRefundedAmountMinorByOrderAsync(
        IReadOnlyCollection<Guid> orderIds, CancellationToken ct = default)
    {
        if (orderIds.Count == 0) return new Dictionary<Guid, long>();

        // Một order có thể có nhiều attempt (retry thanh toán), nên gom theo order thay vì
        // lấy attempt đầu tiên. Đã refund thì những attempt khác của cùng order không ở
        // trạng thái Refunded nên không bị cộng hai lần.
        var rows = await db.PaymentAttempts.AsNoTracking()
            .Where(a => orderIds.Contains(a.OrderId) && a.Status == PaymentStatus.Refunded)
            .GroupBy(a => a.OrderId)
            .Select(g => new { OrderId = g.Key, AmountMinor = g.Sum(a => a.AmountMinor) })
            .ToListAsync(ct);

        return rows.ToDictionary(r => r.OrderId, r => r.AmountMinor);
    }
}