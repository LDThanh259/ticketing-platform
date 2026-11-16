using Microsoft.EntityFrameworkCore;
using Ticketing.Payment.Domain;
using Ticketing.Payment.Persistence;

namespace Ticketing.Payment.Application;

/// <summary>
/// Đọc số tiền đã HOÀN TIỀN thực sự cho một tập đơn. <b>Chỉ đọc bảng <c>payment_attempts</c>
/// của Payment.</b>
///
/// <para><b>Vì sao Payment vẫn là nguồn tiền hoàn.</b> Booking có trạng thái
/// <c>Refunded</c> để lọc đơn và báo cáo, nhưng chỉ Payment ghi số tiền hoàn sau khi đã xác minh
/// kết quả từ provider. Tín hiệu chuẩn là <see cref="PaymentStatus.Refunded"/> + <c>RefundedAt</c>
/// (xem <c>PaymentSettlementService</c>). Giao dịch chưa settle giữ nguyên trạng thái
/// <c>Pending</c>/<c>UnknownPendingReconciliation</c> nên không bao giờ bị trừ nhầm.</para>
///
/// <para>Payment không biết show nào thuộc sự kiện nào, nên caller phải truyền xuống đúng
/// tập <c>orderIds</c> đã được Booking giới hạn theo show (xem
/// <c>OrganizerOrderQueries.ListPaidOrdersAsync</c>).</para>
/// </summary>
public sealed class OrganizerRefundQueries(PaymentDbContext db)
{
    public sealed record ProviderFeeInfo(long? AmountMinor, string Currency, string Status);

    /// <summary>Payment provider for paid orders, limited to the supplied Booking-owned order IDs.</summary>
    public async Task<IReadOnlyDictionary<Guid, string>> GetProviderByOrderIdsAsync(
        IReadOnlyCollection<Guid> orderIds, CancellationToken ct = default)
    {
        if (orderIds.Count == 0) return new Dictionary<Guid, string>();

        var rows = await db.PaymentAttempts.AsNoTracking()
            .Where(a => orderIds.Contains(a.OrderId) &&
                        (a.Status == PaymentStatus.Paid || a.Status == PaymentStatus.Refunded))
            .OrderByDescending(a => a.CreatedAt)
            .Select(a => new { a.OrderId, a.Provider })
            .ToListAsync(ct);

        var providers = new Dictionary<Guid, string>();
        foreach (var row in rows)
            providers.TryAdd(row.OrderId, row.Provider);
        return providers;
    }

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

    /// <summary>Provider fee remains null until a reconciled provider report supplies evidence.</summary>
    public async Task<IReadOnlyDictionary<Guid, ProviderFeeInfo>> GetProviderFeesByOrderAsync(
        IReadOnlyCollection<Guid> orderIds, CancellationToken ct = default)
    {
        if (orderIds.Count == 0) return new Dictionary<Guid, ProviderFeeInfo>();
        var rows = await (from attempt in db.PaymentAttempts.AsNoTracking()
                          join fee in db.ProviderFeeRecords.AsNoTracking()
                              on attempt.Id equals fee.PaymentAttemptId
                          where orderIds.Contains(attempt.OrderId)
                              && (attempt.Status == PaymentStatus.Paid || attempt.Status == PaymentStatus.Refunded)
                          select new { attempt.OrderId, fee.AmountMinor, fee.Currency, fee.Status })
            .ToListAsync(ct);

        return rows.GroupBy(row => row.OrderId).ToDictionary(group => group.Key, group =>
        {
            var rowsForOrder = group.ToArray();
            var sameCurrency = rowsForOrder.Select(row => row.Currency)
                .Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1;
            var complete = sameCurrency && rowsForOrder.All(row => row.AmountMinor is not null
                && row.Status is ProviderFeeStatus.Reported or ProviderFeeStatus.Reconciled);
            var status = !complete ? ProviderFeeStatus.Unknown.ToString()
                : rowsForOrder.Any(row => row.Status == ProviderFeeStatus.Reported)
                    ? ProviderFeeStatus.Reported.ToString()
                    : ProviderFeeStatus.Reconciled.ToString();
            return new ProviderFeeInfo(complete ? rowsForOrder.Sum(row => row.AmountMinor!.Value) : null,
                rowsForOrder[0].Currency, status);
        });
    }
}
