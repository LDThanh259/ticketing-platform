namespace Ticketing.Core.Resources;

/// <summary>
/// Phân loại phạm vi của một notification key.
/// <para><b>System</b> — thông báo thuộc tài khoản/nền tảng, KHÔNG gắn với event.
/// Chỉ admin cấu hình được; ban tổ chức không thấy và không sửa.</para>
/// <para><b>Event</b> — thông báo gắn với event cụ thể (booking, thanh toán...).
/// Admin cấu hình template mặc định làm fallback, ban tổ chức cấu hình riêng
/// cho event họ sở hữu.</para>
/// </summary>
public enum NotificationKeyGroup
{
    System = 0,
    Event = 1
}

/// <summary>Một notification key ổn định cùng metadata cho UI cấu hình.</summary>
/// <param name="Key">Giá trị ổn định dùng làm <c>NotificationTemplate.Code</c>. KHÔNG phải tên hiển thị.</param>
/// <param name="DisplayName">Tên hiển thị cho người quản trị — không dùng làm key.</param>
/// <param name="Group">System hay Event.</param>
/// <param name="Variables">Tập biến hợp lệ. Template dùng biến ngoài tập này sẽ bị từ chối khi lưu.</param>
public sealed record NotificationKeyDefinition(
    string Key,
    string DisplayName,
    NotificationKeyGroup Group,
    IReadOnlyList<string> Variables);

/// <summary>
/// Danh mục notification key — nguồn sự thật duy nhất cho key, phân loại phạm vi
/// và tập biến hợp lệ. UI đọc danh mục này qua API nên không tự chế key thêm,
/// và backend validate template theo đúng tập biến ở đây.
/// </summary>
public static class NotificationKeyCatalog
{
    private static readonly NotificationKeyDefinition[] Definitions =
    [
        // ---------------- Thông báo sự kiện ----------------
        new(NotificationTemplateConstants.BookingSucceeded, "Booking thành công", NotificationKeyGroup.Event,
            ["BookingCode", "OrderCode", "EventName", "ShowName", "VenueName", "VenueAddress", "Quantity", "TicketTypeSummary", "TotalAmount", "Currency", "TicketListHtml", "EventBannerUrl"]),
        new(NotificationTemplateConstants.BookingCancelled, "Sự kiện bị hủy", NotificationKeyGroup.Event,
            ["BookingCode", "EventName", "ShowName", "VenueName", "VenueAddress", "Reason"]),
        new(NotificationTemplateConstants.BookingFailed, "Booking thất bại", NotificationKeyGroup.Event,
            ["BookingCode", "EventName", "ShowName", "Reason"]),
        new(NotificationTemplateConstants.RefundRequested, "Đã ghi nhận yêu cầu hoàn tiền", NotificationKeyGroup.Event,
            ["BookingCode", "EventName", "ShowName", "VenueName", "VenueAddress", "Quantity", "TotalAmount", "Currency", "Reason"]),
        new(NotificationTemplateConstants.RefundCompleted, "Đã xác nhận hoàn tiền", NotificationKeyGroup.Event,
            ["BookingCode", "EventName", "ShowName", "VenueName", "VenueAddress", "Quantity", "TotalAmount", "Currency"]),
        new(NotificationTemplateConstants.PaymentSucceeded, "Thanh toán thành công", NotificationKeyGroup.Event,
            ["BookingCode", "EventName", "ShowName", "TransactionId", "TotalAmount", "Currency"]),
        new(NotificationTemplateConstants.PaymentFailedEvent, "Thanh toán thất bại", NotificationKeyGroup.Event,
            ["BookingCode", "EventName", "ShowName", "TransactionId", "Reason"]),

        // ---------------- Thông báo hệ thống ----------------
        new(NotificationTemplateConstants.ChangePasswordSuccess, "Đổi mật khẩu thành công", NotificationKeyGroup.System,
            ["Username", "Time"]),

        // Email xác thực đăng ký. Tập biến bám theo luồng LINK của
        // IdentityAccountEmailConsumer, KHÔNG phải OTP: template seed từng dùng {{Otp}} trong
        // khi consumer không bao giờ cấp biến đó, nên nội dung gửi ra bị chỗ trống. Tập biến ở
        // đây cũng chính là thứ validate template dùng, nên hai bên phải khớp.
        new(NotificationTemplateConstants.IdentityRegistration, "Xác thực người dùng (Đăng ký)", NotificationKeyGroup.System,
            ["Username", "ConfirmationLink"]),
        new(NotificationTemplateConstants.IdentityForgotPassword, "Đặt lại mật khẩu", NotificationKeyGroup.System,
            ["Username", "ResetLink"]),
    ];

    public static IReadOnlyList<NotificationKeyDefinition> All => Definitions;

    public static NotificationKeyDefinition? Find(string key) =>
        Definitions.FirstOrDefault(d => string.Equals(d.Key, key, StringComparison.Ordinal));

    public static bool IsKnown(string key) => Find(key) is not null;

    public static NotificationKeyGroup? GroupOf(string key) => Find(key)?.Group;

    public static bool IsEventKey(string key) => GroupOf(key) == NotificationKeyGroup.Event;

    public static bool IsSystemKey(string key) => GroupOf(key) == NotificationKeyGroup.System;
}
