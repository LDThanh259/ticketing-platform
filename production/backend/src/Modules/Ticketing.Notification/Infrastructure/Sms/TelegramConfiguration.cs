namespace Ticketing.Notification.Infrastructure.Sms;

/// <summary>
/// Cấu hình Telegram dùng để mô phỏng SMS. Section: Notification:Telegram.
/// </summary>
public class TelegramConfiguration
{
    public string BotToken { get; set; } = string.Empty;
    public string ChatId { get; set; } = string.Empty;
}
