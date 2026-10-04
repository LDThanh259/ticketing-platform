using Microsoft.EntityFrameworkCore;
using Ticketing.Core.Resources;
using Ticketing.Notification.Domain.Constants;
using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Infrastructure.Persistence;

/// <summary>
/// Seed các template mặc định cho module.
/// Template code dùng hằng số từ <see cref="NotificationTemplateConstants"/>
/// để tránh mismatch giữa seeder và code (ví dụ IDENTITY_FORGOT_PASSWORD).
/// </summary>
public class NotificationDataSeeder
{
    private readonly NotificationDbContext _context;
    private readonly ILogger<NotificationDataSeeder> _logger;

    public NotificationDataSeeder(NotificationDbContext context, ILogger<NotificationDataSeeder> logger)
    {
        _context = context;
        _logger = logger;
    }

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            if (!await _context.Database.CanConnectAsync(cancellationToken))
            {
                _logger.LogWarning("Notification database is not reachable; skipping template seeding.");
                return;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Notification database is not reachable; skipping template seeding.");
            return;
        }

        await SeedIdentityRegistrationAsync(cancellationToken);
        await SeedIdentityForgotPasswordAsync(cancellationToken);
        await SeedChangePasswordSuccessAsync(cancellationToken);
        await SeedPaymentCompletedAsync(cancellationToken);
        await SeedPaymentFailedAsync(cancellationToken);
        await SeedEventDefaultTemplatesAsync(cancellationToken);

        await _context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Template MẶC ĐỊNH của admin cho thông báo sự kiện (scope EventDefault, không gắn event).
    /// Đây là tầng fallback khi ban tổ chức chưa cấu hình riêng cho event của họ — nên chỉ
    /// seed cho key THÔNG BÁO SỰ KIỆN; template thông báo hệ thống vẫn seed ở scope System.
    ///
    /// <para>Nội dung lấy từ <see cref="NotificationFallbackDefaults"/> để nội dung seed và
    /// nội dung fallback không trôi lệch nhau.</para>
    /// </summary>
    private async Task SeedEventDefaultTemplatesAsync(CancellationToken cancellationToken)
    {
        var eventKeys = NotificationKeyCatalog.All
            .Where(d => d.Group == NotificationKeyGroup.Event)
            .ToList();

        var existing = await _context.NotificationTemplates
            .Where(t => t.Scope == NotificationTemplateScope.EventDefault)
            .Select(t => t.Code)
            .ToListAsync(cancellationToken);

        foreach (var definition in eventKeys.Where(d => !existing.Contains(d.Key)))
        {
            var fallback = NotificationFallbackDefaults.GetFallbackDefinition(definition.Key);
            var (title, content) = fallback ?? (definition.DisplayName, definition.DisplayName);

            var template = NotificationTemplate.Create(
                definition.Key,
                definition.DisplayName,
                NotificationTemplateScope.EventDefault,
                eventId: null);

            template.AddVersion(
                pushTitle: title,
                pushContent: content,
                pushImageUrl: string.Empty,
                emailSubject: title,
                emailHtmlContent: $"<div>{content}</div>",
                emailInlineImageUrl: string.Empty,
                smsTextContent: content,
                variables: [.. definition.Variables],
                language: "vi");

            // Push + email bật sẵn; SMS tắt vì nội dung dài và có biến (xem cấu hình kênh
            // trong màn Cấu hình thông báo nếu muốn đổi).
            template.UpdateChannelConfig(push: true, email: true, sms: false);
            _context.NotificationTemplates.Add(template);

            _logger.LogInformation("Seeded event-default notification template {Key}.", definition.Key);
        }
    }

