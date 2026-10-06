namespace Ticketing.Infrastructure.RabbitMq;

using RabbitMQ.Client;

/// <summary>
/// Tên queue RabbitMQ dùng chung cho toàn bộ modules.
/// </summary>
public static class NotificationQueues
{
    /// <summary>
    /// Queue nhận yêu cầu gửi thông báo chung từ các module khác.
    /// Payload: <see cref="Ticketing.Infrastructure.RabbitMq.Messages.GenericNotificationRequest"/>.
    /// </summary>
    public const string GenericRequest = "notification.generic-request";

    /// <summary>
    /// Dead-letter queue của <see cref="GenericRequest"/>.
    ///
    /// <para>Worker chuyển message lỗi bằng publish-confirm trước khi ACK message gốc,
    /// nên DLQ không phụ thuộc dead-letter arguments làm thay đổi cấu hình queue cũ.</para>
    /// </summary>
    public const string GenericRequestDeadLetter = "notification.generic-request.dlq";

    public static async Task DeclareGenericRequestQueuesAsync(
        IChannel channel,
        CancellationToken cancellationToken = default)
    {
        await channel.QueueDeclareAsync(
            queue: GenericRequestDeadLetter,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null,
            cancellationToken: cancellationToken);
        await channel.QueueDeclareAsync(
            queue: GenericRequest,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null,
            cancellationToken: cancellationToken);
    }
}
