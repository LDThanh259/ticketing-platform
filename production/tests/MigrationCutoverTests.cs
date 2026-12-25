using System.Reflection;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Ticketing.Identity;
using Ticketing.Identity.Application;
using Ticketing.Identity.Infrastructure;
using Ticketing.Identity.Infrastructure.Persistence.Migrations;
using Ticketing.Media.Application;
using Ticketing.Core.Resources;
using Xunit;

public class SeedCatalogTests
{
    [Fact]
    public void Roles_ContainsExpectedSeedSet()
    {
        Assert.Equal(
            new[] { "admin", "customer", "org_admin", "org_owner", "org_staff", "organizer", "support" },
            SeedCatalog.Roles.Select(r => r.Name).OrderBy(n => n, StringComparer.Ordinal));
    }

    [Fact]
    public void Permissions_ContainExpectedKeys()
    {
        var keys = SeedCatalog.Permissions.Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
        Assert.Equal(49, keys.Count); // 15 identity + 7 finance + 2 ticketing + 3 media + 15 catalog + 4 admission + 3 notification
        foreach (var expected in new[]
                 {
                     "identity.users.read.global", "identity.users.read.org", "identity.users.create.global",
                     "identity.users.update.global", "identity.users.update.org",
                     "identity.users.lock.global", "identity.users.lock.org",
                     "identity.users.ban.global",
                     "identity.roles.manage.global", "identity.roles.manage.org",
                     "identity.organizations.read.global", "identity.organizations.manage.global",
                     "identity.permissions.manage.global",
                     "identity.audit.read.global", "identity.audit.read.org",
                     // Media module
                     "media.assets.read.global", "media.assets.read.org", "media.assets.upload.org",
                     // Catalog module
                     "catalog.events.create", "catalog.events.update",
                     "catalog.events.publish", "catalog.events.cancel",
                     "catalog.events.read.own", "catalog.shows.manage",
                     "catalog.tickettypes.manage",
                     "catalog.ticketbox.import.admin", "catalog.events.read.admin", "catalog.events.approve.global",
                     // Nhân sự sự kiện: chủ/quản trị BTC trên mọi sự kiện của tổ chức.
                     "catalog.events.manage.org", "catalog.event_staff.manage.org",
                     // Organizer Center: quyền đọc PII người tham dự và quyền đọc báo cáo —
                     // tách khỏi catalog.events.read.own vì nhạy cảm khác nhau.
                     "catalog.events.attendees.read", "catalog.events.attendees.email.read", "catalog.events.reports.read",
                     // Admission module (Phase 9)
                     "admission.checkin.execute", "admission.assignment.manage",
                     "admission.assignment.schedule.override", "admission.checkin.manual",
                     // Notification — mỗi phạm vi cấu hình một mã riêng, tách bạch với
                     // Catalog/Users/Audit và không dùng chung quyền admin tổng quát.
                     NotificationPermissions.SystemTemplates,
                     NotificationPermissions.EventDefaultTemplates,
                     NotificationPermissions.EventTemplates,
                     "financial.fee-policies.manage.global", "financial.payouts.manage.global",
                     "financial.payments.review.global", "financial.payments.review.org",
                     "financial.payments.refund.global", "financial.payments.confirm.manual.global",
                     "financial.payments.confirm.manual.org",
                     "ticketing.tickets.issue.global", "ticketing.tickets.issue.org"
                 })
        {
            Assert.Contains(expected, keys);
        }
    }

    [Fact]
    public void AdminRole_HasAllGlobalPermissions()
    {
        var globalKeys = SeedCatalog.Permissions.Where(p => p.Scope == "global").Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
        Assert.True(globalKeys.SetEquals(SeedCatalog.PermissionKeysForRole("admin")), "admin role permission set mismatch");
        foreach (var g in globalKeys)
        {
            Assert.Contains(g, SeedCatalog.PermissionKeysForRole("admin"));
        }
    }

    [Fact]
    public void SupportRole_HasReadLockAudit()
    {
        Assert.Equal(
            new[] { "identity.users.read.global", "identity.users.lock.global", "identity.audit.read.global" },
            SeedCatalog.PermissionKeysForRole("support"));
    }

