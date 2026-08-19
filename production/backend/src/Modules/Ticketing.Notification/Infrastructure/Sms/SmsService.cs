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
        _logger.LogInformation(
            "Simulating SMS to {PhoneNumber} via Telegram: {Message}",
            phoneNumber, message);

        if (string.IsNullOrEmpty(_config.BotToken) || string.IsNullOrEmpty(_config.ChatId))
        {
            _logger.LogWarning(
                "Telegram BotToken or ChatId is not configured. Falling back to log-only simulation.");
            return;
        }

        try
        {
            var telegramMessage = $"[SMS Simulation to {phoneNumber}]\n{message}";
            var url = $"https://api.telegram.org/bot{_config.BotToken}/sendMessage" +
                      $"?chat_id={_config.ChatId}&text={Uri.EscapeDataString(telegramMessage)}";

            var response = await _httpClient.GetAsync(url);

            if (response.IsSuccessStatusCode)
            {
                _logger.LogInformation(
                    "Telegram message sent successfully for SMS simulation to {PhoneNumber}",
                    phoneNumber);
            }
            else
            {
                var errorContent = await response.Content.ReadAsStringAsync();
                _logger.LogError(
                    "Failed to send Telegram message. Status: {Status}, Error: {Error}",
                    response.StatusCode, errorContent);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Error occurred while sending SMS simulation to Telegram for {PhoneNumber}",
                phoneNumber);
        }
    }
}
