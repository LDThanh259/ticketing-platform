namespace Ticketing.Notification.Application.Interfaces;

/// <summary>
/// Dịch vụ gửi SMS (hiện triển khai qua Telegram simulation).
/// </summary>
public interface ISmsService
{
    Task SendSmsAsync(string phoneNumber, string message);
}
