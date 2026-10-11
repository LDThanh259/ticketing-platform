using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using Ticketing.Notification.Application.Interfaces;
using Ticketing.Infrastructure.Outbox;

namespace Ticketing.Notification.Infrastructure.Email;

/// <summary>
/// Dịch vụ gửi Email qua Brevo API v3 (Transaction Email).
/// </summary>
public class EmailService : IEmailService
{
    private readonly HttpClient _httpClient;
    private readonly EmailConfiguration _config;
    private readonly ILogger<EmailService> _logger;
    private readonly EmailSendPacer _sendPacer;

    public EmailService(
        HttpClient httpClient,
        IOptions<EmailConfiguration> options,
        ILogger<EmailService> logger,
        EmailSendPacer? sendPacer = null)
    {
        _httpClient = httpClient;
        _config = options.Value;
        _logger = logger;
        _sendPacer = sendPacer ?? new EmailSendPacer(_config.MaxSendsPerSecond);
    }

    public async Task SendEmailAsync(
        string to, string subject, string body,
        List<EmailAttachment>? attachments = null,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Sending email to {To} via Brevo API v3", to);

        var apiKey = _config.ApiKey?.Trim();
        if (string.IsNullOrEmpty(apiKey) || apiKey.Contains("YOUR_BREVO_API_V3_KEY"))
        {
            _logger.LogError("Brevo API Key is missing or using placeholder in configuration.");
            throw new InvalidOperationException("Brevo API Key is not configured correctly.");
        }

        await _sendPacer.WaitAsync(cancellationToken);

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

        using var response = await _httpClient.SendAsync(request, cancellationToken);

        if (response.IsSuccessStatusCode)
        {
            _logger.LogInformation("Email sent successfully to {To} via Brevo API", to);
            return;
        }

        var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
        var safeDetail = SanitizeProviderError(responseBody);
        var error = $"Brevo API returned {(int)response.StatusCode}: {safeDetail}";
        _logger.LogError("Failed to send email via Brevo API. Status: {Status}; Detail: {Detail}",
            response.StatusCode, safeDetail);

        var statusCode = (int)response.StatusCode;
        if (statusCode is >= 400 and < 500 && statusCode is not (408 or 429))
            throw new OutboxPermanentException(error);

        throw new InvalidOperationException(error);
    }

    private static string SanitizeProviderError(string responseBody)
    {
        try
        {
            using var document = JsonDocument.Parse(responseBody);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return "provider returned a non-object error response";

            var code = ReadSafeString(document.RootElement, "code");
            var message = ReadSafeString(document.RootElement, "message");
            var detail = string.Join(": ", new[] { code, message }.Where(value => !string.IsNullOrWhiteSpace(value)));
            if (string.IsNullOrWhiteSpace(detail))
                return "provider returned no safe error details";

            detail = Regex.Replace(detail, @"[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}", "[redacted-email]",
                RegexOptions.IgnoreCase);
            detail = Regex.Replace(detail, @"https?://[^\s""'<>]+", "[redacted-url]",
                RegexOptions.IgnoreCase);
            detail = Regex.Replace(detail,
                @"(?i)\b(api[_ -]?key|access[_ -]?token|refresh[_ -]?token|token|secret|password|authorization)\b\s*[:=]\s*[^\s,;]+",
                "$1=[redacted]");
            detail = Regex.Replace(detail, @"\s+", " ").Trim();
            return detail.Length <= 500 ? detail : detail[..500];
        }
        catch (JsonException)
        {
            return "provider returned a non-JSON error response";
        }
    }

    private static string? ReadSafeString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}

/// <summary>Limits email request starts per process so cancellation bursts are paced.</summary>
public sealed class EmailSendPacer
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly TimeSpan _interval;
    private DateTimeOffset _nextSendAt;

    public EmailSendPacer(int maxSendsPerSecond)
    {
        if (maxSendsPerSecond is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(maxSendsPerSecond), "Email send rate must be between 1 and 100 per second.");
        _interval = TimeSpan.FromSeconds(1d / maxSendsPerSecond);
    }

    public async ValueTask WaitAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var now = DateTimeOffset.UtcNow;
            if (_nextSendAt > now)
                await Task.Delay(_nextSendAt - now, cancellationToken);

            _nextSendAt = (DateTimeOffset.UtcNow > _nextSendAt ? DateTimeOffset.UtcNow : _nextSendAt) + _interval;
        }
        finally
        {
            _gate.Release();
        }
    }
}
