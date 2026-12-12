namespace Ticketing.Booking.Domain;

/// <summary>
/// Đơn hàng được tạo từ Hold (checkout). Kế thừa ExpiresAt từ Hold.
/// Mỗi Order có duy nhất 1 Hold (UNIQUE constraint trên hold_id).
/// </summary>
public class Order
{
    public Guid Id { get; set; }
    public Guid HoldId { get; set; }
    public Guid ActorId { get; set; }
    public OrderStatus Status { get; set; }
    public long AmountMinor { get; set; }
    public string Currency { get; set; } = "VND";
    public long TicketSubtotalMinor { get; set; }
    public long PlatformFeeMinor { get; set; }
    public long PlatformFeeRefundedMinor { get; set; }
    public long VatOnFeeMinor { get; set; }
    public long BuyerTotalMinor { get; set; }
    public string FeeBearer { get; set; } = null!;
    public Guid FeePolicyId { get; set; }
    public int FeePolicyVersion { get; set; }
    public string? FeeCalculationParametersJson { get; set; }
    public string? FeeRoundingMode { get; set; }
    public string? RefundFeeRulesJson { get; set; }
    public long? OrganizerPayableMinor { get; set; }
    public PayoutStatus? PayoutStatus { get; set; }
    public DateTime? PayoutReconciledAt { get; set; }
    public Guid? PayoutReconciledBy { get; set; }
    public DateTime? PayoutScheduledAt { get; set; }
    public Guid? PayoutScheduledBy { get; set; }
    public DateTime? PayoutConfirmedAt { get; set; }
    public Guid? PayoutConfirmedBy { get; set; }
    public string? PayoutReference { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? PaidAt { get; set; }
    public DateTime CreatedAt { get; set; }

    /// <summary>Catalog details captured at checkout for durable order and email history.</summary>
    public Guid? EventId { get; set; }
    public Guid? ShowId { get; set; }
    public DateTime? ShowEndAt { get; set; }
    public string? EventName { get; set; }
    public DateTime? ShowStartAt { get; set; }
    public string? VenueName { get; set; }
    public string? VenueAddress { get; set; }

    // ------------------------------------------------------------------
    // Buyer snapshot + bằng chứng chấp thuận điều khoản.
    //
    // Cột nullable vì dữ liệu orders ĐÃ TỒN TẠI không có buyer/consent — NULL ở đây
    // nghĩa là "hệ thống chưa ghi nhận", KHÔNG phải "khách từ chối". Bơm giá trị giả
    // (chuỗi rỗng, false) vào dữ liệu lịch sử sẽ biến dữ liệu không biết thành dữ liệu
    // sai. Order tạo từ thời điểm này trở đi LUÔN có đủ 6 giá trị — ràng buộc đó do
    // CreateOrderHandler chốt trước khi ghi và do CHECK constraint ở DB bảo vệ lần nữa.
    //
    // KHÔNG đưa các trường này vào OrderView/response: chúng là PII, chỉ dùng cho
    // đối soát/thuế nội bộ và checkout/receipt owner-scoped, no-store. Xem docs/module-booking/02-ky-thuat.md.
    // ------------------------------------------------------------------
    public string? BuyerFullName { get; set; }
    public string? BuyerEmail { get; set; }
    public string? BuyerPhone { get; set; }

    /// <summary>Chỉ ghi true — không tạo order khi khách chưa chấp thuận điều khoản.</summary>
    public bool? TermsAccepted { get; set; }

    public string? TermsVersion { get; set; }

    /// <summary>Mốc chấp thuận do DB quyết định (NOW() của transaction), không tin client.</summary>
    public DateTime? TermsAcceptedAt { get; set; }

    public ICollection<OrderItem> Items { get; set; } = new List<OrderItem>();
    public Hold? Hold { get; set; }
}
