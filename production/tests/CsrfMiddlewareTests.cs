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
        _factory = factory.UseInMemoryIdentity().WithWebHostBuilder(builder =>
            builder.UseSetting("Outbox:DemoEvents:Enabled", "true"));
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
        var session = await TestSessionFactory.CreateMfaOidcSessionAsync(_factory);
        using var request = CreateOutboxRequest("good-token", "good-token");
        request.Headers.Remove("Cookie");
        request.Headers.TryAddWithoutValidation(
            "Cookie", $"ticketing_session={session}; XSRF-TOKEN=good-token");
        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("queued", body);
    }

    [Fact]
    public async Task OutboxEndpoint_RejectsBusinessEventInjection()
    {
        var client = _factory.CreateClient();
        var session = await TestSessionFactory.CreateMfaOidcSessionAsync(_factory);
        using var request = CreateOutboxRequest("good-token", "good-token");
        request.Content = new StringContent(
            "{\"eventType\":\"payment.confirmed\"}", Encoding.UTF8, "application/json");
        request.Headers.Remove("Cookie");
        request.Headers.TryAddWithoutValidation(
            "Cookie", $"ticketing_session={session}; XSRF-TOKEN=good-token");

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task SafeRequest_IssuesXsrfCookieAtRootPath()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/v1/session");

        Assert.Contains(response.Headers.GetValues("Set-Cookie"), c =>
            c.StartsWith("XSRF-TOKEN=", StringComparison.OrdinalIgnoreCase)
            && c.Contains("path=/", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task AuthLogout_IsNotCsrfExempt()
    {
        var client = _factory.CreateClient();

        var response = await client.PostAsync("/auth/logout", null);

        using var problem = await ProblemDetailsAssert.ReadAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal(BusinessErrorCodes.ValidationError, problem.RootElement.GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task AuthCallback_RemainsProtocolExempt()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.GetAsync("/auth/callback?code=x&state=y");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task AccountMutation_Rejects_MissingCsrf()
    {
        var client = _factory.CreateClient();

        var response = await client.PostAsync(
            "/api/v1/account/register",
            new StringContent("{\"email\":\"a@example.com\",\"password\":\"P@ssw0rd!\",\"termsVersion\":\"terms\"}", Encoding.UTF8, "application/json"));

        using var problem = await ProblemDetailsAssert.ReadAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal(BusinessErrorCodes.ValidationError, problem.RootElement.GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task FormPost_Rejects_UntrustedReferer()
    {
        var client = _factory.CreateClient();
        using var request = CreateOutboxRequest("good-token", "good-token");
        request.Headers.TryAddWithoutValidation("Referer", "https://evil.example/form");
        request.Content = new FormUrlEncodedContent([new KeyValuePair<string, string>("eventType", "demo.csrf.test")]);

        var response = await client.SendAsync(request);

        using var problem = await ProblemDetailsAssert.ReadAsync(response, HttpStatusCode.Forbidden);
        Assert.Equal(BusinessErrorCodes.Forbidden, problem.RootElement.GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task CorsPreflight_IsHandledBeforeCsrf()
    {
        var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/v1/account/register");
        request.Headers.TryAddWithoutValidation("Origin", "http://localhost:5173");
        request.Headers.TryAddWithoutValidation("Access-Control-Request-Method", "POST");
        request.Headers.TryAddWithoutValidation("Access-Control-Request-Headers", "content-type,x-xsrf-token");

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.True(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    private static HttpRequestMessage CreateOutboxRequest(string? cookieToken, string? headerToken, string? origin = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/outbox/events")
        {
            Content = new StringContent("{\"eventType\":\"demo.csrf.test\"}", Encoding.UTF8, "application/json")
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