    [Fact]
    public void CustomerAndOrganizerRoles_HaveNoIdentityPermissions()
    {
        Assert.Empty(SeedCatalog.PermissionKeysForRole("customer"));
        // Organizer có catalog permissions nhưng KHÔNG có identity permissions
        Assert.Empty(SeedCatalog.PermissionKeysForRole("organizer").Where(k => k.StartsWith("identity.", StringComparison.Ordinal)));
        Assert.Equal(
            new[] { "catalog.events.create", "catalog.events.update", "catalog.events.publish",
                    "catalog.events.cancel", "catalog.events.read.own",
                    "catalog.events.attendees.read", "catalog.events.reports.read",
                    "admission.checkin.manual",
                    "financial.payments.confirm.manual.org", "financial.payments.review.org",
                    "ticketing.tickets.issue.org",
                    "catalog.shows.manage",
                    "catalog.tickettypes.manage", "media.assets.upload.org",
                    // Cấu hình thông báo riêng cho event mình quản lý. Chỉ mã ORG-SCOPED
                    // này — organizer cố ý KHÔNG có hai mã global của admin
                    // (xem NotificationTemplatePermissions_AreSplitBetweenAdminAndOrganizer).
                    NotificationPermissions.EventTemplates },
            SeedCatalog.PermissionKeysForRole("organizer"));
        Assert.All(
            new[] { "financial.payments.confirm.manual.org", "financial.payments.review.org" },
            key => Assert.Equal("organization", SeedCatalog.Permissions.Single(permission => permission.Key == key).Scope));
    }

    [Fact]
    public void NotificationTemplatePermissions_AreSplitBetweenAdminAndOrganizer()
    {
        // Ba mã riêng cho module Notification, mỗi phạm vi một mã — không tái dùng quyền
        // Catalog/Users/Audit hay quyền admin tổng quát làm quyền thay thế.
        var permissions = SeedCatalog.Permissions
            .Where(p => p.Key.StartsWith("notification.templates.", StringComparison.Ordinal))
            .ToDictionary(p => p.Key, p => p.Scope, StringComparer.Ordinal);

        Assert.Equal(
            new[]
            {
                NotificationPermissions.SystemTemplates,        // global
                NotificationPermissions.EventDefaultTemplates,  // global
                NotificationPermissions.EventTemplates,         // organization
            }.OrderBy(k => k, StringComparer.Ordinal).ToArray(),
            permissions.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray());

        Assert.Equal("global", permissions[NotificationPermissions.SystemTemplates]);
        Assert.Equal("global", permissions[NotificationPermissions.EventDefaultTemplates]);
        // Org-scoped là bắt buộc: AuthorizationDecisionService loại quyền global khỏi
        // request mang X-Organization-Id, nên khai .global thì mọi lần cấu hình theo tổ
        // chức sẽ bị từ chối.
        Assert.Equal("organization", permissions[NotificationPermissions.EventTemplates]);

        // Admin sở hữu cấu hình toàn hệ thống.
        Assert.Contains(NotificationPermissions.SystemTemplates, SeedCatalog.PermissionKeysForRole("admin"));
        Assert.Contains(NotificationPermissions.EventDefaultTemplates, SeedCatalog.PermissionKeysForRole("admin"));

        // Ban tổ chức KHÔNG được chạm vào hai mã global — đó là cấu hình của admin.
        Assert.DoesNotContain(NotificationPermissions.SystemTemplates, SeedCatalog.PermissionKeysForRole("organizer"));
        Assert.DoesNotContain(NotificationPermissions.EventDefaultTemplates, SeedCatalog.PermissionKeysForRole("organizer"));
        Assert.DoesNotContain(NotificationPermissions.SystemTemplates, SeedCatalog.PermissionKeysForRole("org_owner"));
        Assert.DoesNotContain(NotificationPermissions.EventDefaultTemplates, SeedCatalog.PermissionKeysForRole("org_owner"));
        Assert.Contains(NotificationPermissions.EventTemplates, SeedCatalog.PermissionKeysForRole("organizer"));
        Assert.Contains(NotificationPermissions.EventTemplates, SeedCatalog.PermissionKeysForRole("org_owner"));
        // Người mua vé không có mảng cấu hình nào.
        Assert.Empty(SeedCatalog.PermissionKeysForRole("customer"));
    }

