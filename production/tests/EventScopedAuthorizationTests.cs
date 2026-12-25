using Ticketing.Media.Application.Abstractions;
using Microsoft.AspNetCore.TestHost;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Ticketing.Api;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Core.Contracts.EventAccess;
using Ticketing.Core.Resources;
using Ticketing.Identity.Application;
using Ticketing.Identity.Infrastructure;
using Xunit;

namespace Ticketing.Api.Tests;

/// <summary>Phase 1.4: API sự kiện kiểm quyền theo sự kiện thay cho OrganizerId khi flag bật.</summary>
public sealed class EventScopedAuthorizationTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly Guid OwnerId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Fact]
    public async Task AssignedManager_EditsAssignedEvent_ButNotPayoutOrOtherEvents()
    {
        var app = Enabled(acceptAnyMedia: true);
        var organizationId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        await GrantOrganizationAsync(app, OwnerId, organizationId, EventPermissionMatrix.OrganizationEventStaffManagePermission);
        AddMember(app, organizationId, staffId);
        var eventId = await SeedEventAsync(app, organizationId, bankName: "Bank A");
        var other = await SeedEventAsync(app, organizationId);
        var owner = await SessionAsync(app, OwnerId, organizationId);
        Assert.Equal(HttpStatusCode.Created, (await owner.PostAsJsonAsync(
            $"/api/catalog/events/{eventId}/members", new { userId = staffId, roles = new[] { EventRoleCodes.Manager } })).StatusCode);

        var staff = await SessionAsync(app, staffId, organizationId);
        var detail = await Data(await staff.GetAsync($"/api/catalog/events/mine/{eventId}"));
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("bankName").ValueKind);

        var mine = await Data(await staff.GetAsync("/api/catalog/events/mine?page=1&pageSize=20"));
        Assert.Equal([eventId], mine.GetProperty("items").EnumerateArray().Select(e => e.GetProperty("id").GetGuid()));

        var start = detail.GetProperty("startAt").GetDateTime().AddHours(6);
        var show = await staff.PostAsJsonAsync($"/api/catalog/events/{eventId}/shows", new { startAt = start, endAt = start.AddHours(2) });
        Assert.True(show.IsSuccessStatusCode, await show.Content.ReadAsStringAsync());
        Assert.False((await staff.PostAsJsonAsync($"/api/catalog/events/{other}/shows",
            new { startAt = start, endAt = start.AddHours(2) })).IsSuccessStatusCode);
        var update = Update(detail, "Đã đổi bởi quản lý");

        // PUT sự kiện thành công nhưng không đụng tài khoản nhận tiền, và phản hồi không lộ nó.
        var updated = await Data(await staff.PutAsJsonAsync($"/api/catalog/events/{eventId}", update));
        Assert.Equal("Đã đổi bởi quản lý", updated.GetProperty("title").GetString());
        AssertPayoutHidden(updated);
        var payoutChange = Update(detail, "Đổi tài khoản", bankName: "Bank B");
        AssertPayoutHidden(await Data(await staff.PutAsJsonAsync($"/api/catalog/events/{eventId}", payoutChange)));
        await AssertBankAsync(app, eventId, "Bank A");
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PutAsJsonAsync(
            $"/api/catalog/events/{eventId}/payout", new { bankName = "Bank B" })).StatusCode);
        await AssertBankAsync(app, eventId, "Bank A");

        Assert.False((await staff.GetAsync($"/api/catalog/events/mine/{other}")).IsSuccessStatusCode);
        Assert.False((await staff.PutAsJsonAsync($"/api/catalog/events/{other}", update)).IsSuccessStatusCode);
        Assert.False((await staff.PostAsync($"/api/catalog/events/{eventId}/submit", null)).IsSuccessStatusCode);
    }

    [Fact]
    public async Task OrganizationManager_PutKeepsPayout_WhilePayoutEndpointChangesIt()
    {
        var app = Enabled(acceptAnyMedia: true);
        var organizationId = Guid.NewGuid();
        await GrantOrganizationAsync(app, OwnerId, organizationId, EventPermissionMatrix.OrganizationEventsManagePermission);
        var eventId = await SeedEventAsync(app, organizationId, bankName: "Bank A");
        var owner = await SessionAsync(app, OwnerId, organizationId);
        var detail = await Data(await owner.GetAsync($"/api/catalog/events/mine/{eventId}"));

        // Form cũ mang tài khoản cũ hoặc bỏ trống: PUT không ghi đè tài khoản vừa sửa qua /payout.
        await Data(await owner.PutAsJsonAsync($"/api/catalog/events/{eventId}/payout", new { bankName = "Bank B" }));
        var updated = await Data(await owner.PutAsJsonAsync($"/api/catalog/events/{eventId}", Update(detail, "Sửa", bankName: "Bank A")));
        Assert.Equal("Bank B", updated.GetProperty("bankName").GetString());
        await Data(await owner.PutAsJsonAsync($"/api/catalog/events/{eventId}", Update(detail, "Sửa lần nữa")));
        await AssertBankAsync(app, eventId, "Bank B");
    }

    [Fact]
    public async Task OrganizationManager_UpdatesPayout_OnEventTheyDidNotCreate()
    {
        var app = Enabled();
        var organizationId = Guid.NewGuid();
        await GrantOrganizationAsync(app, OwnerId, organizationId, EventPermissionMatrix.OrganizationEventsManagePermission);
        var eventId = await SeedEventAsync(app, organizationId, bankName: "Bank A");
        var owner = await SessionAsync(app, OwnerId, organizationId);

        var detail = await Data(await owner.GetAsync($"/api/catalog/events/mine/{eventId}"));
        Assert.Equal("Bank A", detail.GetProperty("bankName").GetString());

        var updated = await Data(await owner.PutAsJsonAsync($"/api/catalog/events/{eventId}/payout",
            new { bankName = " Bank B ", bankAccountNumber = "0123", bankAccountHolder = "BTC", bankBranch = (string?)null }));
        Assert.Equal("Bank B", updated.GetProperty("bankName").GetString());
        await AssertBankAsync(app, eventId, "Bank B");

        await AssertProblemAsync(await owner.PutAsJsonAsync($"/api/catalog/events/{eventId}/payout",
            new { bankAccountNumber = new string('9', 101) }), HttpStatusCode.BadRequest, BusinessErrorCodes.ValidationError);
    }

    [Fact]
    public async Task FlagOff_KeepsCreatorOnlyRule()
    {
        var app = factory.UseInMemoryIdentity();
        var organizationId = Guid.NewGuid();
        await GrantOrganizationAsync(app, OwnerId, organizationId,
            EventPermissionMatrix.OrganizationEventsManagePermission, "catalog.events.read.own", "catalog.events.update");
        var eventId = await SeedEventAsync(app, organizationId);
        var owner = await SessionAsync(app, OwnerId, organizationId);

        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync($"/api/catalog/events/mine/{eventId}")).StatusCode);
        var mine = await Data(await owner.GetAsync("/api/catalog/events/mine?page=1&pageSize=20"));
        Assert.Empty(mine.GetProperty("items").EnumerateArray());
        Assert.False((await owner.PutAsJsonAsync($"/api/catalog/events/{eventId}/payout", new { bankName = "X" })).IsSuccessStatusCode);
    }

    private static object Update(JsonElement detail, string title, string? bankName = null) => new
    {
        title,
        description = detail.GetProperty("description").GetString(),
        mode = detail.GetProperty("mode").GetInt32(),
        startAt = detail.GetProperty("startAt").GetDateTime(),
        endAt = detail.GetProperty("endAt").GetDateTime(),
        bannerMediaId = BannerId,
        bankName
    };

    private static readonly Guid BannerId = Guid.NewGuid();

    private static void AssertPayoutHidden(JsonElement dto)
    {
        foreach (var field in new[] { "bankName", "bankAccountNumber", "bankAccountHolder", "bankBranch" })
            Assert.Equal(JsonValueKind.Null, dto.GetProperty(field).ValueKind);
    }

    private static async Task AssertBankAsync(WebApplicationFactory<Program> app, Guid eventId, string expected)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        Assert.Equal(expected, (await db.Events.AsNoTracking().SingleAsync(e => e.Id == eventId)).BankName);
    }

    private WebApplicationFactory<Program> Enabled(bool acceptAnyMedia = false) =>
        factory.UseInMemoryIdentity().WithWebHostBuilder(b =>
        {
            b.UseSetting("Features:EventMembershipV1", "true");
            if (acceptAnyMedia)
                b.ConfigureTestServices(services => services.AddScoped<IMediaReader, AcceptAnyMediaReader>());
        });

    /// <summary>Banner luôn hợp lệ: test này xét quyền sự kiện, không xét luồng media.</summary>
    private sealed class AcceptAnyMediaReader : IMediaReader
    {
        public Task<bool> ExistsAsync(Guid mediaId, string ownerModule, Guid actorId, Guid organizationId, Guid? ownerEntityId,
            CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<bool> ExistsImageAsync(Guid mediaId, string ownerModule, Guid actorId, Guid organizationId, Guid? ownerEntityId,
            CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task AttachOwnerAsync(Guid mediaId, string ownerModule, Guid ownerEntityId, Guid actorId, Guid organizationId,
            CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task MarkPublicMapImageAsync(Guid mediaId, Guid mapVersionId, Guid venueId, Guid actorId, Guid organizationId,
            CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private static async Task<JsonElement> Data(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {body}");
        using var document = JsonDocument.Parse(body);
        return document.RootElement.GetProperty("data").Clone();
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, int code)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"{(int)response.StatusCode}: {body}");
        using var document = JsonDocument.Parse(body);
        Assert.Equal(code, document.RootElement.GetProperty("code").GetInt32());
    }

    private static async Task<Guid> SeedEventAsync(WebApplicationFactory<Program> app, Guid organizationId, string? bankName = null)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var start = DateTime.UtcNow.AddDays(5);
        var ev = Event.Create("Sự kiện nhân sự", null, null, EventMode.Online, null, null, null, null, null, null, null, null,
            bankName, null, null, null, null, null, null, Guid.NewGuid(), start, start.AddDays(1), organizationId: organizationId);
        ev.AddShow(start.AddHours(1), start.AddHours(4));
        db.Events.Add(ev);
        await db.SaveChangesAsync();
        return ev.Id;
    }

    private static void AddMember(WebApplicationFactory<Program> app, Guid organizationId, Guid userId)
    {
        app.Services.GetRequiredService<InMemoryUserStore>().Seed(userId, "active", externalSubject: userId.ToString());
        app.Services.GetRequiredService<InMemoryRbacStore>().AddOrgMember(organizationId, userId);
    }

    private static async Task GrantOrganizationAsync(
        WebApplicationFactory<Program> app, Guid userId, Guid organizationId, params string[] permissionKeys)
    {
        AddMember(app, organizationId, userId);
        var permissions = app.Services.GetRequiredService<IPermissionService>();
        var roles = app.Services.GetRequiredService<IRoleService>();
        var role = await roles.CreateAsync(new CreateRoleRequest($"event-staff-{Guid.NewGuid():N}", null, "organization", IsSystem: false));
        foreach (var key in permissionKeys)
        {
            var permission = await permissions.GetByKeyAsync(key)
                ?? await permissions.CreateAsync(new CreatePermissionRequest(key, "catalog", "organization"));
            await roles.AddPermissionAsync(role.Id, permission.Id);
        }
        await app.Services.GetRequiredService<IUserRoleService>().AssignAsync(userId, role.Id, organizationId, null);
    }

    private static async Task<HttpClient> SessionAsync(WebApplicationFactory<Program> app, Guid userId, Guid organizationId)
    {
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var secret = await TestSessionFactory.CreateMfaOidcSessionAsync(app, userId, roles: ["customer"]);
        var csrfResponse = await client.GetAsync("/api/v1/session");
        var cookie = csrfResponse.Headers.GetValues("Set-Cookie")
            .Select(value => value.Split(';')[0])
            .First(value => value.StartsWith("XSRF-TOKEN=", StringComparison.OrdinalIgnoreCase));
        var csrf = Uri.UnescapeDataString(cookie["XSRF-TOKEN=".Length..]);
        client.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={secret}; XSRF-TOKEN={csrf}");
        client.DefaultRequestHeaders.Add("X-XSRF-TOKEN", csrf);
        client.DefaultRequestHeaders.Add("X-Organization-Id", organizationId.ToString());
        return client;
    }
}
