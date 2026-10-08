using System.Net.Http.Json;
using Microsoft.Extensions.Options;
using Ticketing.Notification.Application.Interfaces;

namespace Ticketing.Notification.Infrastructure.Email;

/// <summary>
/// Dịch vụ gửi Email qua Brevo API v3 (Transaction Email).
/// </summary>
public class EmailService : IEmailService
{
    private readonly HttpClient _httpClient;
    private readonly EmailConfiguration _config;
    private readonly ILogger<EmailService> _logger;

    public EmailService(
        HttpClient httpClient,
        IOptions<EmailConfiguration> options,
        ILogger<EmailService> logger)
    {
        _httpClient = httpClient;
        _config = options.Value;
        _logger = logger;
    }

    public async Task SendEmailAsync(
        string to, string subject, string body,
        List<EmailAttachment>? attachments = null,
        string? idempotencyKey = null)
    {
        _logger.LogInformation("Sending email to {To} via Brevo API v3", to);

        var apiKey = _config.ApiKey?.Trim();
        if (string.IsNullOrEmpty(apiKey) || apiKey.Contains("YOUR_BREVO_API_V3_KEY"))
        {
            _logger.LogError("Brevo API Key is missing or using placeholder in configuration.");
            throw new InvalidOperationException("Brevo API Key is not configured correctly.");
        }

        var payload = new Dictionary<string, object>
        {
            ["sender"] = new { name = _config.FromName ?? _config.FromEmail, email = _config.FromEmail },
            ["to"] = new[] { new { email = to } },
            ["subject"] = subject,
            ["htmlContent"] = body
        };

        var headers = new Dictionary<string, string>();
        if (_config.SandboxMode)
        {
            headers["X-Sib-Sandbox"] = "drop";
        }
        if (!string.IsNullOrWhiteSpace(idempotencyKey))
            headers["idempotencyKey"] = idempotencyKey;
        if (headers.Count > 0)
            payload["headers"] = headers;

        // Brevo báo lỗi nếu gửi mảng attachment rỗng — chỉ thêm khi thực sự có file.
        if (attachments is { Count: > 0 })
        {
            payload["attachment"] = attachments.Select(a => new
            {
                content = Convert.ToBase64String(a.Content),
                name = a.FileName
            }).ToList();
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.brevo.com/v3/smtp/email");
        request.Headers.Add("api-key", apiKey);
        request.Content = JsonContent.Create(payload);

        var response = await _httpClient.SendAsync(request);

        if (response.IsSuccessStatusCode)
        {
            _logger.LogInformation("Email sent successfully to {To} via Brevo API", to);
            return;
        }

        _logger.LogError("Failed to send email via Brevo API. Status: {Status}", response.StatusCode);
        throw new InvalidOperationException($"Brevo API returned {(int)response.StatusCode}.");
    }
}
