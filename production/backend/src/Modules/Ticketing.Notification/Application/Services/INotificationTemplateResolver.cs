using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Application.Services;

/// <summary>Nguồn cấu hình đang có hiệu lực cho một notification key.</summary>
public enum NotificationTemplateSource
{
    /// <summary>Cấu hình riêng của ban tổ chức cho đúng event.</summary>
    EventSpecific = 0,
    /// <summary>Template mặc định của admin cho thông báo sự kiện.</summary>
    EventDefault = 1,
    /// <summary>Cấu hình toàn hệ thống cho thông báo hệ thống.</summary>
    System = 2
}

/// <summary>
/// Kết quả resolve template tại thời điểm dispatch.
/// <para><see cref="Suppressed"/> = người quản trị ĐÃ cấu hình key này và chủ động tắt gửi.
/// Đây là lựa chọn có chủ ý: hệ thống KHÔNG gửi key đó và KHÔNG rơi xuống template
/// mặc định của tầng dưới.</para>
/// </summary>
public sealed record NotificationTemplateResolution(
    NotificationTemplate? Template,
    NotificationTemplateSource? Source,
    bool Suppressed)
{
    public static NotificationTemplateResolution FromTemplate(
        NotificationTemplate template, NotificationTemplateSource source) =>
        new(template, source, Suppressed: false);

    public static readonly NotificationTemplateResolution SuppressedByConfig =
        new(null, null, Suppressed: true);

    /// <summary>Không có cấu hình hợp lệ ở bất kỳ tầng nào — caller dùng fallback.</summary>
    public static readonly NotificationTemplateResolution None =
        new(null, null, Suppressed: false);
}

/// <summary>
/// Chọn template theo phạm vi tại thời điểm dispatch. Luôn đọc từ DB — không tin
/// template key/nội dung do client gửi lên trong request.
///
/// <para>Thông báo sự kiện (<c>eventId != null</c>): template riêng của ban tổ chức cho
/// đúng event → template mặc định của admin → cơ chế fallback. Template hệ thống KHÔNG
/// nằm trong chuỗi này.</para>
///
/// <para>Thông báo hệ thống (<c>eventId == null</c>): CHỉ đọc cấu hình hệ thống do admin
/// quản lý. Template sự kiện không bao giờ áp dụng cho thông báo hệ thống và ngược lại.</para>
/// </summary>
public interface INotificationTemplateResolver
{
    Task<NotificationTemplateResolution> ResolveAsync(
        string notificationKey,
        Guid? eventId,
        CancellationToken cancellationToken = default);
}