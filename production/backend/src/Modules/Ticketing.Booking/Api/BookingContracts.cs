using System.ComponentModel.DataAnnotations;

namespace Ticketing.Booking.Api;

// =====================================================================================
// Wire contract của public Booking API (BOOKING-003..007).
//
// Ranh giới PII (đã chốt):
//   - Request  : KHÔNG có field actor/user. Server luôn resolve actor từ
//                ICurrentUserContext (session/claims). Client gửi `actorId` trong body
//                sẽ bị bỏ qua — System.Text.Json bỏ qua member lạ và DTO không khai báo nó.
//   - Response : KHÔNG có buyer PII (tên/email/điện thoại), không có payment instrument,
//                gateway reference/secret/token/signature, không có idempotency key và
//                không có actorId nội bộ. Hold không lưu PII; Order lưu buyer snapshot và
//                consent nội bộ. Chỉ checkout/receipt owner-scoped trả buyer contact, no-store.
// =====================================================================================

// -------------------------------------------------------------------------------------
// Requests
// -------------------------------------------------------------------------------------

/// <summary>POST /api/booking/holds — thân request gốc của CreateHoldHandler.</summary>
public sealed record CreateHoldBody(
    Guid ShowId,
    IReadOnlyList<SeatHoldBody>? Seats,
    IReadOnlyList<GaHoldBody>? GaItems);

public sealed record SeatHoldBody(Guid InventoryUnitId);

public sealed record GaHoldBody(Guid BucketId, int Quantity);

/// <summary>POST /api/booking/orders — thân checkout.</summary>
public sealed record CreateOrderBody(
    Guid HoldId,
    BuyerBody? Buyer,
    bool TermsAccepted,
    string? TermsVersion,
    long AcceptedTotal,
    [property: Range(1, int.MaxValue)] int AcceptedFeePolicyVersion,
    /// <summary>
    /// Currency buyer đã xác nhận (ISO 4217). TUỲ chọn: bỏ trống thì không kiểm tra.
    /// Có giá trị mà lệch với giá máy chủ thì trả PriceChanged, y hệt acceptedTotal.
    /// </summary>
    string? AcceptedCurrency = null);

public sealed record FeeQuoteResponse(
    long TicketSubtotalMinor,
    long PlatformFeeMinor,
    long VatOnFeeMinor,
    long BuyerTotalMinor,
    string Currency,
    string FeeBearer,
    Guid FeePolicyId,
    int FeePolicyVersion);

public sealed record BuyerBody(string? FullName, string? Email, string? Phone);

// -------------------------------------------------------------------------------------
// Responses
// -------------------------------------------------------------------------------------

/// <summary>
/// 201 khi tạo mới, 200 khi idempotent replay — cùng shape, cùng holdId/expiresAt
/// (hop-dong-chung.md: "POST tạo mới trả 201; replay trả 200 cùng resource/result").
/// </summary>
public sealed record CreateHoldResponse(
    Guid HoldId,
    DateTime ExpiresAt,
    DateTime ServerTime);

/// <summary>Hold đọc được của chính actor. Không chứa PII hay dữ liệu thanh toán.</summary>
public sealed record HoldResponse(
    Guid Id,
    Guid ShowId,
    string Status,
    string EffectiveStatus,
    DateTime ExpiresAt,
    DateTime ServerTime,
    IReadOnlyList<HoldItemView> Items);

/// <summary>Một dòng hold: hoặc 1 ghế (inventoryUnitId) hoặc 1 bucket GA (bucketId + quantity).</summary>
public sealed record HoldItemView(Guid? InventoryUnitId, Guid? BucketId, int Quantity);

/// <summary>DELETE /api/booking/holds/{id} — idempotent, luôn trả trạng thái hiện tại.</summary>
public sealed record CancelHoldResponse(Guid HoldId, string Status);

