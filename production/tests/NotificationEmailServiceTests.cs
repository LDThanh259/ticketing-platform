using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Ticketing.Notification.Infrastructure.Email;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class NotificationEmailServiceTests
{
    [Fact]
    public async Task SandboxMode_AddsBrevoDropHeaderToPayload()
    {
        HttpRequestMessage? captured = null;
        string? capturedBody = null;
        using var client = new HttpClient(new RecordingHandler(request =>
        {
            captured = request;
            capturedBody = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
        }));
        var service = new EmailService(
            client,
            Options.Create(new EmailConfiguration
            {
                ApiKey = "test-key",
                FromEmail = "noreply@example.test",
                SandboxMode = true
            }),
            NullLogger<EmailService>.Instance);

        await service.SendEmailAsync("recipient@example.test", "Subject", "Body");

        Assert.NotNull(captured);
        using var json = JsonDocument.Parse(capturedBody!);
        Assert.Equal("drop", json.RootElement.GetProperty("headers").GetProperty("X-Sib-Sandbox").GetString());
    }

    private sealed class RecordingHandler(Action<HttpRequestMessage> capture) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            capture(request);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = JsonContent.Create(new { messageId = "sandbox" })
            });
        }
    }
}
