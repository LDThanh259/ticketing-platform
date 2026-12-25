using Ticketing.Core.Contracts.IntegrationEvents;
using Ticketing.Core.Contracts.EventAccess;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Ticketing.Admission.Application;
using Ticketing.Admission.Domain;
using Ticketing.Admission.Persistence;using Ticketing.Core.Abstractions;
using Ticketing.Core.Contracts;
using Ticketing.Infrastructure.Auditing;
using Xunit;

namespace Ticketing.Api.Tests;

/// <summary>
/// Ràng buộc tổ chức của thao tác cấp/thu hồi phân công quét vé (D8), gọi thật qua HTTP.
///
/// <para><b>Vì sao có test này.</b> Trước đây không test nào từng thấy endpoint này trả 200:
/// bộ test cũ chỉ kiểm route table và metadata policy. Cách kiểm quyền cũ đọc claim
/// <c>permissions</c> qua <c>ICurrentUserContext</c> — mà token hệ thống không bao giờ phát hành
/// (chỉ sub/email/roles/auth_strength), nên trên thực tế hai endpoint luôn trả 403 và cấp quyền
/// quét vé không bao giờ chạy được. Các test dưới đây khẳng định điều đó đã hết đúng, đồng thời
/// chặn việc quay lại dùng đường cũ.</para>
///
/// <para>Quyền được cấp giả: thứ cần kiểm ở đây là endpoint có HỎI quyền theo tổ chức, không
/// phải Identity tính hiệu lực thế nào — phần đó có test riêng ở Identity.</para>
/// </summary>
public sealed class AdmissionAssignmentScopeTests : IDisposable
{
    private const string Assignments = "/api/admission/internal/assignments";
    private const string TestAuth = "TestAuth";

    private static readonly Guid OrganizationA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid OrganizationB = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid Staff = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private readonly string _database = $"admission-scope-{Guid.NewGuid():N}";
    private readonly List<WebApplicationFactory<Program>> _factories = [];

    public void Dispose()
    {
        foreach (var factory in _factories) factory.Dispose();
        GC.SuppressFinalize(this);
    }

    private WebApplicationFactory<Program> CreateFactory(Guid? authorizedOrganization)
    {
        return CreateFactory(authorizedOrganization, showOwners: null);
    }

