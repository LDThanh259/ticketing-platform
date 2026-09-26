namespace Ticketing.Infrastructure.Outbox;

/// <summary>
/// Không tìm thấy consumer nào đăng ký cho event type của outbox message.
/// OutboxWorker xử lý như failure: retry đến MaxAttempts, sau đó quarantine.
/// Không có consumer = không ai được nhận event, không được đánh dấu published.
/// </summary>
public sealed class OutboxConsumerMissingException(string eventType)
    : InvalidOperationException($"No consumer registered for outbox event type '{eventType}'.");
