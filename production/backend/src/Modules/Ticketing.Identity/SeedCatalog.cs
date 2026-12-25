namespace Ticketing.Identity;

/// <summary>Một role mặc định trong seed (Phase 11).</summary>
public sealed record SeedRole(string Name, string Description, string Scope);

/// <summary>Một permission mặc định trong seed (Phase 11).</summary>
public sealed record SeedPermission(string Key, string Module, string Scope, string Description);

/// <summary>
/// Danh mục seed roles/permissions cho Identity module (Phase 11).
/// Là nguồn sự thật duy nhất: PostgresIdentitySeeder và InMemoryIdentitySeeder
/// đều đọc từ đây, và test kiểm tra trực tiếp danh mục này.
/// </summary>
public static class SeedCatalog
{
    public static IReadOnlyList<SeedRole> Roles { get; } =
    [
        new SeedRole("admin", "Global administrator with all global identity permissions.", "global"),
        new SeedRole("support", "Support agent with read/lock user and audit access.", "global"),
        new SeedRole("organizer", "Event organizer baseline role.", "organization"),
        new SeedRole("customer", "Customer baseline role (no identity permissions).", "organization"),
        new SeedRole("org_owner", "Organization owner with all org-scoped permissions.", "organization"),
        new SeedRole("org_admin", "Organization administrator.", "organization"),
        new SeedRole("org_staff", "Organization staff.", "organization")
    ];