    private async Task SeedIdentityRegistrationAsync(CancellationToken cancellationToken)
    {
        if (await _context.NotificationTemplates.AnyAsync(t => t.Code == NotificationTemplateConstants.IdentityRegistration, cancellationToken))
        {
            return;
        }

        var template = NotificationTemplate.Create(NotificationTemplateConstants.IdentityRegistration, "Xác thực người dùng (Đăng ký)");
        template.AddVersion(
            pushTitle: "Chào mừng đến với RentUp!",
            pushContent: "Vui lòng xác thực tài khoản của bạn.",
            pushImageUrl: string.Empty,
            emailSubject: "Xác thực tài khoản - RentUp",
            emailHtmlContent: @"
                <div style='font-family: Arial, sans-serif; max-width: 600px; margin: auto; padding: 20px; border: 1px solid #eee; border-radius: 10px;'>
                    <h2 style='color: #2D3E50;'>Chào mừng đến với RentUp, {{Username}}!</h2>
                    <p>Cảm ơn bạn đã đăng ký. Mã xác nhận (OTP) của bạn là:</p>
                    <div style='background-color: #f9f9f9; padding: 15px; text-align: center;'>
                        <span style='font-size: 24px; font-weight: bold; color: #4A90E2;'>{{Otp}}</span>
                    </div>
                    <p>Mã này có hiệu lực trong 15 phút.</p>
                </div>",
            emailInlineImageUrl: string.Empty,
            smsTextContent: "Ma OTP xac thuc tai khoan RentUp cua ban la: {{Otp}}",
            variables: new List<string> { "Username", "Otp" },
            language: "vi");

        template.UpdateChannelConfig(push: false, email: true, sms: true);
        _context.NotificationTemplates.Add(template);
    }

    private async Task SeedIdentityForgotPasswordAsync(CancellationToken cancellationToken)
    {
        if (await _context.NotificationTemplates.AnyAsync(t => t.Code == NotificationTemplateConstants.IdentityForgotPassword, cancellationToken))
        {
            return;
        }

        var template = NotificationTemplate.Create(NotificationTemplateConstants.IdentityForgotPassword, "Quên mật khẩu");
        template.AddVersion(
            pushTitle: "Lấy lại mật khẩu",
            pushContent: "Mã xác thực của bạn là {{Otp}}.",
            pushImageUrl: string.Empty,
            emailSubject: "Lấy lại mật khẩu - RentUp",
            emailHtmlContent: @"
                <div style='font-family: Arial, sans-serif; max-width: 600px; margin: auto; padding: 20px; border: 1px solid #eee; border-radius: 10px;'>
                    <h2 style='color: #2D3E50;'>Xin chào {{Username}}!</h2>
                    <p>Bạn đã yêu cầu lấy lại mật khẩu. Mã xác thực (OTP) của bạn là:</p>
                    <div style='background-color: #f9f9f9; padding: 15px; text-align: center;'>
                        <span style='font-size: 24px; font-weight: bold; color: #4A90E2;'>{{Otp}}</span>
                    </div>
                    <p>Mã này có hiệu lực trong 5 phút. Nếu bạn không yêu cầu, vui lòng bỏ qua email này.</p>
                </div>",
            emailInlineImageUrl: string.Empty,
            smsTextContent: "Ma OTP lay lai mat khau RentUp cua ban la: {{Otp}}",
            variables: new List<string> { "Username", "Otp" },
            language: "vi");

        template.UpdateChannelConfig(push: false, email: true, sms: true);
        _context.NotificationTemplates.Add(template);
    }

    private async Task SeedChangePasswordSuccessAsync(CancellationToken cancellationToken)
    {
        if (await _context.NotificationTemplates.AnyAsync(t => t.Code == NotificationTemplateConstants.ChangePasswordSuccess, cancellationToken))
        {
            return;
        }

        var template = NotificationTemplate.Create(NotificationTemplateConstants.ChangePasswordSuccess, "Đổi mật khẩu thành công");
        template.AddVersion(
            pushTitle: "Đổi mật khẩu thành công",
            pushContent: "Mật khẩu của bạn đã được thay đổi. Nếu không phải bạn, vui lòng liên hệ hỗ trợ ngay.",
            pushImageUrl: string.Empty,
            emailSubject: "Đổi mật khẩu thành công - RentUp",
            emailHtmlContent: @"
                <div style='font-family: Arial, sans-serif; max-width: 600px; margin: auto; padding: 20px; border: 1px solid #eee; border-radius: 10px;'>
                    <h2 style='color: #2D3E50;'>Xin chào {{Username}}!</h2>
                    <p>Mật khẩu tài khoản của bạn đã được thay đổi thành công vào lúc {{Time}}.</p>
                    <p>Nếu bạn KHÔNG thực hiện thao tác này, vui lòng liên hệ với bộ phận hỗ trợ khách hàng NGAY LẬP TỨC.</p>
                </div>",
            emailInlineImageUrl: string.Empty,
            smsTextContent: "Mat khau tai khoan RentUp cua ban da duoc thay doi. Neu khong phai ban, vui long bao cao ngay.",
            variables: new List<string> { "Username", "Time" },
            language: "vi");

        template.UpdateChannelConfig(push: true, email: true, sms: true);
        _context.NotificationTemplates.Add(template);
    }

