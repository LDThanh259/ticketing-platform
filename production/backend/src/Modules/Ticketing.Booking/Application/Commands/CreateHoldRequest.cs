namespace Ticketing.Booking.Application.Commands;

/// <summary>Một ghế cụ thể cần giữ.</summary>
public sealed record SeatHoldRequest(Guid InventoryUnitId);

/// <summary>Một yêu cầu giữ GA theo bucket.</summary>
public sealed record GaHoldRequest(Guid BucketId, int Quantity);

/// <summary>
/// Yêu cầu tạo Hold — danh sách ghế + GA items.
/// Duplicate seat bị reject; GA trùng bucket được tự gộp.
/// IdempotencyKey + RequestFingerprint dùng cho ADR-008 (replay an toàn).
/// </summary>
public sealed record CreateHoldRequest(
    Guid ShowId,
    IReadOnlyList<SeatHoldRequest> Seats,
    IReadOnlyList<GaHoldRequest> GaItems,
    string? IdempotencyKey = null,
    string? RequestFingerprint = null);

/// <summary>Kết quả tạo Hold.</summary>
public sealed record CreateHoldResult(
    bool Success,
    Guid? HoldId = null,
    DateTime? ExpiresAt = null,
    BookingErrorCode? ErrorCode = null,
    string? ErrorMessage = null,
    bool IdempotentReplay = false)
{
    public static CreateHoldResult Ok(Guid holdId, DateTime expiresAt) =>
        new(true, holdId, expiresAt);

    /// <summary>Request lặp lại cùng IdempotencyKey — trả kết quả hold cũ.</summary>
    public static CreateHoldResult Replay(Guid holdId, DateTime expiresAt) =>
        new(true, holdId, expiresAt, IdempotentReplay: true);

    public static CreateHoldResult Fail(BookingErrorCode code, string? message = null) =>
        new(false, ErrorCode: code, ErrorMessage: message);
}
