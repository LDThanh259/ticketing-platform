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