    [Fact]
    public void OrgRoles_HaveExpectedOrgPermissions()
    {
        // org_owner: org-scoped IDENTITY permissions, quản lý phân công và ngoại lệ giờ diễn,
        // cùng quyền đọc/tải lên media trong tổ chức.
        Assert.Equal(
            new[] { "catalog.events.manage.org", "catalog.event_staff.manage.org",
                    "identity.users.read.org", "identity.users.update.org", "identity.users.lock.org",
                    "identity.roles.manage.org", "identity.audit.read.org", "media.assets.read.org",
                    "admission.assignment.manage",
                    "admission.assignment.schedule.override",
                    "admission.checkin.manual",
                    "media.assets.upload.org", NotificationPermissions.EventTemplates },
            SeedCatalog.PermissionKeysForRole("org_owner"));
        Assert.Equal(
            new[] { "catalog.events.manage.org", "catalog.event_staff.manage.org",
                    "identity.users.read.org", "identity.users.lock.org", "media.assets.read.org",
                    "admission.assignment.manage",
                    "media.assets.upload.org" },
            SeedCatalog.PermissionKeysForRole("org_admin"));
        // org_staff KHÔNG có quyền admission nào: role một mình không phải quyền quét vé (D8).
        // Cũng KHÔNG có media.assets.upload.org — đường ghi của Media là nơi rò dữ liệu
        // (tạo asset trong tổ chức bất kỳ chỉ cần gõ X-Organization-Id), nên cấp đồng loạt
        // theo role là hàng rào yếu nhất; org_admin cấp riêng qua user_permissions org-scoped.
        Assert.Equal(new[] { "identity.users.read.org" }, SeedCatalog.PermissionKeysForRole("org_staff"));
    }

    [Fact]
    public void MediaUploadPermission_IsOrganizationScoped_AndGrantedByRole()
    {
        // Org-scoped là bắt buộc: bộ phân quyền loại quyền global khỏi request mang org ID
        // khi không có override, nên khai .global ở đây là mọi lần tải lên đều bị từ chối.
        var upload = Assert.Single(
            SeedCatalog.Permissions.Where(p => p.Key == MediaPermissions.UploadOrg));
        Assert.Equal("media", upload.Module);
        Assert.Equal("organization", upload.Scope);

        // Được cấp cho các vai trò được phép tải lên theo chính sách sản phẩm.
        Assert.Contains(MediaPermissions.UploadOrg, SeedCatalog.PermissionKeysForRole("organizer"));
        Assert.Contains(MediaPermissions.UploadOrg, SeedCatalog.PermissionKeysForRole("org_owner"));
        Assert.Contains(MediaPermissions.UploadOrg, SeedCatalog.PermissionKeysForRole("org_admin"));
        // KHÔNG: customer, và org_staff (xem ghi chú ở OrgRoles_HaveExpectedOrgPermissions).
        Assert.DoesNotContain(MediaPermissions.UploadOrg, SeedCatalog.PermissionKeysForRole("customer"));
        Assert.DoesNotContain(MediaPermissions.UploadOrg, SeedCatalog.PermissionKeysForRole("org_staff"));
        // admin/support chỉ có quyền global — không đủ để qua đường ghi org-scoped.
        Assert.DoesNotContain(MediaPermissions.UploadOrg, SeedCatalog.PermissionKeysForRole("admin"));
        Assert.DoesNotContain(MediaPermissions.UploadOrg, SeedCatalog.PermissionKeysForRole("support"));
    }

    [Fact]
    public void NoRoleGrantsCheckInExecuteDirectly()
    {
        // Quyền quét vé chỉ đến từ bảng assignment của Admission, KHÔNG cấp theo role. Nếu sau này
        // có role nào chứa `admission.checkin.execute`, mọi người mang role đó sẽ quét được vé
        // của mọi show — đúng cái lỗi D8 nói phải tránh.
        Assert.Empty(SeedCatalog.RolePermissionKeys
            .Where(kv => kv.Key != "admin")
            .SelectMany(kv => kv.Value)
            .Where(k => k == "admission.checkin.execute"));
    }
}

