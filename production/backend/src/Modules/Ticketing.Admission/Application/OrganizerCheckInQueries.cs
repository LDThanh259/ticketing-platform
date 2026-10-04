using Microsoft.EntityFrameworkCore;
using Ticketing.Admission.Persistence;

namespace Ticketing.Admission.Application;

/// <summary>
/// Thống kê check-in phục vụ Ban tổ chức. <b>Chỉ đọc bảng <c>check_ins</c> của Admission.</b>
///
/// <para><b>Đây là nguồn duy nhất cho "đã check-in".</b> Vé không mang trạng thái check-in
/// (D11: Admission sở hữu trạng thái đã dùng, Ticketing không ghi đè). Suy ra từ
/// <c>IssuedCount − CheckedInCount</c> là đoán — vé có thể bị thu hồi hoặc khách chưa tới cổng.</para>
///
/// <para><b>Scope.</b> Module không biết organizer/organization; caller đã xác minh sở hữu ở
/// Catalog rồi truyền xuống tập <c>showIds</c>.</para>
///
/// <para>Bảng chỉ ghi kết quả <see cref="CheckInOutcome.Accepted"/> (D13), nên "có dòng" =
/// "đã vào cổng" — không cần lọc outcome.</para>
/// </summary>
public sealed class OrganizerCheckInQueries(AdmissionDbContext db)
{
    public sealed record ShowTotal(Guid ShowId, int CheckedInCount, DateTime? FirstCheckedInAt, DateTime? LastCheckedInAt);

    public sealed record Totals(int CheckedInCount, IReadOnlyList<ShowTotal> ByShow);

    private static DateTime Utc(DateTime value) =>
        value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc);

    public async Task<Totals> GetTotalsAsync(
        IReadOnlyCollection<Guid> showIds, CancellationToken ct = default)
    {
        if (showIds.Count == 0) return new Totals(0, []);

        var scoped = db.CheckIns.AsNoTracking().Where(c => showIds.Contains(c.ShowId));

        // Gộp ở SQL, sắp xếp ở memory: một dòng cho mỗi suất (vài chục dòng), còn `OrderBy`
        // đặt sau `Select` vào một positional record thì không provider nào dịch nổi.
        var rows = await scoped
            .GroupBy(c => c.ShowId)
            .Select(g => new ShowTotal(
                g.Key,
                g.Count(),
                g.Min(c => c.CheckedInAt),
                g.Max(c => c.CheckedInAt)))
            .ToListAsync(ct);

        var byShow = rows
            .Select(s => s with { FirstCheckedInAt = AsUtc(s.FirstCheckedInAt), LastCheckedInAt = AsUtc(s.LastCheckedInAt) })
            .OrderByDescending(s => s.ShowId)
            .ToList();

        return new Totals(byShow.Sum(s => s.CheckedInCount), byShow);
    }

    /// <summary>Tập vé đã vào cổng — dùng để gắn nhãn "đã check-in" cho từng dòng người tham dự.</summary>
    public async Task<IReadOnlySet<Guid>> GetAcceptedTicketIdsAsync(
        IReadOnlyCollection<Guid> ticketIds, CancellationToken ct = default)
    {
        if (ticketIds.Count == 0) return new HashSet<Guid>();

        var ids = await db.CheckIns.AsNoTracking()
            .Where(c => ticketIds.Contains(c.TicketId))
            .Select(c => c.TicketId)
            .ToListAsync(ct);

        return ids.ToHashSet();
    }

    private static DateTime? AsUtc(DateTime? value) => value is { } v ? Utc(v) : null;
}