/// <summary>
/// DTO OrderView dùng chung cho POST /orders (201/replay 200), GET /orders/{id} và
/// item của GET /orders — một shape duy nhất, không suy ra biến thể.
///
/// Field được phép trả cho client: orderId, holdId, status, amountMinor, currency,
/// expiresAt, createdAt, event/show/venue snapshots, items.
/// Field KHÔNG được trả: buyer PII, payment instrument/gateway reference/secret,
/// actorId, idempotencyKey, tenant nội bộ.
/// </summary>
public sealed record OrderView(
    Guid OrderId,
    Guid HoldId,
    string Status,
    long AmountMinor,
    string Currency,
    DateTime ExpiresAt,
    DateTime CreatedAt,
    IReadOnlyList<OrderItemView> Items,
    long TicketSubtotalMinor,
    long PlatformFeeMinor,
    long VatOnFeeMinor,
    long BuyerTotalMinor,
    string? FeeBearer,
    Guid FeePolicyId,
    int FeePolicyVersion,
    string? EventName = null,
    DateTime? ShowStartAt = null,
    string? VenueName = null,
    string? VenueAddress = null,
    DateTime? PaidAt = null,
    Guid? EventId = null,
    Guid? ShowId = null,
    DateTime? ShowEndAt = null);

/// <summary>
/// Contact snapshot returned only by the owner-scoped, no-store checkout endpoint (any status)
/// and receipt endpoint (Paid only). Intentionally excluded from OrderView and order lists.
/// </summary>
public sealed record OrderReceiptView(string? BuyerFullName, string? BuyerEmail, string? BuyerPhone);

/// <summary>Snapshot giá tại thời điểm checkout, gom theo TicketTypeId.</summary>
public sealed record OrderItemView(Guid TicketTypeId, int Quantity, long UnitPriceMinor, string? TicketTypeName = null, Guid? OrderItemId = null, IReadOnlyList<OrderSeatView>? Seats = null);

public sealed record OrderSeatView(int TicketOrdinal, Guid InventoryUnitId, string SeatLabel, Guid SectionId);

/// <summary>
/// GET /api/booking/orders — envelope phẳng {items,totalCount,page,pageSize}.
/// Cố ý KHÔNG dùng PagedResult<T> của Core (PageNumber) và KHÔNG bọc ApiResponse<T>:
/// booking public API theo BOOKING-007 và FE bookingApi.ts, khác contract catalogApi.
/// </summary>
public sealed record OrderPageResponse(
    IReadOnlyList<OrderView> Items,
    long TotalCount,
    int Page,
    int PageSize);

/// <summary>Bước checkout còn thiếu của một lượt đang chờ. Chuỗi cố định, FE so khớp từng ký tự.</summary>
public static class PendingCheckoutStage
{
    /// <summary>Hold chưa có đơn: buyer còn phải điền thông tin nhận vé.</summary>
    public const string BuyerInfo = "BuyerInfo";
    /// <summary>Đã có đơn chờ thanh toán: buyer còn phải chọn và thực hiện thanh toán.</summary>
    public const string Payment = "Payment";
}

/// <summary>Trạng thái hiệu lực theo đồng hồ DB, không theo cột status đã sweep hay chưa.</summary>
public static class PendingCheckoutState
{
    public const string Active = "Active";
    public const string PendingPayment = "PendingPayment";
    public const string Expired = "Expired";
}

public sealed record PendingCheckoutLine(
    string? TicketTypeName,
    int Quantity,
    long? UnitPriceMinor,
    IReadOnlyList<string> SeatLabels);

/// <summary>
/// Một lượt đang chờ. <c>OrderId</c> null nghĩa là mới chỉ có hold. <c>AmountIsEstimate</c> = true
/// khi tổng chỉ là tiền vé tạm tính (hold chưa báo giá phí); null khi không định giá được.
/// </summary>
public sealed record PendingCheckoutView(
    Guid HoldId,
    Guid? OrderId,
    string Stage,
    string Status,
    DateTime ExpiresAt,
    DateTime CreatedAt,
    Guid? EventId,
    Guid? ShowId,
    string? EventName,
    DateTime? ShowStartAt,
    string? VenueName,
    string? Currency,
    long? AmountMinor,
    bool AmountIsEstimate,
    IReadOnlyList<PendingCheckoutLine> Lines);

/// <summary>GET /api/booking/pending-checkouts — <c>ServerTime</c> để FE đếm ngược theo đồng hồ DB.</summary>
public sealed record PendingCheckoutListResponse(IReadOnlyList<PendingCheckoutView> Items, DateTime ServerTime);
