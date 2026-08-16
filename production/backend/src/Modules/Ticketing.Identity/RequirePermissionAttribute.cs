namespace Ticketing.Identity;

/// <summary>
/// Khai báo permission cần thiết cho endpoint, ví dụ:
/// [RequirePermission("identity.users.lock.global")]
/// Được đọc bởi PermissionAuthorizationHandler khi policy "RequirePermission" kích hoạt.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class RequirePermissionAttribute : Attribute
{
    public string Permission { get; }

    public RequirePermissionAttribute(string permission) => Permission = permission;
}