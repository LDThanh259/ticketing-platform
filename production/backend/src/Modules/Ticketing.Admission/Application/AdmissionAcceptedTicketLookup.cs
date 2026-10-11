using Microsoft.EntityFrameworkCore;
using Ticketing.Admission.Persistence;
using Ticketing.Core.Contracts;

namespace Ticketing.Admission.Application;

/// <summary>
/// Hiện thực <see cref="IAcceptedTicketLookup"/> trên bảng <c>check_ins</c> của Admission.
///
/// <para>Bảng <c>check_ins</c> chỉ chứa kết quả Accepted, nên "có dòng" = "đã vào cổng".
/// Truy vấn không khóa và chỉ chọn cột <c>TicketId</c>: không PII, không mã đơn, không dữ liệu
/// thanh toán.</para>
///
/// <para>Đăng ký bằng <c>TryAdd</c> trong module Admission để Ticketing vẫn chạy được khi
/// thiếu module này (xem <see cref="EmptyAcceptedTicketLookup"/>).</para>
/// </summary>
public sealed class AdmissionAcceptedTicketLookup(AdmissionDbContext db) : IAcceptedTicketLookup
{
    public async Task<IReadOnlySet<Guid>> GetAcceptedTicketIdsAsync(
        IReadOnlyCollection<Guid> ticketIds, CancellationToken cancellationToken = default)
    {
        if (ticketIds.Count == 0) return new HashSet<Guid>();

        var ids = await db.CheckIns.AsNoTracking()
            .Where(c => ticketIds.Contains(c.TicketId))
            .Select(c => c.TicketId)
            .ToArrayAsync(cancellationToken);

        return ids.ToHashSet();
    }
}