using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Ticketing.Infrastructure.Inbox;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Notification.Application.Interfaces;
using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Application;

/// <summary>
/// Đồng bộ hồ sơ người dùng từ Identity vào bảng mirror <c>NotificationUsers</c>.
///
/// <para><b>Vì sao event này tồn tại.</b> <see cref="NotificationService"/> đọc email và số
/// điện thoại từ <c>NotificationUsers</c> để gửi. Trước đây bảng đó chỉ được tạo và đọc —
/// KHÔNG có đường nào ghi vào. Hệ quả: mọi thông báo đi qua service đều không tìm được
/// địa chỉ, kênh Email/SMS bị bỏ qua và người dùng không nhận được gì, mà log vẫn ghi
/// "Skipped" nên nhìn như đã xử lý xong.</para>
///
/// <para><b>Upsert, không phải insert.</b> Event có thể tới nhiều lần cho cùng một user
/// (đăng ký lại, đổi email, chạy lại backfill). Ghi đè hồ sơ mới nhất và bỏ qua nếu không
/// có gì thay đổi, để consumer an toàn khi chạy lại nhiều lần.</para>
/// </summary>
public sealed class IdentityUserProfileChangedConsumer(
    INotificationDbContext context,
    IInboxRepository inbox,
    ILogger<IdentityUserProfileChangedConsumer> logger) : IOutboxMessageConsumer
{
    // Khớp với AccountService.UserProfileChangedEventType ở Identity. Các event identity.*
    // khác cũng dùng cách ghi literal ở cả hai đầu — đổi tên phải sửa cả hai cùng lúc.
    public string EventType => "identity.user_profile_changed";

    public string ConsumerName => "notification:identity-user-profile";

    public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        var payload = JsonSerializer.Deserialize<UserProfileChangedPayload>(
            message.PayloadJson, JsonOptions)
            ?? throw new InvalidOperationException(
                $"Cannot deserialize user profile payload from outbox message {message.Id}.");

        if (payload.UserId == Guid.Empty)
        {
            logger.LogWarning(
                "Outbox message {MessageId} carries no userId; skipping profile sync.", message.Id);
            return;
        }

        var email = Normalize(payload.Email);
        var phone = Normalize(payload.PhoneNumber);
        var username = Normalize(payload.Username);

        await using var transaction = context.Database.IsRelational()
            ? await context.Database.BeginTransactionAsync(ct)
            : null;
        try
        {
            var existing = await context.NotificationUsers
                .FirstOrDefaultAsync(u => u.Id == payload.UserId, ct);

            if (existing is null)
            {
                context.NotificationUsers.Add(new NotificationUser(payload.UserId, email, phone, username));
                await context.SaveChangesAsync(ct);

                logger.LogInformation(
                    "Mirrored profile for new user {UserId} (hasEmail={HasEmail}, hasPhone={HasPhone}).",
                    payload.UserId, email is not null, phone is not null);
            }
            else if (existing.Email != email
                || existing.PhoneNumber != phone
                || existing.Username != username)
            {
                existing.UpdateProfile(email, phone, username);
                await context.SaveChangesAsync(ct);

                logger.LogInformation(
                    "Updated mirrored profile for user {UserId} (hasEmail={HasEmail}, hasPhone={HasPhone}).",
                    payload.UserId, email is not null, phone is not null);
            }

            if (transaction is not null)
            {
                await inbox.MarkProcessedAsync(ConsumerName, message.Id.ToString("n"), null,
                    (NpgsqlConnection)context.Database.GetDbConnection(),
                    (NpgsqlTransaction)transaction.GetDbTransaction(), ct);
                await transaction.CommitAsync(ct);
            }
            else
            {
                await inbox.MarkProcessedAsync(ConsumerName, message.Id.ToString("n"), null, ct);
            }
        }
        catch
        {
            if (transaction is not null) await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    /// <summary>
    /// Rỗng/blank phải thành null chứ không phải chuỗi rỗng, vì <c>ResolveDeliveryChannelsAsync</c>
    /// kiểm tra bằng <c>IsNullOrWhiteSpace</c> và index email/phone không nên chứa "".
    /// </summary>
    private static string? Normalize(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private sealed record UserProfileChangedPayload(
        Guid UserId, string? Email, string? PhoneNumber, string? Username);
}
