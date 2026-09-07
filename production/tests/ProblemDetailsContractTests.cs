using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Ticketing.Api;
using Ticketing.Api.Tests;
using Ticketing.Core.Resources;
using Xunit;

public class ProblemDetailsContractTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public ProblemDetailsContractTests(WebApplicationFactory<Program> factory)
    {
        System.Environment.SetEnvironmentVariable("ManualJsonFormatting", "true");
        _factory = factory.UseInMemoryIdentity();
    }

    [Fact]
    public async Task Unauthorized_Response_Uses_ProblemDetails_Contract()
    {
        var client = _factory.CreateClient();
        var response = await client.GetAsync("/api/org/testorg/resource");
        using var problem = await ProblemDetailsAssert.ReadAsync(response, HttpStatusCode.Unauthorized);
        Assert.Equal(BusinessErrorCodes.Unauthorized, problem.RootElement.GetProperty("code").GetInt32());
        AssertCorrelationHeader(response, problem);
    }

    [Fact]
    public async Task Forbidden_Response_Uses_ProblemDetails_Contract()
    {
        var client = _factory.CreateClient();
        var secret = await TestSessionFactory.CreateOidcSessionAsync(_factory);
        client.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={secret}");
        var response = await client.GetAsync("/api/org/testorg/resource");
        using var problem = await ProblemDetailsAssert.ReadAsync(response, HttpStatusCode.Forbidden);
        Assert.Equal(BusinessErrorCodes.Forbidden, problem.RootElement.GetProperty("code").GetInt32());
        AssertCorrelationHeader(response, problem);
    }

    [Fact]
    public async Task NotFound_Response_Uses_ProblemDetails_Contract()
    {
        var client = _factory.CreateClient();
        var response = await client.GetAsync("/api/does-not-exist");
        using var problem = await ProblemDetailsAssert.ReadAsync(response, HttpStatusCode.NotFound);
        Assert.Equal(BusinessErrorCodes.NotFound, problem.RootElement.GetProperty("code").GetInt32());
        AssertCorrelationHeader(response, problem);
    }

    [Fact]
    public async Task ValidationError_Response_Uses_ProblemDetails_Contract()
    {
        var client = _factory.CreateClient();
        var response = await client.GetAsync("/auth/login?returnUrl=https%3A%2F%2Fevil.example");
        using var problem = await ProblemDetailsAssert.ReadAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal(BusinessErrorCodes.ValidationError, problem.RootElement.GetProperty("code").GetInt32());
        AssertCorrelationHeader(response, problem);
    }

    private static void AssertCorrelationHeader(HttpResponseMessage response, JsonDocument problem)
    {
        var bodyId = problem.RootElement.GetProperty("correlationId").GetString();
        var headerId = response.Headers.TryGetValues("X-Correlation-ID", out var values) ? values.FirstOrDefault() : null;
        Assert.Equal(bodyId, headerId);
    }
}
