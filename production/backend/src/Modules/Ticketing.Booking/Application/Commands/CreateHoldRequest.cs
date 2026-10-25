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
    bool IdempotentReplay = false,
    DateTime? ServerTime = null,
    Guid? ExistingHoldId = null,
    Guid? ExistingOrderId = null,
    Guid? ExistingOrderHoldId = null)
{
    public static CreateHoldResult Ok(Guid holdId, DateTime expiresAt, DateTime serverTime) =>
        new(true, holdId, expiresAt, ServerTime: serverTime);

    /// <summary>
    /// Request lặp lại cùng IdempotencyKey — trả kết quả hold cũ.
    /// ExpiresAt là deadline THẬT của hold (đọc lại từ bảng holds), không phải
    /// ExpiresAt của bản ghi idempotency (đó là mốc hết hạn retention 24h).
    /// ServerTime là DB now của lần replay để FE đếm ngược chính xác.
    /// </summary>
    public static CreateHoldResult Replay(Guid holdId, DateTime expiresAt, DateTime serverTime) =>
        new(true, holdId, expiresAt, IdempotentReplay: true, ServerTime: serverTime);

    public static CreateHoldResult Fail(
        BookingErrorCode code,
        string? message = null,
        Guid? existingHoldId = null,
        Guid? existingOrderId = null,
        Guid? existingOrderHoldId = null) =>
        new(false, ErrorCode: code, ErrorMessage: message, ExistingHoldId: existingHoldId,
            ExistingOrderId: existingOrderId, ExistingOrderHoldId: existingOrderHoldId);
}
