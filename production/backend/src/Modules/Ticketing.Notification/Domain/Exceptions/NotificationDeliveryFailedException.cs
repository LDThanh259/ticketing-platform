using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.Notification.Domain.Entities;
using Ticketing.Infrastructure.Outbox;

namespace Ticketing.Notification.Domain.Exceptions;

/// <summary>
/// Ít nhất một kênh gửi HỎNG (provider lỗi), không phải kênh bị bỏ qua có chủ ý.
///
/// <para><b>Vì sao phải ném ra ngoài.</b> Trước đây <c>DispatchAsync</c> nuốt exception
/// của provider và ghi log <c>Failed</c> rồi trả về bình thường. Caller ở tầng outbox
/// (booking consumer, generic worker) vì thế coi message là đã xử lý xong và ACK —
/// hạ tầng có retry/DLQ nhưng không bao giờ được dùng, nên một lỗi Brevo/FCM tạm thời
/// biến thành lần gửi thất bại cuối cùng.</para>
///
/// <para><b>Retry không tạo thông báo trùng.</b> Khi ném, thông báo ĐÃ được commit kèm
/// log <c>Failed</c>. Lần retry gọi lại <c>CreateNotificationAsync</c> với CÙNG
/// <c>dedupKey</c> nên nhận lại đúng notification cũ; <c>DispatchAsync</c> bỏ qua kênh
/// đã có log <c>Success</c> và chỉ gửi lại kênh đang hỏng.</para>
///
/// <para><b>Khác với <see cref="NotificationSuppressedException"/>.</b> Kênh bị bỏ qua
/// (thiếu email/số điện thoại, không có token thiết bị) ghi log <c>Skipped</c> và KHÔNG
/// ném — không có gì để retry và retry sẽ lặp vô ích tới khi bị quarantine.</para>
/// </summary>
public sealed class NotificationDeliveryFailedException(
    Guid notificationId,
    IReadOnlyList<NotificationChannel> failedChannels,
    IReadOnlyDictionary<NotificationChannel, string> errors,
    bool isPermanent = false)
    : DomainException(
        BusinessErrorCodes.NotificationSendFailed,
        $"Notification {notificationId} failed on channel(s): "
        + $"{string.Join(", ", failedChannels)}.") , IOutboxFailureClassification
{
    public Guid NotificationId { get; } = notificationId;

    /// <summary>Kênh hỏng lần này. Kênh đã gửi thành công không nằm trong danh sách.</summary>
    public IReadOnlyList<NotificationChannel> FailedChannels { get; } = failedChannels;

    /// <summary>Thông điệp lỗi theo kênh, để log chẩn đoán không phải mở lại stack trace.</summary>
    public IReadOnlyDictionary<NotificationChannel, string> Errors { get; } = errors;
    public bool IsPermanent { get; } = isPermanent;
    public string FailureMessage => string.Join("; ", Errors.Select(error => $"{error.Key}: {error.Value}"));
}
