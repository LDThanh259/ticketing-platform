using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Domain.Constants;

/// <summary>
/// Nội dung thông báo mặc định (fallback) khi không tìm thấy Template trong DB.
/// Giúp hệ thống vẫn gửi được thông báo cơ bản thay vì fail cứng.
/// Template syntax thống nhất: {{key}}.
/// </summary>
public static class NotificationFallbackDefaults
{
    public const string BookingSucceededEmailHtml = """
<table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" bgcolor="#f1f3ef" style="width:100%;margin:0;padding:0;background-color:#f1f3ef;font-family:Arial,Helvetica,sans-serif;color:#26312f;">
  <tr>
    <td align="center" style="padding:24px 12px;">
      <table role="presentation" width="600" cellpadding="0" cellspacing="0" border="0" style="width:100%;max-width:600px;border-collapse:separate;border-spacing:0;">
        <tr>
          <td bgcolor="#173f3a" style="padding:28px 26px 24px;border-radius:14px 14px 0 0;background-color:#173f3a;color:#ffffff;">
            <p style="margin:0 0 12px;font-size:11px;line-height:16px;font-weight:bold;letter-spacing:1.5px;color:#f3c47b;">VÉ ĐIỆN TỬ</p>
            <h1 style="margin:0;font-size:25px;line-height:32px;font-weight:700;color:#ffffff;">{{EventName}}</h1>
            <p style="margin:8px 0 0;font-size:14px;line-height:21px;color:#e3ece8;">{{ShowName}}</p>
            <p style="margin:4px 0 0;font-size:13px;line-height:20px;color:#e3ece8;">{{VenueName}} · {{VenueAddress}}</p>
          </td>
        </tr>
        <tr>
          <td bgcolor="#ffffff" style="padding:22px 24px 10px;background-color:#ffffff;">
            <p style="margin:0 0 6px;font-size:13px;line-height:19px;color:#66716e;">{{TicketTypeSummary}}</p>
            <p style="margin:0;font-size:17px;line-height:25px;font-weight:bold;color:#26312f;">{{Quantity}} vé · {{TotalAmount}} {{Currency}}</p>
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="margin-top:16px;border-top:1px solid #e6e9e4;">
              <tr>
                <td style="padding:12px 8px 4px 0;font-size:12px;line-height:18px;color:#66716e;">Mã đặt vé</td>
                <td align="right" style="padding:12px 0 4px 8px;font-size:12px;line-height:18px;font-weight:bold;color:#173f3a;">{{BookingCode}}</td>
              </tr>
              <tr>
                <td style="padding:4px 8px 12px 0;font-size:12px;line-height:18px;color:#66716e;">Mã đơn</td>
                <td align="right" style="padding:4px 0 12px 8px;font-size:10px;line-height:16px;color:#66716e;word-break:break-all;">{{OrderCode}}</td>
              </tr>
            </table>
          </td>
        </tr>
        <tr>
          <td bgcolor="#ffffff" style="padding:8px 16px 20px;background-color:#ffffff;">
            {{TicketListHtml}}
          </td>
        </tr>
        <tr>
          <td bgcolor="#f8f5ed" style="padding:18px 24px 20px;border-radius:0 0 14px 14px;background-color:#f8f5ed;">
            <p style="margin:0 0 6px;font-size:13px;line-height:20px;font-weight:bold;color:#26312f;">Cách sử dụng vé</p>
            <p style="margin:0;font-size:12px;line-height:19px;color:#59635f;">Mở mã QR của từng vé tại cổng soát vé. Mỗi mã chỉ dùng được một lần; vui lòng không chia sẻ mã trước khi vào cổng.</p>
          </td>
        </tr>
        <tr>
          <td align="center" style="padding:16px 12px 0;font-size:11px;line-height:17px;color:#7c8581;">Email vé điện tử · Vui lòng giữ lại để đối chiếu khi cần.</td>
        </tr>
      </table>
    </td>
  </tr>
</table>
""";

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
            NotificationTemplateConstants.AccountActivatedManually,
            ("Tài khoản đã được kích hoạt", "Chào {{Username}}, tài khoản gắn với email {{Email}} đã được kích hoạt và bạn có thể đăng nhập ngay.")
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
            ("Vé điện tử của bạn - {{EventName}}", "Đơn {{OrderCode}} cho {{EventName}} · {{ShowName}} đã thanh toán thành công. {{Quantity}} vé ({{TicketTypeSummary}}) · {{TotalAmount}} {{Currency}}.{{TicketListHtml}}")
        },
        {
            NotificationTemplateConstants.BookingCancelled,
            ("Thông báo hủy sự kiện - {{EventName}}", "Sự kiện {{EventName}} · {{ShowName}} đã bị hủy. {{Reason}}")
        },
        {
            NotificationTemplateConstants.BookingFailed,
            ("Booking không hoàn tất", "Đơn {{BookingCode}} của bạn cho {{EventName}} không hoàn tất. Lý do: {{Reason}}.")
        },
        {
            NotificationTemplateConstants.RefundRequested,
            ("Đã ghi nhận yêu cầu hoàn tiền - {{EventName}}", "Chúng tôi đã ghi nhận yêu cầu hoàn {{TotalAmount}} {{Currency}} cho đơn {{BookingCode}} ({{EventName}}). Lý do: {{Reason}}. Chúng tôi sẽ gửi cập nhật khi có kết quả từ cổng thanh toán.")
        },
        {
            NotificationTemplateConstants.RefundCompleted,
            ("Khoản hoàn tiền đã được xác nhận - {{EventName}}", "Khoản hoàn {{TotalAmount}} {{Currency}} cho đơn {{BookingCode}} ({{EventName}}) đã được cổng thanh toán xác nhận.")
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
