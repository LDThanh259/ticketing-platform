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
    public async Task SandboxMode_PreservesIdempotencyKeyWithBrevoDropHeader()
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

        await service.SendEmailAsync(
            "recipient@example.test", "Subject", "Body",
            idempotencyKey: "6ad5e6dd-84c4-4a4c-9a58-1795a0dd4825");

        Assert.NotNull(captured);
        using var json = JsonDocument.Parse(capturedBody!);
        var headers = json.RootElement.GetProperty("headers");
        Assert.Equal("drop", headers.GetProperty("X-Sib-Sandbox").GetString());
        Assert.Equal("6ad5e6dd-84c4-4a4c-9a58-1795a0dd4825",
            headers.GetProperty("idempotencyKey").GetString());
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
