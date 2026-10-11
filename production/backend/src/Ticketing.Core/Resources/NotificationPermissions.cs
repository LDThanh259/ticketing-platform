namespace Ticketing.Core.Resources;

/// <summary>
/// Mã quyền của module Notification. Khai báo ở shared kernel để seed catalog
/// (<c>SeedCatalog</c>) và API kiểm tra quyền dùng CHUNG một hằng số — không thể lệch.
/// </summary>
public static class NotificationPermissions
{
    /// <summary>Đọc/cài đặt template thông báo hệ thống. Phạm vi toàn hệ thống, chỉ admin.</summary>
    public const string SystemTemplates = "notification.templates.system.manage";

    /// <summary>Đọc/cài đặt template mặc định của admin cho thông báo sự kiện.</summary>
    public const string EventDefaultTemplates = "notification.templates.event-defaults.manage";

    /// <summary>Đọc/cài đặt template thông báo sự kiện cho event trong phạm vi được quản lý.</summary>
    public const string EventTemplates = "notification.templates.event.manage";

    /// <summary>OAuth scope required by service principals to push internal SignalR messages.</summary>
    public const string InternalSend = "notification.internal.send";
}
