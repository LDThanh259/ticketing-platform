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

    public const string GenericRequestRetry30Seconds = "notification.generic-request.retry.30s";
    public const string GenericRequestRetry2Minutes = "notification.generic-request.retry.2m";
    public const string GenericRequestRetry10Minutes = "notification.generic-request.retry.10m";

    public static string? GetGenericRequestRetryQueue(int attempt) => attempt switch
    {
        1 => GenericRequestRetry30Seconds,
        2 => GenericRequestRetry2Minutes,
        3 => GenericRequestRetry10Minutes,
        _ => null
    };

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

        await DeclareRetryQueueAsync(channel, GenericRequestRetry30Seconds, 30_000, cancellationToken);
        await DeclareRetryQueueAsync(channel, GenericRequestRetry2Minutes, 120_000, cancellationToken);
        await DeclareRetryQueueAsync(channel, GenericRequestRetry10Minutes, 600_000, cancellationToken);
    }

    private static async Task DeclareRetryQueueAsync(
        IChannel channel,
        string queue,
        int delayMilliseconds,
        CancellationToken cancellationToken)
    {
        await channel.QueueDeclareAsync(
            queue: queue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: new Dictionary<string, object?>
            {
                ["x-message-ttl"] = delayMilliseconds,
                ["x-dead-letter-exchange"] = string.Empty,
                ["x-dead-letter-routing-key"] = GenericRequest
            },
            cancellationToken: cancellationToken);
    }
}
