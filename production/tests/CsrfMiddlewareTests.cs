using System.Net;
using System.Text;
using Microsoft.AspNetCore.Mvc.Testing;
using Ticketing.Api;
using Ticketing.Api.Tests;
using Ticketing.Core.Resources;
using Xunit;

public class CsrfMiddlewareTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public CsrfMiddlewareTests(WebApplicationFactory<Program> factory)
    {
        System.Environment.SetEnvironmentVariable("ManualJsonFormatting", "true");
        _factory = factory;
    }

    [Fact]
    public async Task StateChanging_Endpoint_Rejects_Missing_Csrf_Header()
    {
        var client = _factory.CreateClient();
        using var request = CreateOutboxRequest(null, null);
        var response = await client.SendAsync(request);
        using var problem = await ProblemDetailsAssert.ReadAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal(BusinessErrorCodes.ValidationError, problem.RootElement.GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task StateChanging_Endpoint_Rejects_Mismatched_Csrf_Token()
    {
        var client = _factory.CreateClient();
        using var request = CreateOutboxRequest("good-token", "bad-token");
        var response = await client.SendAsync(request);
        using var problem = await ProblemDetailsAssert.ReadAsync(response, HttpStatusCode.Forbidden);
        Assert.Equal(BusinessErrorCodes.CsrfInvalid, problem.RootElement.GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task StateChanging_Endpoint_Rejects_Cross_Origin_Request()
    {
        var client = _factory.CreateClient();
        using var request = CreateOutboxRequest("good-token", "good-token", "https://evil.example");
        var response = await client.SendAsync(request);
        using var problem = await ProblemDetailsAssert.ReadAsync(response, HttpStatusCode.Forbidden);
        Assert.Equal(BusinessErrorCodes.Forbidden, problem.RootElement.GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task StateChanging_Endpoint_Accepts_Matching_Csrf_Token()
    {
        var client = _factory.CreateClient();
        using var request = CreateOutboxRequest("good-token", "good-token");
        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("queued", body);
    }

    private static HttpRequestMessage CreateOutboxRequest(string? cookieToken, string? headerToken, string? origin = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/outbox/events")
        {
            Content = new StringContent("{\"eventType\":\"test.event\"}", Encoding.UTF8, "application/json")
        };
        if (cookieToken is not null)
        {
            request.Headers.TryAddWithoutValidation("Cookie", $"XSRF-TOKEN={cookieToken}");
        }
        if (headerToken is not null)
        {
            request.Headers.TryAddWithoutValidation("X-XSRF-TOKEN", headerToken);
        }
        if (origin is not null)
        {
            request.Headers.TryAddWithoutValidation("Origin", origin);
        }
        return request;
    }
}
