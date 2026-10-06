using System.Security.Cryptography;
using System.Text;

namespace Ticketing.Notification.Domain.Entities;

/// <summary>
/// Suy ra <see cref="NotificationEntity.Id"/> một cách TẤT ĐỊNH từ một khóa nghiệp vụ,
/// để một thông báo luôn gắn với đúng một message nguồn.
///
/// <para><b>Vì sao cần.</b> Khi một kênh gửi hỏng, <c>CreateNotificationAsync</c> ném
/// <c>NotificationDeliveryFailedException</c> để outbox retry. Nếu Id sinh bằng
/// <c>Guid.NewGuid()</c>, mỗi lần retry sẽ tạo một hàng thông báo MỚI và người dùng
/// nhận trùng nội dung mỗi vòng retry. Khoá theo Id cố định, lần retry tải lại đúng
/// hàng cũ; unique index (NotificationId, Channel) trên <c>NotificationLog</c> và
/// <see cref="NotificationEntity.HasSuccessfulLogForChannel"/> loại phần gửi trùng.</para>
///
/// <para><b>Không dùng chuỗi thô làm Id.</b> Id là vùng nhớ/danh mục của hàng; khóa nghiệp vụ
/// là chuỗi dài của bên gọi. Băm SHA-256 rồi cắt 16 byte đầu ra giữ Id đúng định dạng
/// Guid của kiểu <c>uniqueidentifier</c> trong SQL Server và <c>uuid</c> của Postgres.</para>
///
/// <para><b>Phạm vi khóa phải đủ hẹp.</b> Bên gọi chịu trách nhiệm chọn khóa phân biệt
/// được từng thông báo cần TẠO (vd <c>payment.confirmed:{messageId}:buyer</c>). Dùng lại
/// cùng khóa cho hai thông báo khác nhau sẽ khiến lần thứ hai bị coi là retry và âm thầm
/// bị bỏ qua. Đây là lỗi lập trình ở bên gọi; hệ thống coi lần gọi sau là retry, nên cần
/// test bao phủ khoá khi thêm đường gửi mới.</para>
/// </summary>
public static class NotificationDedupKey
{
    /// <summary>
    /// Băm khóa nghiệp vụ thành Id ổn định (cùng khóa → cùng Id, mọi process và mọi lần chạy).
    /// </summary>
    public static Guid ToNotificationId(string dedupKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dedupKey);

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(dedupKey));
        return new Guid(hash.AsSpan(0, 16));
    }
}