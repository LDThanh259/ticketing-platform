using System.Net;
using System.Net.Http.Headers;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Ticketing.Api.Services;

public class OrgAuthorizationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public OrgAuthorizationTests(WebApplicationFactory<Program> factory)
    {
        // Enable manual JSON formatting in the test host to keep compatibility with TestServer's PipeWriter limitations
        System.Environment.SetEnvironmentVariable("ManualJsonFormatting", "true");
        _factory = factory;
    }

    [Fact]
    public async Task Unauthenticated_Request_Returns_401()
    {
        var client = _factory.CreateClient();
        var res = await client.GetAsync("/api/org/testorg/resource");
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Authenticated_But_NotMember_Returns_403()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "token");
        var res = await client.GetAsync("/api/org/testorg/resource");
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Authenticated_NonMember_Hidden_Returns_404()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "token");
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
                // Replace OrgAuthorizationService with one that returns true
                services.AddSingleton<Ticketing.Api.Services.IOrgAuthorizationService>(new TestOrgAuth());
            });
        });

        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "token");
        var res = await client.GetAsync("/api/org/testorg/resource");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    private class TestOrgAuth : Ticketing.Api.Services.IOrgAuthorizationService
    {
        public Task<bool> IsMemberAsync(string userId, string organizationId) => Task.FromResult(true);
    }
}
