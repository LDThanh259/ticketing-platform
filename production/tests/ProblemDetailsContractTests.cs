using System.Net;
using System.Text.Json;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

public class ProblemDetailsContractTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public ProblemDetailsContractTests(WebApplicationFactory<Program> factory)
    {
        System.Environment.SetEnvironmentVariable("ManualJsonFormatting", "true");
        _factory = factory;
    }

    [Fact]
    public async Task Unauthorized_Response_Uses_ProblemDetails_Contract()
    {
        var client = _factory.CreateClient();
        var response = await client.GetAsync("/api/me");
        using var problem = await ProblemDetailsAssert.ReadAsync(response, HttpStatusCode.Unauthorized);
        Assert.Equal("unauthorized", problem.RootElement.GetProperty("code").GetString());
        AssertCorrelationHeader(response, problem);
    }

    [Fact]
    public async Task Forbidden_Response_Uses_ProblemDetails_Contract()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "token");
        var response = await client.GetAsync("/api/organizer/ping");
        using var problem = await ProblemDetailsAssert.ReadAsync(response, HttpStatusCode.Forbidden);
        Assert.Equal("forbidden", problem.RootElement.GetProperty("code").GetString());
        AssertCorrelationHeader(response, problem);
    }

    [Fact]
    public async Task NotFound_Response_Uses_ProblemDetails_Contract()
    {
        var client = _factory.CreateClient();
        var response = await client.GetAsync("/api/does-not-exist");
        using var problem = await ProblemDetailsAssert.ReadAsync(response, HttpStatusCode.NotFound);
        Assert.Equal("not_found", problem.RootElement.GetProperty("code").GetString());
        AssertCorrelationHeader(response, problem);
    }

    [Fact]
    public async Task ValidationError_Response_Uses_ProblemDetails_Contract()
    {
        var client = _factory.CreateClient();
        var response = await client.GetAsync("/auth/login?returnUrl=https%3A%2F%2Fevil.example");
        using var problem = await ProblemDetailsAssert.ReadAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal("validation_error", problem.RootElement.GetProperty("code").GetString());
        AssertCorrelationHeader(response, problem);
    }

    private static void AssertCorrelationHeader(HttpResponseMessage response, JsonDocument problem)
    {
        var bodyId = problem.RootElement.GetProperty("correlationId").GetString();
        var headerId = response.Headers.TryGetValues("X-Correlation-ID", out var values) ? values.FirstOrDefault() : null;
        Assert.Equal(bodyId, headerId);
    }
}
