namespace Ticketing.Core.Contracts;

/// <summary>
/// Hỏi "các show này đã có giao dịch chưa" — câu trả lời DUY NHẤT mà Catalog cần để
/// quyết định có cho đổi <c>Event.Currency</c> hay không.
///
/// <para><b>Vì sao nhận showId thay vì eventId.</b> Order/PaymentAttempt nằm ở module
/// Booking/Payment và đi tới show, không đi tới event. Catalog (nơi gọi) đã nạp sẵn
/// aggregate nên có <c>Event.Shows</c> ngay trong tay — truyền showId xuống giữ cho
/// Booking không cần gọi ngược lại Catalog để tra event → show, và giữ đúng một chiều
/// phụ thuộc (Booking → Catalog).</para>
///
/// <para><b>Vì sao là interface thay vì đọc thẳng.</b> Đọc bảng order từ Catalog là vi
/// phạm ModuleDependencyRules.md ("Disallowed: cross-cutting direct data access").
/// Booking implement, Catalog consume — cùng pattern với
/// <see cref="ICatalogTicketTypeReader"/> nhưng ngược chiều, vì ở đây Catalog là bên
/// CẦN hỏi.</para>
///
/// <para><b>Chỉ cần trả về "đã có order".</b> Mọi payment attempt đều phải có order
/// trước (POST /api/payments/* đọc order ở trạng thái PendingPayment), nên "đã có
/// order" là tập hợp rộng hơn "đã có payment" — chặn theo order vẫn đúng mà không cần
/// thêm dependency Catalog → Payment.</para>
///
/// <para><b>Fail closed.</b> Implementation phải ném khi không xác định được; phía
/// Catalog coi lỗi là "đã có giao dịch" và chặn đổi currency, chứ không mở.</para>
/// </summary>
public interface IEventTransactionProbe
{
    Task<bool> HasTransactionsAsync(
        IReadOnlyCollection<Guid> showIds,
        CancellationToken cancellationToken = default);
}
