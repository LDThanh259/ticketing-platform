using System.Net;
using System.Text;
using Microsoft.Extensions.Options;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Notification.Infrastructure.Email;
using Xunit;

namespace Ticketing.Notification.Tests.Infrastructure;

public sealed class EmailServiceFailureClassificationTests
{
    [Fact]
    public async Task BrevoBadRequest_IsPermanentAndIncludesSanitizedProviderReason()
    {
        var service = Create(HttpStatusCode.BadRequest,
            "{\"code\":\"invalid_parameter\",\"message\":\"Invalid recipient alice@example.com; see https://brevo.example/error/123; api_key=private-value\"}");

        var error = await Assert.ThrowsAsync<OutboxPermanentException>(() =>
            service.SendEmailAsync("alice@example.com", "subject", "body"));

        Assert.Contains("invalid_parameter", error.Message);
        Assert.Contains("Invalid recipient [redacted-email]", error.Message);
        Assert.Contains("[redacted-url]", error.Message);
        Assert.Contains("api_key=[redacted]", error.Message);
        Assert.DoesNotContain("alice@example.com", error.Message);
        Assert.DoesNotContain("https://brevo.example", error.Message);
        Assert.DoesNotContain("private-value", error.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task TimeoutRateLimitAndServerErrors_RemainRetryable(HttpStatusCode status)
    {
        var service = Create(status, "{\"code\":\"temporary_failure\",\"message\":\"try again\"}");

        var error = await Assert.ThrowsAnyAsync<InvalidOperationException>(() =>
            service.SendEmailAsync("alice@example.com", "subject", "body"));

        Assert.IsNotType<OutboxPermanentException>(error);
    }

    private static EmailService Create(HttpStatusCode status, string responseBody)
    {
        var client = new HttpClient(new StubHandler(status, responseBody));
        return new EmailService(
            client,
            Options.Create(new EmailConfiguration { ApiKey = "test-key", FromEmail = "sender@example.com" }),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<EmailService>.Instance);
    }

    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
    }
}
