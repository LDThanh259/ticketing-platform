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

        // ============ Media module ============
        new SeedPermission("media.assets.read.global", "media", "global", "Read and moderate any media asset."),

        // ============ Catalog module ============
        new SeedPermission("catalog.events.create", "catalog", "organization", "Create draft events."),
        new SeedPermission("catalog.events.update", "catalog", "organization", "Update own draft events."),
        new SeedPermission("catalog.events.publish", "catalog", "organization", "Submit own events for review / publish."),
        new SeedPermission("catalog.events.cancel", "catalog", "organization", "Cancel own events."),
        new SeedPermission("catalog.events.read.own", "catalog", "organization", "Read own events in any status."),
        new SeedPermission("catalog.shows.manage", "catalog", "organization", "Create/manage shows of own events."),
        new SeedPermission("catalog.tickettypes.manage", "catalog", "organization", "Create/manage ticket types of own shows."),
        new SeedPermission("catalog.events.read.admin", "catalog", "global", "Read any event (admin review)."),
        new SeedPermission("catalog.events.approve.global", "catalog", "global", "Approve/reject any event (manual review).")
    ];

    /// <summary>Role name (Ordinal) → permission keys được gán mặc định.</summary>
    public static IReadOnlyDictionary<string, string[]> RolePermissionKeys { get; } =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["admin"] =
            [
                "identity.users.read.global",
                "identity.users.update.global",
                "identity.users.lock.global",
                "identity.users.ban.global",
                "identity.roles.manage.global",
                "identity.roles.manage.org",
                "identity.organizations.read.global",
                "identity.organizations.manage.global",
                "identity.permissions.manage.global",
                "identity.audit.read.global",
                "media.assets.read.global",
                // Catalog: admin can manage all events (org permissions are effective
                // globally for the admin role via user_roles.org_id = null assignments).
                "catalog.events.create",
                "catalog.events.update",
                "catalog.events.publish",
                "catalog.events.cancel",
                "catalog.events.read.own",
                "catalog.shows.manage",
                "catalog.tickettypes.manage",
                "catalog.events.read.admin",
                "catalog.events.approve.global"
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
                "catalog.shows.manage",
                "catalog.tickettypes.manage"
            ],
            ["customer"] = [],
            ["org_owner"] =
            [
                "identity.users.read.org",
                "identity.users.update.org",
                "identity.users.lock.org",
                "identity.roles.manage.org",
                "identity.audit.read.org"
            ],
            ["org_admin"] =
            [
                "identity.users.read.org",
                "identity.users.lock.org"
            ],
            ["org_staff"] =
            [
                "identity.users.read.org"
            ]
        };

    public static IReadOnlyList<string> PermissionKeysForRole(string roleName) =>
        RolePermissionKeys.TryGetValue(roleName, out var keys) ? keys : [];
}
