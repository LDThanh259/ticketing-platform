using Microsoft.Extensions.Options;
using Ticketing.Notification.Application.Interfaces;

namespace Ticketing.Notification.Infrastructure.Sms;

/// <summary>
/// Triển khai gửi SMS qua Telegram (simulation) — không cần provider SMS thật.
/// Khi thiếu cấu hình BotToken/ChatId sẽ chỉ log, không fail.
/// </summary>
public class SmsService : ISmsService
{
    private readonly HttpClient _httpClient;
    private readonly TelegramConfiguration _config;
    private readonly ILogger<SmsService> _logger;

    public SmsService(
        HttpClient httpClient,
        IOptions<TelegramConfiguration> options,
        ILogger<SmsService> logger)
    {
        _httpClient = httpClient;
        _config = options.Value;
        _logger = logger;
    }

    public async Task SendSmsAsync(string phoneNumber, string message)
    {
        // Số điện thoại và nội dung tin nhắn là dữ liệu cá nhân. Log chỉ giữ số đã che và
        // độ dài nội dung: log hệ thống thường lưu lâu hơn và truy cập rộng hơn hệ thống
        // gửi tin, ghi cả hai vào đây là rò rỉ không cần thiết.
        var maskedPhone = MaskPhone(phoneNumber);
        _logger.LogInformation(
            "Simulating SMS to {PhoneNumber} via Telegram ({MessageLength} chars).",
            maskedPhone, message?.Length ?? 0);

        if (string.IsNullOrEmpty(_config.BotToken) || string.IsNullOrEmpty(_config.ChatId))
        {
            _logger.LogWarning(
                "Telegram BotToken or ChatId is not configured. Falling back to log-only simulation.");
            return;
        }

        try
        {
            // Số che vẫn được đưa vào nội dung gửi để người trực đêm đối soát được, nhưng
            // nội dung tin nhắn gốc thì không — đó là dữ liệu người dùng, không phải log vận hành.
            var telegramMessage = $"[SMS Simulation to {maskedPhone}]\nLength: {message?.Length ?? 0} chars";
            var url = $"https://api.telegram.org/bot{_config.BotToken}/sendMessage" +
                      $"?chat_id={_config.ChatId}&text={Uri.EscapeDataString(telegramMessage)}";

            using var response = await _httpClient.GetAsync(url);
            response.EnsureSuccessStatusCode();
            _logger.LogInformation(
                "Telegram message sent successfully for SMS simulation to {PhoneNumber}",
                maskedPhone);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Error occurred while sending SMS simulation to Telegram for {PhoneNumber}",
                maskedPhone);
            throw;
        }
    }

    /// <summary>Che giữa số điện thoại, giữ lại 3 số đầu và 2 số cuối để vẫn nhận diện được.</summary>
    private static string MaskPhone(string? phoneNumber)
    {
        if (string.IsNullOrWhiteSpace(phoneNumber))
        {
            return "unknown";
        }

        var digits = phoneNumber.Trim();
        return digits.Length <= 5 ? "*****" : $"{digits[..3]}****{digits[^2..]}";
    }
}
