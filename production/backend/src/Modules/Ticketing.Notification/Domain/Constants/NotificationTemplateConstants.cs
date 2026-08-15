namespace Ticketing.Notification.Domain.Constants;

/// <summary>
/// Danh sách mã template thông báo chuẩn của module.
/// Giá trị chính là template code lưu trong DB — không đổi giá trị đã seed
/// (đặc biệt 2 mã Identity) để không phá dữ liệu môi trường cũ.
/// </summary>
public static class NotificationTemplateConstants
{
    // Identity / Auth
    public const string IdentityRegistration = "IDENTITY_REGISTRATION";
    public const string IdentityForgotPassword = "IDENTITY_FORGOT_PASSWORD";
    public const string ChangePasswordSuccess = "ChangePasswordSuccess";

    // Listing (RentUp)
    public const string ListingCreated = "ListingCreated";
    public const string ListingApproved = "ListingApproved";
    public const string ListingRejected = "ListingRejected";

    // Payment
    public const string PaymentCompleted = "PaymentCompleted";
    public const string PaymentFailed = "PaymentFailed";

    // Chat
    public const string ChatNewMessage = "ChatNewMessage";
}
