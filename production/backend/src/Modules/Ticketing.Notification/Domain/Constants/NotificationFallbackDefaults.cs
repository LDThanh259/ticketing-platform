using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Domain.Constants;

/// <summary>
/// Nội dung thông báo mặc định (fallback) khi không tìm thấy Template trong DB.
/// Giúp hệ thống vẫn gửi được thông báo cơ bản thay vì fail cứng.
/// Template syntax thống nhất: {{key}}.
/// </summary>
public static class NotificationFallbackDefaults
{
    private static readonly Dictionary<string, (string Title, string Content)> Fallbacks = new()
    {
        {
            NotificationTemplateConstants.ListingCreated,
            ("Tin đăng được khởi tạo thành công", "Tin đăng {{Title}} của bạn đã được gửi và đang chờ phê duyệt.")
        },
        {
            NotificationTemplateConstants.ListingApproved,
            ("Tin đăng đã được phê duyệt", "Chúc mừng! Tin đăng {{Title}} của bạn đã được quản trị viên {{AdminName}} phê duyệt và hiển thị trên hệ thống.")
        },
        {
            NotificationTemplateConstants.ListingRejected,
            ("Tin đăng bị từ chối", "Tin đăng {{Title}} của bạn đã bị từ chối. Lý do: {{Reason}}.")
        },
        {
            NotificationTemplateConstants.IdentityRegistration,
            ("Chào mừng bạn đến với RentUp", "Chào {{Username}}, mã xác thực đăng ký của bạn là: {{OtpCode}}. Mã có hiệu lực trong 15 phút.")
        },
        {
            NotificationTemplateConstants.IdentityForgotPassword,
            ("Yêu cầu khôi phục mật khẩu", "Chào {{Username}}, mã xác thực khôi phục mật khẩu của bạn là: {{OtpCode}}. Vui lòng không cung cấp mã này cho bất kỳ ai.")
        },
        {
            NotificationTemplateConstants.PaymentCompleted,
            ("Thanh toán thành công", "Giao dịch {{TransactionId}} thanh toán cho gói {{PackageName}} số tiền {{Amount}} VND đã hoàn tất thành công.")
        },
        {
            NotificationTemplateConstants.PaymentFailed,
            ("Thanh toán thất bại", "Giao dịch {{TransactionId}} thanh toán cho gói {{PackageName}} số tiền {{Amount}} VND không thành công. Vui lòng thử lại hoặc liên hệ hỗ trợ.")
        },
        {
            NotificationTemplateConstants.ChatNewMessage,
            ("Tin nhắn mới", "Bạn có tin nhắn mới từ {{SenderName}} về {{ListingTitle}}: \"{{MessageContent}}\".")
        },

        // Thông báo sự kiện — key ổn định. Có fallback riêng để lúc chưa có template ở
        // CẢ hai tầng (event-specific và event-default) vẫn gửi được nội dung đúng loại,
        // thay vì rơi vào câu chung "Thông báo hệ thống" của nhánh cuối.
        {
            NotificationTemplateConstants.BookingSucceeded,
            ("Booking thành công", "Đơn {{BookingCode}} của bạn cho {{EventName}} đã được thanh toán thành công. Số lượng: {{Quantity}} vé. Tổng tiền: {{TotalAmount}} {{Currency}}.")
        },
        {
            NotificationTemplateConstants.BookingFailed,
            ("Booking không hoàn tất", "Đơn {{BookingCode}} của bạn cho {{EventName}} không hoàn tất. Lý do: {{Reason}}.")
        },
        {
            NotificationTemplateConstants.PaymentSucceeded,
            ("Thanh toán thành công", "Thanh toán {{TotalAmount}} {{Currency}} cho {{EventName}} đã hoàn tất. Mã giao dịch: {{TransactionId}}.")
        },
        {
            NotificationTemplateConstants.PaymentFailedEvent,
            ("Thanh toán thất bại", "Thanh toán cho {{EventName}} không thành công. Lý do: {{Reason}}.")
        }
    };

    /// <summary>
    /// Render nội dung thông báo từ fallback (chỉ dùng cú pháp {{key}}).
    /// </summary>
    public static NotificationContent Render(string templateCode, Dictionary<string, object> data)
    {
        if (Fallbacks.TryGetValue(templateCode, out var fallback))
        {
            var title = ReplaceVariables(fallback.Title, data);
            var content = ReplaceVariables(fallback.Content, data);

            return NotificationContent.CreateForAllChannels(
                pushTitle: title,
                pushContent: content,
                emailSubject: title,
                emailBody: content,
                smsContent: content);
        }

        var defaultTitle = "Thông báo hệ thống";
        var defaultContent = $"Bạn có thông báo mới (Mã: {templateCode})";

        return NotificationContent.CreateForAllChannels(
            pushTitle: defaultTitle,
            pushContent: defaultContent,
            emailSubject: defaultTitle,
            emailBody: defaultContent,
            smsContent: defaultContent);
    }

    /// <summary>
    /// Lấy định nghĩa fallback thô (chưa render) để tạo template tự động khi cần.
    /// </summary>
    public static (string Title, string Content)? GetFallbackDefinition(string templateCode)
        => Fallbacks.TryGetValue(templateCode, out var fallback) ? fallback : null;

    private static string ReplaceVariables(string template, Dictionary<string, object> data)
    {
        if (string.IsNullOrEmpty(template))
        {
            return string.Empty;
        }

        var result = template;
        foreach (var kvp in data)
        {
            result = result.Replace($"{{{{{kvp.Key}}}}}", kvp.Value?.ToString() ?? string.Empty);
        }

        return result;
    }
}