public class IdentitySeederTests
{
    [Fact]
    public async Task InMemorySeeder_IsIdempotent_AndSeedsExpectedGraph()
    {
        var store = new InMemoryRbacStore();
        var roles = new InMemoryRoleService(store);
        var permissions = new InMemoryPermissionService(store);
        var seeder = new InMemoryIdentitySeeder(store, roles, permissions);

        await seeder.SeedAsync();
        await seeder.SeedAsync(); // lần 2 phải là no-op

        Assert.Equal(7, store.Roles.Count);
        // 15 identity + 7 finance + 2 ticketing + 3 media + 13 catalog + 4 admission + 3 notification = 47
        Assert.Equal(49, store.Permissions.Count);
        Assert.Equal(7, store.Roles.Values.Count(r => r.IsSystem));
        // admin 22 + support 3 + organizer 15 + org_owner 11 + org_admin 5 + org_staff 1 = 57
        // (notification: admin nhận 2 mã global, organizer/org_owner nhận 1 mã org-scoped)
        Assert.Equal(61, store.RolePermissions.Values.Sum(set => set.Count));
    }
}

public class BootstrapAdminTests
{
    private static (InMemoryRbacStore Rbac, InMemoryUserStore Users, InMemoryUserRoleService UserRoles, InMemoryBootstrapAdminService Bootstrap) Create(bool withEmail)
    {
        var rbac = new InMemoryRbacStore();
        var users = new InMemoryUserStore(rbac);
        var roles = new InMemoryRoleService(rbac);
        var permissions = new InMemoryPermissionService(rbac);
        var seeder = new InMemoryIdentitySeeder(rbac, roles, permissions);
        seeder.SeedAsync().GetAwaiter().GetResult();
        var userRoles = new InMemoryUserRoleService(rbac);
        var options = new TicketingIdentityOptions { BootstrapAdminEmail = withEmail ? "admin@example.com" : null };
        var bootstrap = new InMemoryBootstrapAdminService(rbac, users, userRoles, options);
        return (rbac, users, userRoles, bootstrap);
    }

    [Fact]
    public async Task Bootstrap_IsIdempotent_AndCreatesSingleAdmin()
    {
        var (rbac, users, userRoles, bootstrap) = Create(withEmail: true);

        await bootstrap.BootstrapAsync();
        await bootstrap.BootstrapAsync(); // giả lập 2 pod / restart

        var admin = Assert.Single(users.Users.Values, u => u.Email == "admin@example.com");
        Assert.Equal("active", admin.Status);
        Assert.Equal(admin.Id.ToString(), admin.ExternalSubject);

        var adminRole = rbac.Roles.Values.Single(r => r.Name == "admin");
        var assigned = await userRoles.GetRoleIdsAsync(admin.Id, null);
        Assert.Equal(1, assigned.Count(r => r == adminRole.Id));
    }

    [Fact]
    public async Task Bootstrap_AdoptsExistingUserByEmail_WhenSubjectMissing()
    {
        var (rbac, users, userRoles, bootstrap) = Create(withEmail: true);
        var existingId = Guid.NewGuid();
        users.Seed(existingId, "active", externalSubject: null, email: "admin@example.com", displayName: "old admin");

        await bootstrap.BootstrapAsync();

        var admin = Assert.Single(users.Users.Values, u => u.Email == "admin@example.com");
        Assert.Equal(existingId, admin.Id);
        Assert.Equal(existingId.ToString(), admin.ExternalSubject);

        var adminRole = rbac.Roles.Values.Single(r => r.Name == "admin");
        Assert.Contains(adminRole.Id, await userRoles.GetRoleIdsAsync(existingId, null));
    }

    [Fact]
    public async Task Bootstrap_PreservesExistingExternalSubject_WhenAdoptingByEmail()
    {
        var (_, users, _, bootstrap) = Create(withEmail: true);
        var existingId = Guid.NewGuid();
        users.Seed(existingId, "active", externalSubject: "oidc-provider-subject", email: "admin@example.com", displayName: "existing admin");

        await bootstrap.BootstrapAsync();

        var admin = Assert.Single(users.Users.Values, u => u.Email == "admin@example.com");
        Assert.Equal(existingId, admin.Id);
        Assert.Equal("oidc-provider-subject", admin.ExternalSubject);
    }

