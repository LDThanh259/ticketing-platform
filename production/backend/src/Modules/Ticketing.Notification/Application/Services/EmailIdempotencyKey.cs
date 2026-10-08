using System.Security.Cryptography;
using System.Text;
using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Application.Services;

/// <summary>Stable UUIDv4 keys accepted by the transactional email provider.</summary>
public static class EmailIdempotencyKey
{
    public static string ForNotification(Guid notificationId)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(notificationId.ToString("N")));
        var chars = Convert.ToHexString(hash.AsSpan(0, 16)).ToLowerInvariant().ToCharArray();
        chars[12] = '4';
        chars[16] = "89ab"[Convert.ToInt32(chars[16].ToString(), 16) & 0x3];
        var value = new string(chars);
        return $"{value[..8]}-{value[8..12]}-{value[12..16]}-{value[16..20]}-{value[20..32]}";
    }

    public static string ForMessage(string consumerName, Guid messageId) =>
        ForNotification(NotificationDedupKey.ToNotificationId($"{consumerName}:{messageId:N}"));
}
