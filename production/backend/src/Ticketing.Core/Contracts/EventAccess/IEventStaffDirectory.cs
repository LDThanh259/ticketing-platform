namespace Ticketing.Core.Contracts.EventAccess;

/// <summary>Kết quả xét một người có được xếp ca hoặc quét vé ở một suất diễn tại một thời điểm.</summary>
/// <param name="EventMemberId">Lần tham gia sự kiện làm căn cứ; null khi không đủ điều kiện.</param>
/// <param name="ValidUntil">Mốc hết hiệu lực sớm nhất đã biết của lần tham gia, để kẹp hạn ca trực.</param>
/// <param name="Reason">Mã lý do khi không đủ điều kiện, dùng cho log; không trả ra client.</param>
public sealed record ScannerEligibility(
    bool Eligible,
    Guid? EventMemberId,
    Guid? EventId,
    Guid? OrganizationId,
    DateTime? ValidUntil,
    string? Reason)
{
    public static ScannerEligibility Denied(string reason, Guid? eventId = null, Guid? organizationId = null) =>
        new(false, null, eventId, organizationId, null, reason);
}

/// <summary>Một nhân sự đủ điều kiện xếp ca.</summary>
public sealed record EventStaffMemberDto(
    Guid EventMemberId,
    Guid UserId,
    string? Email,
    string? DisplayName,
    string Source,
    DateTime? ExpiresAt);

/// <summary>
/// Nhân sự sự kiện đủ điều kiện soát vé, cho Admission. Admission không tham chiếu Catalog; Catalog
/// đăng ký implementation.
/// </summary>
public interface IEventStaffDirectory
{
    /// <summary>
    /// Xét tại thời điểm <paramref name="at"/>: bản ghi nhân sự đã bắt đầu, chưa thu hồi hoặc thu
    /// hồi sau <paramref name="at"/>, chưa hết hạn, có vai trò soát vé, và với nguồn nội bộ thì thành
    /// viên BTC đúng lần tham gia và không đang tạm ngưng từ trước <paramref name="at"/>.
    /// </summary>
    Task<ScannerEligibility> GetScannerEligibilityAsync(
        Guid userId, Guid showId, DateTime at, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<EventStaffMemberDto>> ListEligibleScannersAsync(
        Guid eventId, CancellationToken cancellationToken = default);
}