    private async Task SeedPaymentCompletedAsync(CancellationToken cancellationToken)
    {
        if (await _context.NotificationTemplates.AnyAsync(t => t.Code == NotificationTemplateConstants.PaymentCompleted, cancellationToken))
        {
            return;
        }

        var template = NotificationTemplate.Create(NotificationTemplateConstants.PaymentCompleted, "Thanh toán thành công");
        template.AddVersion(
            pushTitle: "Thanh toán thành công!",
            pushContent: "Giao dịch {{TransactionId}} của bạn đã hoàn tất thành công. Số tiền: {{Amount}} VND.",
            pushImageUrl: string.Empty,
            emailSubject: "Thanh toán thành công - RentUp",
            emailHtmlContent: @"
                <div style='font-family: Arial, sans-serif; max-width: 600px; margin: auto; padding: 20px; border: 1px solid #eee; border-radius: 10px;'>
                    <h2 style='color: #2D3E50;'>Chào {{Username}},</h2>
                    <p>Thông báo thanh toán cho giao dịch <b>{{TransactionId}}</b> đã thành công.</p>
                    <p>Số tiền: <b>{{Amount}} VND</b></p>
                    <p>Dịch vụ: <b>{{PackageName}}</b></p>
                    <p>Cảm ơn bạn đã sử dụng dịch vụ của RentUp!</p>
                </div>",
            emailInlineImageUrl: string.Empty,
            smsTextContent: "Giao dich {{TransactionId}} thanh cong. So tien: {{Amount}} VND. Cam on ban!",
            variables: new List<string> { "Username", "TransactionId", "Amount", "PackageName" },
            language: "vi");

        template.UpdateChannelConfig(push: true, email: true, sms: false);
        _context.NotificationTemplates.Add(template);
    }

    private async Task SeedPaymentFailedAsync(CancellationToken cancellationToken)
    {
        if (await _context.NotificationTemplates.AnyAsync(t => t.Code == NotificationTemplateConstants.PaymentFailed, cancellationToken))
        {
            return;
        }

        var template = NotificationTemplate.Create(NotificationTemplateConstants.PaymentFailed, "Thanh toán thất bại");
        template.AddVersion(
            pushTitle: "Thanh toán không thành công",
            pushContent: "Rất tiếc, giao dịch {{TransactionId}} của bạn đã gặp lỗi. Vui lòng thử lại.",
            pushImageUrl: string.Empty,
            emailSubject: "Thanh toán không thành công - RentUp",
            emailHtmlContent: @"
                <div style='font-family: Arial, sans-serif; max-width: 600px; margin: auto; padding: 20px; border: 1px solid #eee; border-radius: 10px;'>
                    <h2 style='color: #D0021B;'>Thanh toán không thành công</h2>
                    <p>Chào {{Username}}, giao dịch <b>{{TransactionId}}</b> của bạn đã thất bại.</p>
                    <p>Lý do: Cổng thanh toán từ chối hoặc có lỗi xảy ra trong quá trình xử lý.</p>
                    <p>Vui lòng kiểm tra lại phương thức thanh toán hoặc liên hệ hỗ trợ.</p>
                </div>",
            emailInlineImageUrl: string.Empty,
            smsTextContent: "Giao dich {{TransactionId}} tai RentUp khong thanh cong. Vui long thu lai.",
            variables: new List<string> { "Username", "TransactionId" },
            language: "vi");

        template.UpdateChannelConfig(push: true, email: true, sms: false);
        _context.NotificationTemplates.Add(template);
    }
}
