using Microsoft.EntityFrameworkCore;
using Ticketing.Admission.Domain;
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

    public sealed record GateTotal(Guid GateId, string Code, string Name, bool Active, int CheckedInCount);

    public sealed record StaffTotal(Guid StaffUserId, int CheckedInCount);

    public sealed record OutcomeTotal(string Outcome, int ScanCount);

    public sealed record HourTotal(DateTime HourUtc, int CheckedInCount);

    public sealed record OperationsSummary(
        int ConfiguredGateCount,
        int ActiveGateCount,
        int AssignedStaffCount,
        int FailedScansLast7Days,
        int DuplicateScansLast7Days,
        IReadOnlyList<GateTotal> ByGate,
        IReadOnlyList<HourTotal> ByHourLast24Hours,
        IReadOnlyList<StaffTotal> ByStaff,
        IReadOnlyList<OutcomeTotal> ByOutcomeLast7Days);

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

    /// <summary>
    /// Operational snapshot from Admission-owned gates, assignments, accepted check-ins, and
    /// short-retention scan attempts. Staff IDs stay inside the API process and scan payload
    /// data is never returned.
    /// </summary>
    public async Task<OperationsSummary> GetOperationsSummaryAsync(
        IReadOnlyCollection<Guid> showIds,
        DateTime nowUtc,
        CancellationToken ct = default)
    {
        if (showIds.Count == 0) return new OperationsSummary(0, 0, 0, 0, 0, [], [], [], []);

        var gates = await db.Gates.AsNoTracking()
            .Where(g => showIds.Contains(g.ShowId))
            .OrderBy(g => g.Name)
            .Select(g => new { g.Id, g.Code, g.Name, g.Status })
            .ToListAsync(ct);
        var activeStaff = await db.Assignments.AsNoTracking()
            .Where(a => showIds.Contains(a.ShowId) && a.RevokedAt == null && a.ValidFrom <= nowUtc &&
                        (a.ValidUntil == null || a.ValidUntil > nowUtc))
            .Select(a => a.StaffUserId)
            .Distinct()
            .CountAsync(ct);

        // Check-in thủ công không đi qua cổng nào nên không cộng vào số của cổng.
        var checkInCounts = await db.CheckIns.AsNoTracking()
            .Where(c => showIds.Contains(c.ShowId) && c.GateId != null)
            .GroupBy(c => c.GateId!.Value)
            .Select(g => new { GateId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.GateId, x => x.Count, ct);

        var staffCheckInCounts = await db.CheckIns.AsNoTracking()
            .Where(c => showIds.Contains(c.ShowId))
            .GroupBy(c => c.StaffUserId)
            .Select(g => new StaffTotal(g.Key, g.Count()))
            .ToListAsync(ct);

        var dayStart = nowUtc.AddHours(-24);
        var hourly = await db.CheckIns.AsNoTracking()
            .Where(c => showIds.Contains(c.ShowId) && c.CheckedInAt >= dayStart && c.CheckedInAt < nowUtc)
            .GroupBy(c => new { Date = c.CheckedInAt.Date, c.CheckedInAt.Hour })
            .Select(g => new { g.Key.Date, g.Key.Hour, Count = g.Count() })
            .ToListAsync(ct);

        // ScanAttempt rows are automatically pruned after seven days. Keep this bound explicit
        // so consumers do not mistake a zero for a lifetime total.
        var attemptsSince = nowUtc.AddDays(-7);
        var attemptOutcomes = await db.ScanAttempts.AsNoTracking()
            .Where(a => showIds.Contains(a.ShowId) && a.AttemptedAt >= attemptsSince && a.AttemptedAt < nowUtc)
            .GroupBy(a => a.Outcome)
            .Select(g => new { Outcome = g.Key, Count = g.Count() })
            .ToListAsync(ct);
        var duplicateScans = attemptOutcomes
            .Where(x => x.Outcome == nameof(CheckInResultCode.AlreadyUsed))
            .Sum(x => x.Count);
        var failedScans = attemptOutcomes
            .Where(x => x.Outcome != nameof(CheckInResultCode.Accepted) &&
                        x.Outcome != nameof(CheckInResultCode.Replayed) &&
                        x.Outcome != nameof(CheckInResultCode.AlreadyUsed))
            .Sum(x => x.Count);
        var outcomes = attemptOutcomes
            .Select(x => new OutcomeTotal(x.Outcome, x.Count))
            .OrderByDescending(x => x.ScanCount)
            .ThenBy(x => x.Outcome)
            .ToArray();

        return new OperationsSummary(
            gates.Count,
            gates.Count(g => g.Status == GateStatus.Active),
            activeStaff,
            failedScans,
            duplicateScans,
            [.. gates.Select(g => new GateTotal(
                g.Id, g.Code, g.Name, g.Status == GateStatus.Active, checkInCounts.GetValueOrDefault(g.Id)))],
            [.. hourly.Select(x => new HourTotal(
                    DateTime.SpecifyKind(x.Date.AddHours(x.Hour), DateTimeKind.Utc), x.Count))
                .OrderBy(x => x.HourUtc)],
            [.. staffCheckInCounts.OrderByDescending(x => x.CheckedInCount).ThenBy(x => x.StaffUserId)],
            outcomes);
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

    public sealed record TicketCheckIn(Guid TicketId, DateTime CheckedInAt, CheckInMethod Method, Guid? GateId);

    /// <summary>Lần nhận vé (nếu có) của từng vé, kèm cách check-in — cho màn check-in thủ công.</summary>
    public async Task<IReadOnlyDictionary<Guid, TicketCheckIn>> GetTicketCheckInsAsync(
        IReadOnlyCollection<Guid> ticketIds, CancellationToken ct = default)
    {
        if (ticketIds.Count == 0) return new Dictionary<Guid, TicketCheckIn>();

        var rows = await db.CheckIns.AsNoTracking()
            .Where(c => ticketIds.Contains(c.TicketId))
            .Select(c => new TicketCheckIn(c.TicketId, c.CheckedInAt, c.Method, c.GateId))
            .ToListAsync(ct);

        return rows.ToDictionary(r => r.TicketId, r => r with { CheckedInAt = Utc(r.CheckedInAt) });
    }

    private static DateTime? AsUtc(DateTime? value) => value is { } v ? Utc(v) : null;
}
