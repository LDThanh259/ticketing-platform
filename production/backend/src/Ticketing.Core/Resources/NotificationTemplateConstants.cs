namespace Ticketing.Core.Resources;

/// <summary>
/// Mã template thông báo chuẩn dùng chung cho toàn bộ modules.
/// Đây là contract giữa module phát sinh sự kiện và module Notification
/// (giá trị chính là template code lưu trong DB — không đổi giá trị đã seed).
/// </summary>
public static class NotificationTemplateConstants
{
    // Identity / Auth
    public const string IdentityRegistration = "IDENTITY_REGISTRATION";
    public const string IdentityForgotPassword = "IDENTITY_FORGOT_PASSWORD";
    public const string ChangePasswordSuccess = "ChangePasswordSuccess";
    public const string AccountActivatedManually = "identity.account_activated_manually";

    // Listing (RentUp)
    public const string ListingCreated = "ListingCreated";
    public const string ListingApproved = "ListingApproved";
    public const string ListingRejected = "ListingRejected";

    // Payment — key ổn định dùng cho thông báo sự kiện. PaymentCompleted/PaymentFailed
    // bên dưới là template đã seed từ trước, GIỮ NGUYÊN để không mất dữ liệu cũ.
    public const string PaymentSucceeded = "payment.succeeded";
    public const string PaymentFailedEvent = "payment.failed";
    public const string PaymentCompleted = "PaymentCompleted";
    public const string PaymentFailed = "PaymentFailed";

    // Booking — key ổn định dùng cho thông báo sự kiện.
    public const string BookingSucceeded = "booking.succeeded";
    public const string BookingCancelled = "booking.event_cancelled";
    public const string BookingFailed = "booking.failed";
    public const string RefundRequested = "booking.refund_requested";
    public const string RefundCompleted = "booking.refund_completed";

    // Chat
    public const string ChatNewMessage = "ChatNewMessage";
}