    /// <param name="showOwners">
    /// Tổ chức sở hữu từng show. <c>null</c> nghĩa là mọi show đều thuộc
    /// <paramref name="authorizedOrganization"/> (trường hợp thường của các test khác).
    /// Truyền dictionary rỗng để mô phỏng "show không tồn tại".
    /// </param>
    private WebApplicationFactory<Program> CreateFactory(
        Guid? authorizedOrganization, IReadOnlyDictionary<Guid, Guid>? showOwners,
        bool allowAssignmentScheduleOverride = false, EventStaffStubs? eventStaff = null)
    {
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            // Tắt migrate lúc khởi động: context ở đây là InMemory, MigrateAsync sẽ ném.
            builder.UseSetting("Migrations:ApplyOnStartup", "false");
            // A full PostgreSQL test run sets this globally; this suite intentionally uses only InMemory.
            builder.UseSetting("ConnectionStrings:Postgres", "");
            // Bộ test này kiểm ràng buộc TỔ CHỨC, không kiểm MFA (MFA có test riêng ở Identity).
            builder.UseSetting("Identity:Mfa:Enabled", "false");
            if (eventStaff is not null) builder.UseSetting("Features:EventMembershipV1", "true");

            builder.ConfigureServices(services =>
            {
                if (eventStaff is not null)
                {
                    services.RemoveAll<IEventAccessEvaluator>();
                    services.AddSingleton<IEventAccessEvaluator>(eventStaff);
                    services.RemoveAll<IEventRouteResolver>();
                    services.AddSingleton<IEventRouteResolver>(eventStaff);
                    services.RemoveAll<IEventStaffDirectory>();
                    services.AddSingleton<IEventStaffDirectory>(eventStaff);
                }
                // Không được chạm Postgres thật trong bộ test này. Phải bỏ cả
                // IDbContextOptionsConfiguration chứ không chỉ DbContextOptions, nếu không
                // provider Npgsql của app vẫn còn trong container và EF chết vì
                // "Only a single database provider can be registered".
                services.RemoveAll<DbContextOptions<AdmissionDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AdmissionDbContext>>();
                services.AddDbContext<AdmissionDbContext>(o => o.UseInMemoryDatabase(_database));

                services.RemoveAll<IOrgPermissionEvaluator>();
                services.AddSingleton<IOrgPermissionEvaluator>(
                    new StubPermissions(authorizedOrganization, allowAssignmentScheduleOverride));

                services.RemoveAll<ICurrentUserContext>();
                services.AddSingleton<ICurrentUserContext, StubCurrentUser>();

                // Membership is outside this suite's organization-scope checks. Keep grant
                // requests deterministic instead of consulting the configured Postgres DB.
                services.RemoveAll<IOrganizationStaffDirectory>();
                services.AddSingleton<IOrganizationStaffDirectory, StubOrganizationStaffDirectory>();

                services.RemoveAll<IAuditLogWriter>();
                services.AddSingleton<IAuditLogWriter, RecordingAuditWriter>();

                // Show -> tổ chức: contract trong shared kernel, Catalog implement thật. Ở đây
                // điều khiển để test được cả trường hợp show thuộc tổ chức khác.
                services.RemoveAll<IShowOrganizationResolver>();
                services.AddSingleton<IShowOrganizationResolver>(
                    new StubShowOrganizations(showOwners, authorizedOrganization));

                // Assignment provisioning now validates against the show schedule. Keep this
                // HTTP suite focused on organization scope with a deterministic live schedule.
                services.RemoveAll<ICatalogShowScheduleReader>();
                services.AddSingleton<ICatalogShowScheduleReader, StubShowScheduleReader>();

                services.AddAuthentication(TestAuth)
                    .AddScheme<AuthenticationSchemeOptions, AlwaysAuthenticateHandler>(TestAuth, _ => { });
            });
        });
        _factories.Add(factory);
        return factory;
    }

    /// <summary>
    /// Client đã qua CSRF: endpoint provisioning là POST nên CsrfMiddleware chặn thiếu
    /// <c>X-XSRF-TOKEN</c>. Route nằm dưới <c>/api/admission/internal/</c> — chưa phải
    /// <c>/internal</c> mà backchannel được miễn, nên vẫn phải double-submit như mọi mutation.
    /// </summary>
    private static async Task<HttpClient> ClientAsync(WebApplicationFactory<Program> factory)
    {
        var client = factory.CreateClient();
        var response = await client.GetAsync("/api/v1/session");
        var cookies = response.Headers.TryGetValues("Set-Cookie", out var values)
            ? values.Select(c => c.Split(';')[0].Trim()).ToList()
            : [];
        var pair = cookies.FirstOrDefault(c =>
            c.StartsWith("XSRF-TOKEN=", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("XSRF-TOKEN cookie was not issued.");
        var xsrf = Uri.UnescapeDataString(pair["XSRF-TOKEN=".Length..]);
        client.DefaultRequestHeaders.Add("Cookie", $"XSRF-TOKEN={xsrf}");
        client.DefaultRequestHeaders.Add("X-XSRF-TOKEN", xsrf);
        return client;
    }

    private static async Task<HttpResponseMessage> PostAsync(
        HttpClient client, string path, object body, Guid? organization)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        if (organization is { } org) request.Headers.Add("X-Organization-Id", org.ToString());
        return await client.SendAsync(request);
    }

    private static GrantBodyRequest GrantBody(Guid? bodyOrganization) => new(
        Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), bodyOrganization);

    /// <summary>Body của POST cấp phân công. Dùng record để test tạo biến thể bằng <c>with</c>.</summary>
    private sealed record GrantBodyRequest(
        Guid StaffUserId, Guid ShowId, Guid GateId, Guid? OrganizationId,
        DateTime ValidFrom = default, DateTime? ValidUntil = null, string? OverrideReason = null);

    /// <summary>
    /// Tạo cổng thật cho một show. Cấp phân công giờ đòi cổng phải tồn tại, thuộc đúng show và
    /// còn hoạt động — nên mọi kịch bản "cấp phân công" ở đây phải có cổng trước, nếu không
    /// test sẽ xanh vì nhánh 404 GATE_NOT_FOUND chứ không phải nhánh tổ chức.
    /// </summary>
    private static async Task<Guid> SeedGateAsync(
        WebApplicationFactory<Program> factory, Guid showId,
        GateStatus status = GateStatus.Active, string? code = null, Guid? gateId = null)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdmissionDbContext>();
        var gate = new Gate
        {
            Id = gateId ?? Guid.NewGuid(),
            ShowId = showId,
            Code = code ?? $"G{Guid.NewGuid().ToString("N")[..8]}",
            Name = "Cổng kiểm thử",
            Status = status,
            CreatedBy = Guid.NewGuid(),
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        db.Gates.Add(gate);
        await db.SaveChangesAsync();
        return gate.Id;
    }

    /// <summary>Body cấp phân công đã có cổng hợp lệ thuộc show của tổ chức đang hành động.</summary>
    private static async Task<GrantBodyRequest> GrantBodyWithRealGateAsync(
        WebApplicationFactory<Program> factory, Guid? bodyOrganization = null)
    {
        var showId = Guid.NewGuid();
        return new GrantBodyRequest(
            Guid.NewGuid(), showId, await SeedGateAsync(factory, showId), bodyOrganization);
    }

    private static async Task<Guid> SeedAsync(
        WebApplicationFactory<Program> factory, Guid organization) =>
        await SeedAsync(factory, organization, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

    private static async Task<Guid> SeedAsync(
        WebApplicationFactory<Program> factory, Guid organization,
        Guid staffUserId, Guid showId, Guid gateId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdmissionDbContext>();
        // Cổng phải đúng id mà phân công sẽ trỏ tới, nếu không dòng phân công là dữ liệu mồ côi.
        await SeedGateAsync(factory, showId, gateId: gateId);
        var assignment = await new CheckInAssignmentStore(db).GrantAsync(
            new AssignmentGrantRequest(
                staffUserId, showId, gateId, organization, Guid.NewGuid(),
                AdmissionPermissions.CheckInExecute,
                DateTime.UtcNow.AddMinutes(-1), null),
            DateTime.UtcNow, CancellationToken.None);
        return assignment.Id;
    }

    private static async Task<CheckInAssignment?> OnlyAssignmentAsync(
        WebApplicationFactory<Program> factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdmissionDbContext>();
        return await db.Assignments.SingleOrDefaultAsync();
    }

    [Fact]
    public async Task EventGateManager_GrantsShift_ForEligibleScanner_ClampedToMembership()
    {
        var eventId = Guid.NewGuid();
        var memberId = Guid.NewGuid();
        var memberUntil = DateTime.UtcNow.AddMinutes(30);
        var owners = new Dictionary<Guid, Guid>();
        using var factory = CreateFactory(null, owners, eventStaff: new EventStaffStubs(eventId, gatesManage: true,
            new ScannerEligibility(true, memberId, eventId, OrganizationA, memberUntil, null)));
        var client = await ClientAsync(factory);
        var body = await GrantBodyWithRealGateAsync(factory, OrganizationA);
        owners[body.ShowId] = OrganizationA;

        var response = await PostAsync(client, Assignments, body, OrganizationA);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var stored = await OnlyAssignmentAsync(factory);
        Assert.NotNull(stored);
        Assert.Equal(memberId, stored.EventMemberId);
        Assert.Equal(memberUntil, stored.ValidUntil!.Value, TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task EventGateManager_CannotGrantShift_ToStaffWithoutScannerRole()
    {
        var eventId = Guid.NewGuid();
        using var factory = CreateFactory(OrganizationA, null, eventStaff: new EventStaffStubs(eventId, gatesManage: false,
            ScannerEligibility.Denied("no_scanner_role", eventId, OrganizationA)));
        var client = await ClientAsync(factory);
        var body = await GrantBodyWithRealGateAsync(factory, OrganizationA);

        var response = await PostAsync(client, Assignments, body, OrganizationA);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains("STAFF_NOT_EVENT_SCANNER", await response.Content.ReadAsStringAsync());
        Assert.Null(await OnlyAssignmentAsync(factory));
    }

    [Fact]
    public async Task WithoutGatePermission_GrantIsForbidden_EvenWhenFlagIsOn()
    {
        var eventId = Guid.NewGuid();
        var owners = new Dictionary<Guid, Guid>();
        using var factory = CreateFactory(null, owners, eventStaff: new EventStaffStubs(eventId, gatesManage: false,
            new ScannerEligibility(true, Guid.NewGuid(), eventId, OrganizationA, null, null)));
        var client = await ClientAsync(factory);
        var body = await GrantBodyWithRealGateAsync(factory, OrganizationA);
        owners[body.ShowId] = OrganizationA;

        var response = await PostAsync(client, Assignments, body, OrganizationA);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Null(await OnlyAssignmentAsync(factory));
    }

    [Fact]
    public async Task ScannerAccessChanged_RevokesOrClampsShiftsOfThatMembership()
    {
        using var factory = CreateFactory(OrganizationA);
        var memberId = Guid.NewGuid();
        var other = await SeedAsync(factory, OrganizationA);
        Guid clamped, revoked;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AdmissionDbContext>();
            var store = new CheckInAssignmentStore(db);
            async Task<Guid> Shift()
            {
                var show = Guid.NewGuid();
                var gate = await SeedGateAsync(factory, show);
                var a = await store.GrantAsync(new AssignmentGrantRequest(Guid.NewGuid(), show, gate, OrganizationA, Guid.NewGuid(),
                    AdmissionPermissions.CheckInExecute, DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddDays(2),
                    EventMemberId: memberId), DateTime.UtcNow, CancellationToken.None);
                return a!.Id;
            }
            clamped = await Shift();
            revoked = await Shift();
        }

        var until = DateTime.UtcNow.AddHours(3);
        await ConsumeAsync(factory, new EventMemberScannerAccessChangedIntegrationEvent(
            memberId, Guid.NewGuid(), Guid.NewGuid(), true, until, "expiry_changed", DateTimeOffset.UtcNow));
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AdmissionDbContext>();
            Assert.All(await db.Assignments.Where(a => a.EventMemberId == memberId).ToListAsync(),
                a => Assert.Equal(until, a.ValidUntil!.Value, TimeSpan.FromSeconds(1)));
        }

        var at = DateTimeOffset.UtcNow;
        await ConsumeAsync(factory, new EventMemberScannerAccessChangedIntegrationEvent(
            memberId, Guid.NewGuid(), Guid.NewGuid(), false, null, "revoked", at));
        await ConsumeAsync(factory, new EventMemberScannerAccessChangedIntegrationEvent(
            memberId, Guid.NewGuid(), Guid.NewGuid(), false, null, "revoked", at.AddMinutes(5)));
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AdmissionDbContext>();
            foreach (var id in new[] { clamped, revoked })
                Assert.Equal(at.UtcDateTime, (await db.Assignments.SingleAsync(a => a.Id == id)).RevokedAt!.Value, TimeSpan.FromSeconds(1));
            Assert.Null((await db.Assignments.SingleAsync(a => a.Id == other)).RevokedAt);
        }
    }

    /// <summary>
    /// Cấp lại cùng cổng theo bản ghi nhân sự mới: ca cũ được đóng (giữ lịch sử cho đồng bộ offline),
    /// ca mới là dòng riêng; tin kẹp hạn phát trước lúc cấp ca mới không cắt ca mới; đếm ca theo
    /// đúng bản ghi nhân sự.
    /// </summary>
    [Fact]
    public async Task Regrant_ForNewEventMember_KeepsOldShift_AndIgnoresStaleClamp()
    {
        using var factory = CreateFactory(OrganizationA);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdmissionDbContext>();
        var store = new CheckInAssignmentStore(db);
        var (staff, show) = (Guid.NewGuid(), Guid.NewGuid());
        var gate = await SeedGateAsync(factory, show);
        var t0 = DateTime.UtcNow;
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        AssignmentGrantRequest Request(Guid member, DateTime until) => new(staff, show, gate, OrganizationA, Guid.NewGuid(),
            AdmissionPermissions.CheckInExecute, t0.AddMinutes(-5), until, EventMemberId: member);

        var original = await store.GrantAsync(Request(first, t0.AddDays(2)), t0, CancellationToken.None);
        Assert.Equal(original!.Id, (await store.GrantAsync(Request(first, t0.AddDays(2)), t0, CancellationToken.None))!.Id);
        // Gọi lại không gửi validFrom (máy chủ đặt "bây giờ", muộn hơn lần đầu): vẫn là ca cũ.
        var repeated = Request(first, t0.AddDays(2)) with { ValidFrom = t0.AddSeconds(30), ValidFromDefaulted = true };
        Assert.Equal(original.Id, (await store.GrantAsync(repeated, t0.AddSeconds(30), CancellationToken.None))!.Id);
        var regranted = await store.GrantAsync(Request(second, t0.AddDays(1)), t0.AddMinutes(1), CancellationToken.None);

        Assert.NotEqual(original.Id, regranted!.Id);
        var old = await db.Assignments.AsNoTracking().SingleAsync(a => a.Id == original.Id);
        Assert.Equal(t0.AddMinutes(1), old.RevokedAt);
        Assert.Equal(first, old.EventMemberId);
        Assert.Equal(t0.AddDays(2), old.ValidUntil);

        Assert.Equal(0, await store.ApplyEventMemberChangeAsync(second, true, t0.AddHours(1), t0, t0.AddMinutes(3), CancellationToken.None));
        Assert.Equal(t0.AddDays(1), (await db.Assignments.AsNoTracking().SingleAsync(a => a.Id == regranted.Id)).ValidUntil);
        Assert.Equal(1, await store.ApplyEventMemberChangeAsync(second, true, t0.AddHours(1), t0.AddMinutes(2), t0.AddMinutes(3), CancellationToken.None));

        var shifts = new CheckInShiftDirectory(db);
        Assert.Equal(1, await shifts.CountActiveAsync(second, t0.AddMinutes(2)));
        Assert.Equal(0, await shifts.CountActiveAsync(first, t0.AddMinutes(2)));

        // Tin thu hồi bản ghi cũ (phát lúc t0+30s) đến sau khi ca cũ đã đóng lúc cấp lại (t0+1m):
        // giữ mốc sớm hơn; tin muộn hơn không lùi mốc về sau.
        Assert.Equal(1, await store.ApplyEventMemberChangeAsync(first, false, null, t0.AddSeconds(30), t0.AddMinutes(4), CancellationToken.None));
        Assert.Equal(0, await store.ApplyEventMemberChangeAsync(first, false, null, t0.AddMinutes(3), t0.AddMinutes(4), CancellationToken.None));
        Assert.Equal(t0.AddSeconds(30), (await db.Assignments.AsNoTracking().SingleAsync(a => a.Id == original.Id)).RevokedAt);
    }

    private static async Task ConsumeAsync(WebApplicationFactory<Program> factory, EventMemberScannerAccessChangedIntegrationEvent evt)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var consumer = scope.ServiceProvider.GetServices<global::Ticketing.Infrastructure.Outbox.IOutboxMessageConsumer>()
            .OfType<EventMemberScannerAccessConsumer>().Single();
        await consumer.HandleAsync(new global::Ticketing.Infrastructure.Outbox.OutboxMessage(
            Guid.NewGuid(), "event_member", evt.EventMemberId.ToString(), global::Ticketing.Core.Contracts.IntegrationEvents.EventMembershipEventTypes.ScannerAccessChanged,
            System.Text.Json.JsonSerializer.Serialize(evt), evt.OccurredAt, null, 0, evt.OccurredAt, null, null), CancellationToken.None);
    }

    [Fact]
    public async Task Grant_Succeeds_ForTheOrganizationTheCallerIsAuthorizedIn()
    {
        using var factory = CreateFactory(OrganizationA);
        var client = await ClientAsync(factory);
        var body = await GrantBodyWithRealGateAsync(factory, OrganizationA);

        var response = await PostAsync(client, Assignments, body, OrganizationA);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var stored = await OnlyAssignmentAsync(factory);
        Assert.NotNull(stored);
        Assert.Equal(OrganizationA, stored.OrganizationId);
        Assert.Equal(AdmissionPermissions.CheckInExecute, stored.Permission);
    }

    [Fact]
    public async Task Grant_IsDenied_WhenThePermissionBelongsToAnotherOrganization()
    {
        using var factory = CreateFactory(OrganizationB);
        var client = await ClientAsync(factory);
        var body = await GrantBodyWithRealGateAsync(factory, OrganizationA);

        // Header là tổ chức A nhưng người gọi chỉ có quyền ở B.
        var response = await PostAsync(client, Assignments, body, OrganizationA);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Null(await OnlyAssignmentAsync(factory));
    }

    [Fact]
    public async Task Grant_IsDenied_WhenNoOrganizationHeaderIsSent()
    {
        using var factory = CreateFactory(OrganizationA);
        var client = await ClientAsync(factory);
        var body = await GrantBodyWithRealGateAsync(factory, OrganizationA);

        var response = await PostAsync(client, Assignments, body, null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Null(await OnlyAssignmentAsync(factory));
    }

    [Fact]
    public async Task Grant_RejectsABodyOrganizationThatContradictsTheHeader()
    {
        using var factory = CreateFactory(OrganizationA);
        var client = await ClientAsync(factory);
        var body = await GrantBodyWithRealGateAsync(factory, OrganizationB);

        // Client gửi B trong body, header là A. Âm thầm ưu tiên header sẽ tạo cái bẫy "tôi cấp
        // cho B" trong khi hệ thống ghi cho A — phải báo lỗi tường minh.
        var response = await PostAsync(client, Assignments, body, OrganizationA);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(await OnlyAssignmentAsync(factory));
    }

    [Fact]
    public async Task Revoke_ReportsNotFound_AndChangesNothing_ForAnotherOrganization()
    {
        using var factory = CreateFactory(OrganizationA);
        var assignmentId = await SeedAsync(factory, OrganizationB);

        var client = await ClientAsync(factory);
        var response = await PostAsync(
            client, $"{Assignments}/{assignmentId}/revoke", new { }, OrganizationA);

        // 404 chứ không phải 403: phân công ngoài tổ chức không được lộ ra sự tồn tại.
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null((await OnlyAssignmentAsync(factory))!.RevokedAt);
    }

    [Fact]
    public async Task Revoke_Works_ForTheOwnOrganization()
    {
        using var factory = CreateFactory(OrganizationA);
        var assignmentId = await SeedAsync(factory, OrganizationA);

        var client = await ClientAsync(factory);
        var response = await PostAsync(
            client, $"{Assignments}/{assignmentId}/revoke", new { }, OrganizationA);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull((await OnlyAssignmentAsync(factory))!.RevokedAt);
    }

    [Fact]
    public async Task Grant_WritesAnAuditEntry_ForTheCreatedAssignment()
    {
        using var factory = CreateFactory(OrganizationA);
        var client = await ClientAsync(factory);

        var response = await PostAsync(
            client, Assignments, await GrantBodyWithRealGateAsync(factory, OrganizationA), OrganizationA);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var audit = (RecordingAuditWriter)factory.Services.GetRequiredService<IAuditLogWriter>();
        var entry = Assert.Single(audit.Entries);
        Assert.Equal("admission.assignment.granted", entry.Action);
        Assert.Equal(Staff, entry.ActorUserId);
    }

    [Fact]
    public async Task Grant_RequiresSeparatePermissionAndAuditForScheduleOverride()
    {
        using var factory = CreateFactory(OrganizationA);
        var client = await ClientAsync(factory);
        var body = await GrantBodyWithRealGateAsync(factory, OrganizationA);
        body = body with
        {
            ValidFrom = DateTime.UtcNow.AddDays(-1),
            ValidUntil = DateTime.UtcNow.AddHours(1)
        };

        var denied = await PostAsync(client, Assignments, body, OrganizationA);

        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal("ASSIGNMENT_WINDOW_OVERRIDE_REQUIRED", await ErrorCodeAsync(denied));
        Assert.Null(await OnlyAssignmentAsync(factory));
        Assert.Empty(((RecordingAuditWriter)factory.Services.GetRequiredService<IAuditLogWriter>()).Entries);

        using var overrideFactory = CreateFactory(
            OrganizationA, showOwners: null, allowAssignmentScheduleOverride: true);
        var overrideClient = await ClientAsync(overrideFactory);
        var allowedBody = await GrantBodyWithRealGateAsync(overrideFactory, OrganizationA);
        allowedBody = allowedBody with
        {
            ValidFrom = DateTime.UtcNow.AddDays(-1),
            ValidUntil = DateTime.UtcNow.AddHours(1),
            OverrideReason = "Điều phối cần mở assignment trước lịch chuẩn"
        };

        var allowed = await PostAsync(overrideClient, Assignments, allowedBody, OrganizationA);

        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        var audit = Assert.Single(((RecordingAuditWriter)overrideFactory.Services
            .GetRequiredService<IAuditLogWriter>()).Entries);
        using var metadata = System.Text.Json.JsonDocument.Parse(
            System.Text.Json.JsonSerializer.Serialize(audit.Metadata!.Values["scope"]));
        Assert.True(metadata.RootElement.GetProperty("scheduleOverride").GetBoolean());
        Assert.Equal(allowedBody.OverrideReason,
            metadata.RootElement.GetProperty("overrideReason").GetString());
    }

    [Fact]
    public async Task Grant_IsDenied_WhenTheShowBelongsToAnotherOrganization()
    {
        // Header xác nhận NGƯỜI GỌI thuộc tổ chức A; không nói gì về SHOW. Không có bước này
        // thì quản lý A chỉ cần biết showId của B là cấp được nhân viên A quét vé của show B.
        var foreignShow = Guid.NewGuid();
        using var factory = CreateFactory(
            OrganizationA,
            new Dictionary<Guid, Guid> { [foreignShow] = OrganizationB });

        var client = await ClientAsync(factory);
        var response = await PostAsync(
            client, Assignments, GrantBody(OrganizationA) with { ShowId = foreignShow }, OrganizationA);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Null(await OnlyAssignmentAsync(factory));
    }

    [Fact]
    public async Task Grant_IsNotFound_WhenTheShowCannotBeResolved()
    {
        // Show không tồn tại (hoặc show mồ côi) không tách được khỏi "show của tổ chức khác":
        // cả hai đều là "không cấp được", và 404 không lộ ra việc show có tồn tại hay không.
        var unknownShow = Guid.NewGuid();
        using var factory = CreateFactory(OrganizationA, new Dictionary<Guid, Guid>());

        var client = await ClientAsync(factory);
        var response = await PostAsync(
            client, Assignments, GrantBody(OrganizationA) with { ShowId = unknownShow }, OrganizationA);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null(await OnlyAssignmentAsync(factory));
    }

    [Fact]
    public async Task Grant_IsDenied_WhenTheTargetAssignmentIsOwnedByAnotherOrganization()
    {
        var (staffId, showId, gateId) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        // Tổ chức B đã cấp phân công cho đúng bộ (staff, show, gate) này.
        using var owner = CreateFactory(OrganizationB);
        await SeedAsync(owner, OrganizationB, staffId, showId, gateId);

        // Tổ chức A thử "cấp lại" vào đúng bộ đó.
        using var factory = CreateFactory(
            OrganizationA,
            new Dictionary<Guid, Guid> { [showId] = OrganizationA });
        await SeedGateAsync(owner, showId);

        var client = await ClientAsync(factory);
        var response = await PostAsync(
            client, Assignments,
            new { staffUserId = staffId, showId, gateId, organizationId = OrganizationA },
            OrganizationA);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        // Phân công của tổ chức B phải còn nguyên và vẫn thuộc B — không bị kéo sang A, và
        // không sinh thêm dòng thứ hai cho cùng bộ (staff, show, gate).
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdmissionDbContext>();
        var persisted = Assert.Single(await db.Assignments.ToListAsync());
        Assert.Equal(OrganizationB, persisted.OrganizationId);
    }

    // ------------------------------------------------------------------
    // Cổng: ràng buộc tổ chức theo đường show, và các mã lỗi của API quản lý cổng
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateGate_Succeeds_AndIsOwnedByTheShowsOrganization()
    {
        var showId = Guid.NewGuid();
        using var factory = CreateFactory(
            OrganizationA, new Dictionary<Guid, Guid> { [showId] = OrganizationA });
        var client = await ClientAsync(factory);

        var response = await PostAsync(
            client, $"/api/admission/internal/shows/{showId}/gates",
            new { code = "a", name = "Cổng A" }, OrganizationA);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var gate = await OnlyGateAsync(factory);
        Assert.NotNull(gate);
        Assert.Equal(showId, gate.ShowId);
        // Mã chuẩn hoá: "a" và "A" là một cổng, không phải hai.
        Assert.Equal("A", gate.Code);
        Assert.Equal(GateStatus.Active, gate.Status);
    }

    [Fact]
    public async Task CreateGate_IsDenied_WhenTheShowBelongsToAnotherOrganization()
    {
        var foreignShow = Guid.NewGuid();
        using var factory = CreateFactory(
            OrganizationA, new Dictionary<Guid, Guid> { [foreignShow] = OrganizationB });
        var client = await ClientAsync(factory);

        var response = await PostAsync(
            client, $"/api/admission/internal/shows/{foreignShow}/gates",
            new { code = "A", name = "Cổng A" }, OrganizationA);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("SHOW_OUTSIDE_ORGANIZATION", await ErrorCodeAsync(response));
        Assert.Empty(await AllGatesAsync(factory));
    }

    [Fact]
    public async Task CreateGate_IsNotFound_WhenTheShowCannotBeResolved()
    {
        using var factory = CreateFactory(OrganizationA, new Dictionary<Guid, Guid>());
        var client = await ClientAsync(factory);

        var response = await PostAsync(
            client, $"/api/admission/internal/shows/{Guid.NewGuid()}/gates",
            new { code = "A", name = "Cổng A" }, OrganizationA);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(await AllGatesAsync(factory));
    }

    [Fact]
    public async Task CreateGate_IsConflict_WhenTheCodeIsAlreadyUsedInThatShow()
    {
        var showId = Guid.NewGuid();
        var otherShow = Guid.NewGuid();
        using var factory = CreateFactory(
            OrganizationA,
            new Dictionary<Guid, Guid> { [showId] = OrganizationA, [otherShow] = OrganizationA });
        await SeedGateAsync(factory, showId, code: "A");
        var client = await ClientAsync(factory);

        // Cùng mã ở show KHÁC vẫn hợp lệ — danh tính cổng là (ShowId, Code).
        var ok = await PostAsync(
            client, $"/api/admission/internal/shows/{otherShow}/gates",
            new { code = "a", name = "Cổng A" }, OrganizationA);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);

        // Cùng mã ở CÙNG show thì 409, kể cả khi khác hoa/thường.
        var response = await PostAsync(
            client, $"/api/admission/internal/shows/{showId}/gates",
            new { code = " A ", name = "Trùng mã" }, OrganizationA);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("GATE_CODE_DUPLICATE", await ErrorCodeAsync(response));
        Assert.Single(await AllGatesAsync(factory, g => g.ShowId == showId));
    }

    [Fact]
    public async Task DeactivateGate_IsNotFound_ForAGateOfAnotherOrganization()
    {
        // Cổng thuộc show của tổ chức B. A quản lý được nhưng không được BIẾT cổng đó tồn tại.
        var foreignShow = Guid.NewGuid();
        using var owner = CreateFactory(
            OrganizationB, new Dictionary<Guid, Guid> { [foreignShow] = OrganizationB });
        var gateId = await SeedGateAsync(owner, foreignShow);

        using var factory = CreateFactory(
            OrganizationA, new Dictionary<Guid, Guid> { [foreignShow] = OrganizationB });
        var client = await ClientAsync(factory);

        var response = await PostAsync(
            client, $"/api/admission/internal/gates/{gateId}/deactivate", new { }, OrganizationA);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(GateStatus.Active, (await OnlyGateAsync(owner))!.Status);
    }

    [Fact]
    public async Task Deactivate_ThenActivate_Works_AndBothLeaveAnAuditTrail()
    {
        var showId = Guid.NewGuid();
        using var factory = CreateFactory(
            OrganizationA, new Dictionary<Guid, Guid> { [showId] = OrganizationA });
        var gateId = await SeedGateAsync(factory, showId);
        var client = await ClientAsync(factory);

        var off = await PostAsync(
            client, $"/api/admission/internal/gates/{gateId}/deactivate", new { }, OrganizationA);
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        Assert.Equal(GateStatus.Inactive, (await OnlyGateAsync(factory))!.Status);

        var on = await PostAsync(
            client, $"/api/admission/internal/gates/{gateId}/activate", new { }, OrganizationA);
        Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        Assert.Equal(GateStatus.Active, (await OnlyGateAsync(factory))!.Status);

        var audit = (RecordingAuditWriter)factory.Services.GetRequiredService<IAuditLogWriter>();
        Assert.Equal(
            new[] { "admission.gate.deactivated", "admission.gate.activated" },
            audit.Entries.Select(e => e.Action).ToArray());
        Assert.All(audit.Entries, e => Assert.Equal(Staff, e.ActorUserId));
    }

    [Fact]
    public async Task ListGates_IsDenied_ForAShowOfAnotherOrganization()
    {
        var foreignShow = Guid.NewGuid();
        using var owner = CreateFactory(
            OrganizationB, new Dictionary<Guid, Guid> { [foreignShow] = OrganizationB });
        await SeedGateAsync(owner, foreignShow);

        using var factory = CreateFactory(
            OrganizationA, new Dictionary<Guid, Guid> { [foreignShow] = OrganizationB });
        var client = await ClientAsync(factory);

        var response = await client.GetAsync($"/api/admission/internal/shows/{foreignShow}/gates");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ListGates_ReturnsOnlyGatesOfThatShow()
    {
        var showId = Guid.NewGuid();
        var otherShowId = Guid.NewGuid();
        using var factory = CreateFactory(
            OrganizationA,
            new Dictionary<Guid, Guid> { [showId] = OrganizationA, [otherShowId] = OrganizationA });
        var mine = await SeedGateAsync(factory, showId, code: "MINE");
        await SeedGateAsync(factory, otherShowId, code: "OTHER");
        var client = await ClientAsync(factory);

        var request = new HttpRequestMessage(HttpMethod.Get, $"/api/admission/internal/shows/{showId}/gates");
        request.Headers.Add("X-Organization-Id", OrganizationA.ToString());
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains(mine.ToString(), body, StringComparison.Ordinal);
        // Cổng của show khác cùng tổ chức KHÔNG lọt vào danh sách này.
        Assert.DoesNotContain("OTHER", body, StringComparison.Ordinal);
        Assert.Single(await AllGatesAsync(factory, g => g.ShowId == showId));
    }

    [Fact]
    public async Task Grant_IsNotFound_WhenTheGateDoesNotExist()
    {
        var showId = Guid.NewGuid();
        using var factory = CreateFactory(
            OrganizationA, new Dictionary<Guid, Guid> { [showId] = OrganizationA });
        var client = await ClientAsync(factory);

        var response = await PostAsync(
            client, Assignments,
            new { staffUserId = Guid.NewGuid(), showId, gateId = Guid.NewGuid() },
            OrganizationA);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("GATE_NOT_FOUND", await ErrorCodeAsync(response));
        Assert.Null(await OnlyAssignmentAsync(factory));
    }

    [Fact]
    public async Task Grant_IsUnprocessable_WhenTheGateBelongsToAnotherShow()
    {
        var showId = Guid.NewGuid();
        var otherShowId = Guid.NewGuid();
        using var factory = CreateFactory(
            OrganizationA,
            new Dictionary<Guid, Guid> { [showId] = OrganizationA, [otherShowId] = OrganizationA });
        // Cổng thật, cả hai show đều của tổ chức A — nhưng cổng thuộc show KHÁC.
        var foreignGate = await SeedGateAsync(factory, otherShowId);
        var client = await ClientAsync(factory);

        var response = await PostAsync(
            client, Assignments,
            new { staffUserId = Guid.NewGuid(), showId, gateId = foreignGate },
            OrganizationA);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("GATE_BELONGS_TO_ANOTHER_SHOW", await ErrorCodeAsync(response));
        Assert.Null(await OnlyAssignmentAsync(factory));
    }

    [Fact]
    public async Task Grant_IsConflict_WhenTheGateIsDeactivated()
    {
        var showId = Guid.NewGuid();
        using var factory = CreateFactory(
            OrganizationA, new Dictionary<Guid, Guid> { [showId] = OrganizationA });
        var gateId = await SeedGateAsync(factory, showId, GateStatus.Inactive);
        var client = await ClientAsync(factory);

        var response = await PostAsync(
            client, Assignments,
            new { staffUserId = Guid.NewGuid(), showId, gateId },
            OrganizationA);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("GATE_INACTIVE", await ErrorCodeAsync(response));
        Assert.Null(await OnlyAssignmentAsync(factory));
    }

    [Fact]
    public async Task GateEndpoints_RequireMfaAndOrganizationPermission()
    {
        using var factory = CreateFactory(OrganizationB);       // người gọi KHÔNG có quyền ở A
        var client = await ClientAsync(factory);
        var showId = Guid.NewGuid();

        foreach (var request in new[]
                 {
                     new HttpRequestMessage(HttpMethod.Post, $"/api/admission/internal/shows/{showId}/gates")
                     {
                         Content = JsonContent.Create(new { code = "A", name = "Cổng A" })
                     },
                     new HttpRequestMessage(HttpMethod.Get, $"/api/admission/internal/shows/{showId}/gates")
                 })
        {
            request.Headers.Add("X-Organization-Id", OrganizationA.ToString());
            var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        Assert.Empty(await AllGatesAsync(factory));
    }

    private static async Task<Gate?> OnlyGateAsync(WebApplicationFactory<Program> factory)
    {
        var gates = await AllGatesAsync(factory);
        return Assert.Single(gates);
    }

    private static async Task<List<Gate>> AllGatesAsync(
        WebApplicationFactory<Program> factory, Func<Gate, bool>? filter = null)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdmissionDbContext>();
        var all = await db.Gates.ToListAsync();
        return filter is null ? all : all.Where(filter).ToList();
    }

    private static async Task<string?> ErrorCodeAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        using var document = System.Text.Json.JsonDocument.Parse(body);
        return document.RootElement.TryGetProperty("errorCode", out var code) ? code.GetString() : null;
    }

    private sealed class StubCurrentUser : ICurrentUserContext
    {
        public Guid? UserId => Staff;
        public string? UserEmail => null;
        public string? AuthStrength => "mfa";
        public bool IsAuthenticated => true;
        public IReadOnlyList<string> Roles => [];

        // Claim "permissions" không được token nào phát hành.
        public IReadOnlyList<string> Permissions => [];

        // Cố ý trả false: nếu endpoint quay lại hỏi bằng đường claim-based này thì test đỏ,
        // đúng thứ cần chặn tái phát.
        public bool HasPermission(string permission) => false;
        public bool HasRole(string role) => false;
    }

    private sealed class StubOrganizationStaffDirectory : IOrganizationStaffDirectory
    {
        public Task<IReadOnlyList<OrganizationStaffMember>> ListActiveAsync(
            Guid organizationId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<OrganizationStaffMember>>([]);

        public Task<bool> IsActiveAsync(
            Guid organizationId, Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);

        public Task<OrganizationMembershipSnapshot?> GetMembershipAsync(
            Guid organizationId, Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult<OrganizationMembershipSnapshot?>(new(organizationId, userId, "active", 1, null));

        public Task<IReadOnlyList<OrganizationMembershipSnapshot>> ListMembershipsForUserAsync(
            Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<OrganizationMembershipSnapshot>>([]);
    }

    /// <summary>Chỉ cho phép trong đúng một tổ chức, mô phỏng membership của Identity.</summary>
    private sealed class StubPermissions(
        Guid? authorizedOrganization, bool allowAssignmentScheduleOverride) : IOrgPermissionEvaluator
    {
        public Task<bool> HasPermissionAsync(
            Guid userId, string permissionKey, Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            var allowed = authorizedOrganization is { } org && organizationId == org &&
                (permissionKey != AdmissionPermissions.AssignmentScheduleOverride ||
                 allowAssignmentScheduleOverride);
            return Task.FromResult(allowed);
        }
    }

    /// <summary>
    /// Mô phỏng Catalog trả về tổ chức sở hữu của show. Show không có cột OrganizationId —
    /// tổ chức nằm ở Event cha — nên đây chính là thứ Admission phải hỏi trước khi cấp quyền.
    /// </summary>
    private sealed class StubShowOrganizations(
        IReadOnlyDictionary<Guid, Guid>? showOwners, Guid? fallback) : IShowOrganizationResolver
    {
        public Task<Guid?> GetOrganizationIdAsync(
            Guid showId, CancellationToken cancellationToken = default)
        {
            if (showOwners is not null)
            {
                return Task.FromResult(showOwners.TryGetValue(showId, out var owner)
                    ? (Guid?)owner
                    : null);   // show không tồn tại ⇒ không truy vết được
            }

            return Task.FromResult<Guid?>(fallback);
        }
    }

    /// <summary>Nhân sự sự kiện giả: một sự kiện, quyền cổng và tư cách soát vé điều khiển được.</summary>
    private sealed class EventStaffStubs(Guid eventId, bool gatesManage, ScannerEligibility eligibility)
        : IEventAccessEvaluator, IEventRouteResolver, IEventStaffDirectory
    {
        public Task<bool> CanAsync(Guid userId, Guid id, string eventPermission, CancellationToken cancellationToken = default) =>
            Task.FromResult(id == eventId && gatesManage && eventPermission == EventPermissions.GatesManage);

        public Task<EventAccessDto?> GetAccessAsync(Guid userId, Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult<EventAccessDto?>(null);

        public Task<IReadOnlyCollection<Guid>> AccessibleEventIdsAsync(
            Guid userId, Guid? organizationId, string eventPermission, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyCollection<Guid>>([]);

        public Task<Guid?> ResolveEventIdAsync(EventRouteKind kind, Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult<Guid?>(eventId);

        public Task<ScannerEligibility> GetScannerEligibilityAsync(
            Guid userId, Guid showId, DateTime at, CancellationToken cancellationToken = default) =>
            Task.FromResult(eligibility);

        public Task<IReadOnlyList<EventStaffMemberDto>> ListEligibleScannersAsync(
            Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<EventStaffMemberDto>>([]);
    }

    private sealed class StubShowScheduleReader : ICatalogShowScheduleReader
    {
        public Task<ShowScheduleDto?> GetScheduleAsync(
            Guid showId, CancellationToken cancellationToken = default) =>
            Task.FromResult<ShowScheduleDto?>(new ShowScheduleDto(
                DateTime.UtcNow.AddHours(-1), DateTime.UtcNow.AddHours(1), false));
    }

    private sealed class RecordingAuditWriter : IAuditLogWriter
    {
        public List<AuditLogEntry> Entries { get; } = [];

        public Task WriteAsync(AuditLogEntry entry, CancellationToken ct = default)
        {
            Entries.Add(entry);
            return Task.CompletedTask;
        }

        public Task WriteInTransactionAsync(
            AuditLogEntry entry,
            NpgsqlConnection connection,
            NpgsqlTransaction transaction,
            CancellationToken ct = default)
        {
            Entries.Add(entry);
            return Task.CompletedTask;
        }
    }

    private sealed class AlwaysAuthenticateHandler(
        Microsoft.Extensions.Options.IOptionsMonitor<AuthenticationSchemeOptions> options,
        Microsoft.Extensions.Logging.ILoggerFactory logger,
        System.Text.Encodings.Web.UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var claims = new[]
            {
                new Claim("sub", Staff.ToString()),
                new Claim(ClaimTypes.NameIdentifier, Staff.ToString()),
                new Claim("auth_strength", "mfa"),
                new Claim(ClaimTypes.Role, "org_owner")
            };
            var identity = new ClaimsIdentity(claims, TestAuth);
            return Task.FromResult(AuthenticateResult.Success(
                new AuthenticationTicket(new ClaimsPrincipal(identity), TestAuth)));
        }
    }
}
