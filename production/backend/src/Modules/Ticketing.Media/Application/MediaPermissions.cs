namespace Ticketing.Media.Application;

/// <summary>
/// Khóa quyền của Media. Khớp với <c>SeedCatalog</c> của Identity (khai báo scope tại đó) —
/// đổi tên ở đây mà không đổi bên kia thì quyền không bao giờ khớp và endpoint chết lặng lẽ.
/// </summary>
public static class MediaPermissions
{
    /// <summary>Liệt kê metadata media của tổ chức đang chọn.</summary>
    public const string ReadOrg = "media.assets.read.org";
    /// <summary>Đọc và quản lý mọi asset của tổ chức. Scope: <c>global</c>.</summary>
    public const string ReadGlobal = "media.assets.read.global";

    /// <summary>
    /// Tải lên asset trong tổ chức đang hành động. Scope: <c>organization</c>.
    ///
    /// <para>Phải là org-scoped, KHÔNG dùng lại <see cref="ReadGlobal"/>: đó là quyền đọc
    /// toàn cục, và bộ phân quyền loại quyền global khỏi request mang org ID khi không có
    /// override (<c>Identity:GlobalPermissionOverrides</c> mặc định rỗng) — dùng nó ở
    /// đường ghi sẽ chết lặng lẽ.</para>
    /// </summary>
    public const string UploadOrg = "media.assets.upload.org";
}
