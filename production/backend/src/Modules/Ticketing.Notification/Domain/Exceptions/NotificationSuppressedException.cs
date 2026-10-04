using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;

namespace Ticketing.Notification.Domain.Exceptions;

/// <summary>
/// Người quản trị đã cấu hình notification key này và CHỦ ĐỘNG tắt gửi.
/// Đây là quyết định có chủ ý, không phải lỗi: hệ thống không gửi key đó và không tự
/// rơi xuống template mặc định của tầng dưới.
///
/// Consumer gọi từ outbox PHẢI bắt exception này và coi như đã xử lý xong —
/// nếu để lọt, worker sẽ retry vô ích rồi quarantine một message vốn chỉ bị bỏ qua.
/// </summary>
public sealed class NotificationSuppressedException(string notificationKey)
    : DomainException(
        BusinessErrorCodes.NotificationSuppressed,
        $"Notification '{notificationKey}' is disabled by configuration; not sending.")
{
    public string NotificationKey { get; } = notificationKey;
}