    [Fact]
    public async Task Bootstrap_WithoutConfiguredEmail_IsNoOp()
    {
        var (_, users, _, bootstrap) = Create(withEmail: false);

        await bootstrap.BootstrapAsync();

        Assert.Empty(users.Users);
    }
}

public class CutoverTests
{
    [Fact]
    public async Task InMemoryCutoverStateStore_MarksExactlyOnce()
    {
        var store = new InMemoryCutoverStateStore();

        Assert.False(await store.IsCompletedAsync("k"));
        Assert.True(await store.TryMarkCompletedAsync("k"));
        Assert.False(await store.TryMarkCompletedAsync("k"));
        Assert.True(await store.IsCompletedAsync("k"));
    }

    [Fact]
    public async Task LegacyInvalidation_RevokesNonOidcSessions_ExactlyOnce()
    {
        var sessions = new InMemorySessionStore();
        var userId = Guid.NewGuid();
        await sessions.SaveAsync(new SessionData { SessionId = "oidc-1", UserId = userId, AuthStrength = "oidc", ExpiresAt = DateTimeOffset.UtcNow.AddHours(1) });
        await sessions.SaveAsync(new SessionData { SessionId = "guest-1", GuestId = Guid.NewGuid(), AuthStrength = "guest", ExpiresAt = DateTimeOffset.UtcNow.AddHours(1) });
        await sessions.SaveAsync(new SessionData { SessionId = "legacy-1", GuestId = Guid.NewGuid(), AuthStrength = "none", ExpiresAt = DateTimeOffset.UtcNow.AddHours(1) });

        var state = new InMemoryCutoverStateStore();
        var job = new InMemoryLegacySessionInvalidationJob(
            sessions, state, new TicketingIdentityOptions { InvalidateLegacySessionsOnStartup = true });

        await job.RunAsync();

        Assert.Null(await sessions.GetAsync("guest-1"));
        Assert.Null(await sessions.GetAsync("legacy-1"));
        Assert.NotNull(await sessions.GetAsync("oidc-1"));
        Assert.True(await state.IsCompletedAsync(InMemoryLegacySessionInvalidationJob.CutoverKey));

        // Lần 2 (restart): đã có record cutover_state → không revoke gì thêm.
        await job.RunAsync();
        Assert.NotNull(await sessions.GetAsync("oidc-1"));
    }

    [Fact]
    public async Task LegacyInvalidation_Disabled_IsNoOp()
    {
        var sessions = new InMemorySessionStore();
        await sessions.SaveAsync(new SessionData { SessionId = "guest-1", GuestId = Guid.NewGuid(), AuthStrength = "guest", ExpiresAt = DateTimeOffset.UtcNow.AddHours(1) });
        var state = new InMemoryCutoverStateStore();
        var job = new InMemoryLegacySessionInvalidationJob(sessions, state, new TicketingIdentityOptions());

        await job.RunAsync();

        Assert.NotNull(await sessions.GetAsync("guest-1"));
        Assert.False(await state.IsCompletedAsync(InMemoryLegacySessionInvalidationJob.CutoverKey));
    }
}

public class MigrationTests
{
    [Fact]
    public void AddCutoverState_CreatesCutoverTable_AndBackfillsUsers()
    {
        var migration = new AddCutoverState();
        var builder = new MigrationBuilder("Npgsql");
        var up = typeof(AddCutoverState).GetMethod("Up", BindingFlags.Instance | BindingFlags.NonPublic)
                 ?? throw new InvalidOperationException("AddCutoverState.Up not found.");
        up.Invoke(migration, new object[] { builder });

        Assert.Contains(builder.Operations, op => op is CreateTableOperation { Name: "cutover_state" });
        var sql = string.Join("\n", builder.Operations.OfType<SqlOperation>().Select(s => s.Sql));
        Assert.Contains("status = 'active'", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("external_subject", sql, StringComparison.OrdinalIgnoreCase);
    }
}
