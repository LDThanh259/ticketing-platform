using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Ticketing.Api;
using Ticketing.Api.Tests;
using Ticketing.Identity.Infrastructure;
using Xunit;

public class OrgAuthorizationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public OrgAuthorizationTests(WebApplicationFactory<Program> factory)
    {
        // Enable manual JSON formatting in the test host to keep compatibility with TestServer's PipeWriter limitations
        System.Environment.SetEnvironmentVariable("ManualJsonFormatting", "true");
        _factory = factory.UseInMemoryIdentity();
    }

    [Fact]
    public async Task Unauthenticated_Request_Returns_401()
    {
        var client = _factory.CreateClient();
        var res = await client.GetAsync("/api/org/testorg/resource");
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task InvalidBearerToken_IsRejected_With_401()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "not-a-valid-jwt");
        var res = await client.GetAsync("/api/org/testorg/resource");
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Authenticated_But_NotMember_Returns_403()
    {
        var client = _factory.CreateClient();
        var secret = await TestSessionFactory.CreateOidcSessionAsync(_factory);
        client.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={secret}");
        var res = await client.GetAsync("/api/org/testorg/resource");
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Authenticated_NonMember_Hidden_Returns_404()
    {
        var client = _factory.CreateClient();
        var secret = await TestSessionFactory.CreateOidcSessionAsync(_factory);
        client.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={secret}");
        var res = await client.GetAsync("/api/org/testorg/resource-hidden");
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task Member_Can_Access_Resource_Returns_200()
    {
        var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                // Replace IOrgAuthorizationService with one that returns true
                services.AddSingleton<IOrgAuthorizationService>(new TestOrgAuth());
            });
        });

        var client = factory.CreateClient();
        var secret = await TestSessionFactory.CreateOidcSessionAsync(factory);
        client.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={secret}");
        var res = await client.GetAsync("/api/org/testorg/resource");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    [Fact]
    public async Task Member_Can_Access_Resource_Returns_200_WithRealMembership()
    {
        var factory = _factory.UseInMemoryIdentity();
        var memberId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var orgId = Guid.NewGuid();
        var store = factory.Services.GetRequiredService<InMemoryRbacStore>();
        store.AddOrgMember(orgId, memberId, "active");

        var client = factory.CreateClient();
        var secret = await TestSessionFactory.CreateOidcSessionAsync(factory, memberId);
        client.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={secret}");
        var res = await client.GetAsync($"/api/org/{orgId}/resource");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    [Fact]
    public async Task LeftMember_Returns_403_WithRealMembership()
    {
        var factory = _factory.UseInMemoryIdentity();
        var memberId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var orgId = Guid.NewGuid();
        var store = factory.Services.GetRequiredService<InMemoryRbacStore>();
        store.AddOrgMember(orgId, memberId, "left");

        var client = factory.CreateClient();
        var secret = await TestSessionFactory.CreateOidcSessionAsync(factory, memberId);
        client.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={secret}");
        var res = await client.GetAsync($"/api/org/{orgId}/resource");
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    private sealed class TestOrgAuth : IOrgAuthorizationService
    {
        public Task<bool> IsMemberAsync(string userId, string organizationId) => Task.FromResult(true);

        public Task<bool> IsActiveMemberAsync(Guid userId, Guid orgId, CancellationToken cancellationToken = default) => Task.FromResult(true);
    }
}