    public static IReadOnlyList<SeedPermission> Permissions { get; } =
    [
        new SeedPermission("identity.users.read.global", "identity", "global", "Read any user."),
        new SeedPermission("identity.users.create.global", "identity", "global", "Create any user."),
        new SeedPermission("identity.users.read.org", "identity", "organization", "Read users in own organization."),
        new SeedPermission("identity.users.update.global", "identity", "global", "Update any user profile."),
        new SeedPermission("identity.users.update.org", "identity", "organization", "Update users in own organization."),
        new SeedPermission("identity.users.lock.global", "identity", "global", "Lock/unlock any user."),
        new SeedPermission("identity.users.lock.org", "identity", "organization", "Lock/unlock users in own organization."),
        new SeedPermission("identity.users.ban.global", "identity", "global", "Ban any user."),
        new SeedPermission("identity.roles.manage.global", "identity", "global", "Manage global roles."),
        new SeedPermission("identity.roles.manage.org", "identity", "organization", "Manage organization roles."),
        new SeedPermission("identity.organizations.read.global", "identity", "global", "Read organizations globally."),
        new SeedPermission("identity.organizations.manage.global", "identity", "global", "Create, update and disable organizations."),
        new SeedPermission("identity.permissions.manage.global", "identity", "global", "Manage permissions."),
        new SeedPermission("identity.audit.read.global", "identity", "global", "Read global audit log."),
        new SeedPermission("identity.audit.read.org", "identity", "organization", "Read audit log of own organization."),
        new SeedPermission("financial.fee-policies.manage.global", "financial", "global", "Create, validate and publish global fee policies."),
        new SeedPermission("financial.payouts.manage.global", "financial", "global", "Reconcile and confirm organizer payouts."),
        new SeedPermission("financial.payments.review.global", "financial", "global", "Review and reconcile payment exceptions."),
        new SeedPermission("financial.payments.review.org", "financial", "organization", "Query payment provider for orders of own events."),
        new SeedPermission("financial.payments.refund.global", "financial", "global", "Request refunds for payments."),
        new SeedPermission("financial.payments.confirm.manual.global", "financial", "global", "Confirm cash and bank transfer receipts."),
        new SeedPermission("financial.payments.confirm.manual.org", "financial", "organization", "Confirm receipts for own events."),
        new SeedPermission("ticketing.tickets.issue.global", "ticketing", "global", "Retry ticket issuance for paid orders."),
        new SeedPermission("ticketing.tickets.issue.org", "ticketing", "organization", "Retry ticket issuance for paid orders of own events."),

        // ============ Media module ============
        new SeedPermission("media.assets.read.global", "media", "global", "Read and moderate any media asset."),
        new SeedPermission("media.assets.read.org", "media", "organization", "List media metadata in own organization."),
        // Org-scoped, KHÔNG phải .global: đường ghi của Media hỏi quyền này với (userId, orgId)
        // lấy từ X-Organization-Id, và bộ phân quyền loại quyền global khỏi request có org ID
        // khi không có override — dùng nhầm media.assets.read.global ở đây thì mọi lần
        // tải lên đều bị từ chối.
        new SeedPermission("media.assets.upload.org", "media", "organization",
            "Upload media assets into own organization (requires active org membership)."),

        // ============ Catalog module ============
        new SeedPermission("catalog.events.create", "catalog", "organization", "Create draft events."),
        new SeedPermission("catalog.events.update", "catalog", "organization", "Update own draft events."),
        new SeedPermission("catalog.events.publish", "catalog", "organization", "Submit own events for review / publish."),
        new SeedPermission("catalog.events.cancel", "catalog", "organization", "Cancel own events."),
        new SeedPermission("catalog.events.read.own", "catalog", "organization", "Read own events in any status."),
        // Tách khỏi catalog.events.read.own vì đọc danh sách người tham dự trả PII tối thiểu
        // (email người mua) để Ban tổ chức liên hệ được. Role đọc event của tổ chức khác
        // không được mặc nhiên kéo theo quyền xem ai đã mua vé.
        new SeedPermission("catalog.events.attendees.read", "catalog", "organization",
            "Read ticket holders of own events; buyer email is masked by default."),
        new SeedPermission("catalog.events.attendees.email.read", "catalog", "organization",
            "Read full buyer emails and search attendees by email for own events."),
        new SeedPermission("catalog.events.reports.read", "catalog", "organization",
            "Read revenue/attendance reports of own events."),
        new SeedPermission("catalog.shows.manage", "catalog", "organization", "Create/manage shows of own events."),
        new SeedPermission("catalog.tickettypes.manage", "catalog", "organization", "Create/manage ticket types of own shows."),
        // Nhân sự sự kiện: chủ và quản trị BTC có quyền trên MỌI sự kiện của tổ chức, không chỉ sự
        // kiện tự tạo. Quyền cấp sự kiện thật được tính qua IEventAccessEvaluator cho từng sự kiện.
        new SeedPermission(Ticketing.Core.Contracts.EventAccess.EventPermissionMatrix.OrganizationEventsManagePermission, "catalog", "organization",
            "Manage every event of the organization on the organizer side."),
        new SeedPermission(Ticketing.Core.Contracts.EventAccess.EventPermissionMatrix.OrganizationEventStaffManagePermission, "catalog", "organization",
            "Assign and revoke event staff on every event of the organization."),
        new SeedPermission("catalog.ticketbox.import.admin", "catalog", "global", "Import Ticketbox events for active organization owners."),
        new SeedPermission("catalog.events.read.admin", "catalog", "global", "Read any event (admin review)."),
        new SeedPermission("catalog.events.approve.global", "catalog", "global", "Approve/reject any event (manual review)."),

        // ============ Admission module (Phase 9) ============
        // Cả hai đều scope organization: một người chỉ được quét vé trong tổ chức mình thuộc,
        // và phải có thêm assignment (staff, show, gate) mới quét được (D8 Option B).
        new SeedPermission("admission.checkin.execute", "admission", "organization",
            "Execute ticket check-in (still requires a staff/show/gate assignment)."),
        new SeedPermission("admission.assignment.manage", "admission", "organization",
            "Grant and revoke staff check-in assignments (Operations provisioning owner)."),
        new SeedPermission("admission.assignment.schedule.override", "admission", "organization",
            "Grant assignments outside the normal show time window; requires a reason and audit record."),
        // Ban tổ chức check-in hộ khách không có QR, ngay trên trang quản lý sự kiện. Khác
        // admission.checkin.execute: không cần assignment cổng, nhưng chỉ cho sự kiện của tổ chức
        // mình và vẫn bị chặn với vé thu hồi hoặc đã vào cổng.
        new SeedPermission("admission.checkin.manual", "admission", "organization",
            "Manually check in tickets of own events without a QR scan (organizer door desk)."),

        // ============ Notification module ============
        // Tách 3 quyền riêng, KHÔNG dùng quyền Catalog/Users/Audit hay admin tổng quét
        // làm quyền thay thế:
        //  - system: template thông báo hệ thống (bảo mật tài khoản, vận hành nền tảng).
        //    Phạm vi toàn hệ thống, chỉ admin; ban tổ chức không được đọc hay sửa.
        new SeedPermission(NotificationPermissions.SystemTemplates, "notification", "global",
            "Read and configure system notification templates (account security, platform operations)."),
        //  - event defaults: template mặc định của admin cho thông báo sự kiện, dùng làm
        //    fallback khi ban tổ chức chưa cấu hình riêng cho event.
        new SeedPermission(NotificationPermissions.EventDefaultTemplates, "notification", "global",
            "Read and configure default templates for event notifications (admin fallback)."),
        //  - event: template riêng cho event mà ban tổ chức được phép quản lý. Scope
        //    organization để đường ghi phải qua kiểm tra membership + phạm vi event.
        new SeedPermission(NotificationPermissions.EventTemplates, "notification", "organization",
            "Read and configure event notification templates for manageable events.")
    ];

    /// <summary>Role name (Ordinal) → permission keys được gán mặc định.</summary>
    public static IReadOnlyDictionary<string, string[]> RolePermissionKeys { get; } =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["admin"] =
            [
                "identity.users.read.global",
                "identity.users.create.global",
                "identity.users.update.global",
                "identity.users.lock.global",
                "identity.users.ban.global",
                "identity.roles.manage.global",
                "identity.organizations.read.global",
                "identity.organizations.manage.global",
                "identity.permissions.manage.global",
                "identity.audit.read.global",
                "media.assets.read.global",
                "catalog.events.read.admin",
                "catalog.ticketbox.import.admin",
                "catalog.events.approve.global",
                "notification.templates.system.manage",
                "notification.templates.event-defaults.manage",
                "financial.fee-policies.manage.global",
                "financial.payouts.manage.global",
                "financial.payments.review.global",
                "financial.payments.refund.global",
                "financial.payments.confirm.manual.global",
                "ticketing.tickets.issue.global"
            ],
            ["support"] =
            [
                "identity.users.read.global",
                "identity.users.lock.global",
                "identity.audit.read.global"
            ],
            ["organizer"] =
            [
                "catalog.events.create",
                "catalog.events.update",
                "catalog.events.publish",
                "catalog.events.cancel",
                "catalog.events.read.own",
                "catalog.events.attendees.read",
                "catalog.events.reports.read",
                "admission.checkin.manual",
                "financial.payments.confirm.manual.org",
                "financial.payments.review.org",
                "ticketing.tickets.issue.org",
                "catalog.shows.manage",
                "catalog.tickettypes.manage",
                "media.assets.upload.org",
                // Ban tổ chức chỉ cấu hình được template SỰ KIỆN của event mình quản lý.
                // Cố ý KHÔNG có notification.templates.system.manage /
                // .event-defaults.manage: đó là cấu hình toàn hệ thống của admin.
                "notification.templates.event.manage"
            ],
            ["customer"] = [],
            ["org_owner"] =
            [
                Ticketing.Core.Contracts.EventAccess.EventPermissionMatrix.OrganizationEventsManagePermission,
                Ticketing.Core.Contracts.EventAccess.EventPermissionMatrix.OrganizationEventStaffManagePermission,
                "identity.users.read.org",
                "identity.users.update.org",
                "identity.users.lock.org",
                "identity.roles.manage.org",
                "identity.audit.read.org",
                "media.assets.read.org",
                "admission.assignment.manage",
                "admission.assignment.schedule.override",
                "admission.checkin.manual",
                "media.assets.upload.org",
                "notification.templates.event.manage"
            ],
            ["org_admin"] =
            [
                Ticketing.Core.Contracts.EventAccess.EventPermissionMatrix.OrganizationEventsManagePermission,
                Ticketing.Core.Contracts.EventAccess.EventPermissionMatrix.OrganizationEventStaffManagePermission,
                "identity.users.read.org",
                "identity.users.lock.org",
                "media.assets.read.org",
                "admission.assignment.manage",
                "media.assets.upload.org"
            ],
            // org_staff CỐ TÌNH KHÔNG có bất kỳ quyền admission nào: role một mình KHÔNG phải
            // là quyền quét vé (D8). Cấp quyền theo role sẽ gắn cho MỌI org_staff của mọi tổ
            // chức — tức mọi nhân viên đều có thể quét vé trước khi được phân công. Thay vào
            // đó nhân viên cổng nhận quyền qua bản ghi assignment (staff, show, gate) do
            // Operations cấp bằng `admission.assignment.manage`.
            //
            // LÝ DO ĐỒNG NHẤT cho `media.assets.upload.org`: org_staff cũng KHÔNG có quyền
            // tải lên theo role. Lý do khác: đường ghi của Media là nơi rò dữ liệu (tạo asset
            // trong tổ chức bất kỳ chỉ cần gõ X-Organization-Id), nên cấp theo role đồng loạt
            // là hàng rào yếu nhất. Nhân viên cần tải lên thì org_admin cấp riêng cho user qua
            // `user_permissions` org-scoped (bước 6 của AuthorizationDecisionService) — lúc đó
            // membership vẫn được kiểm, và việc thu hồi có hiệu lực ngay.
            ["org_staff"] =
            [
                "identity.users.read.org"
            ]
        };

    public static IReadOnlyList<string> PermissionKeysForRole(string roleName) =>
        RolePermissionKeys.TryGetValue(roleName, out var keys) ? keys : [];
}
