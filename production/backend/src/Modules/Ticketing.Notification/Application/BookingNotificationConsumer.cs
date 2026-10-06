using System.Globalization;
using System.Text.Json;
using Ticketing.Core.Contracts;
using Ticketing.Core.Money;
using Ticketing.Core.Resources;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Notification.Application.Services;
using Ticketing.Notification.Domain.Entities;
using Ticketing.Notification.Domain.Exceptions;

namespace Ticketing.Notification.Application;

/// <summary>
/// Gửi thông báo cho người mua khi order chuyển sang Paid (vé đã phát) — booking thành công.
///
/// <para><b>Vì sao đi qua outbox.</b> PaymentSettlementService ghi message TRONG transaction
/// thanh toán; consumer chạy ở scope riêng sau khi commit. Lỗi gửi thông báo vì thế không thể
/// làm sai trạng thái booking/thanh toán — worker retry theo backoff sẵn có. Idempotency do
/// <c>RoutingOutboxPublisher</c> + inbox khoá theo (consumer, messageId): booking bị retry
/// hoặc xử lý lại không gửi trùng.</para>
///
/// <para><b>Dữ liệu lấy từ đâu.</b> Payload outbox chỉ mang định danh (orderId). Người nhận,
/// sự kiện, suất diễn, số vé và tiền đọc lại từ DB qua contract — không có gì đến từ client.</para>
/// </summary>
public sealed class BookingSucceededNotificationConsumer(
    INotificationService notifications,
    IBookingOrderReader orders,
    ICatalogEventReader events,
    ICatalogShowScheduleReader schedule,
    ILogger<BookingSucceededNotificationConsumer> logger)
    : IOutboxMessageConsumer
{
    public string EventType => "payment.confirmed";

    public string ConsumerName => "notification:booking-succeeded";

    public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        var orderId = BookingOutboxPayload.ReadOrderId(message);
        var context = await BookingNotificationContext.LoadAsync(orders, events, schedule, orderId, ct, logger);

        if (context is null)
        {
            return;
        }

        await BookingNotificationContext.SendAsync(
            notifications, context,
            NotificationTemplateConstants.BookingSucceeded,
            NotificationType.Order,
            extra: BookingOutboxPayload.EmptyExtras,
            dedupKey: $"{ConsumerName}:{message.Id}",
            logger, ct);
    }
}

/// <summary>
/// Tiền đã về nhưng hàng không còn bán được (sự kiện bị hủy, đơn hết hạn): order chuyển sang
/// chờ hoàn tiền. Người mua cần biết ngay thay vì chờ.
/// </summary>
public sealed class BookingFailedNotificationConsumer(
    INotificationService notifications,
    IBookingOrderReader orders,
    ICatalogEventReader events,
    ICatalogShowScheduleReader schedule,
    ILogger<BookingFailedNotificationConsumer> logger)
    : IOutboxMessageConsumer
{
    public string EventType => "payment.late_success_refund_pending";

    public string ConsumerName => "notification:booking-failed";

    public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        var orderId = BookingOutboxPayload.ReadOrderId(message);
        var context = await BookingNotificationContext.LoadAsync(orders, events, schedule, orderId, ct, logger);

        if (context is null)
        {
            return;
        }

        await BookingNotificationContext.SendAsync(
            notifications, context,
            NotificationTemplateConstants.BookingFailed,
            NotificationType.Payment,
            extra: new Dictionary<string, object>
            {
                ["Reason"] = "Sự kiện không còn bán được hoặc đơn đã hết thời gian thanh toán. Số tiền sẽ được hoàn lại.",
            },
            dedupKey: $"{ConsumerName}:{message.Id}",
            logger, ct);
    }
}

/// <summary>Ngữ cảnh nghiệp vụ đã xác thực, dùng làm nguồn cho biến template.</summary>
internal sealed record BookingNotificationContext(
    Guid OrderId,
    Guid BuyerUserId,
    Guid EventId,
    string EventName,
    string ShowName,
    int Quantity,
    long AmountMinor,
    string Currency)
{
    internal static async Task<BookingNotificationContext?> LoadAsync(
        IBookingOrderReader orders,
        ICatalogEventReader events,
        ICatalogShowScheduleReader schedule,
        Guid orderId,
        CancellationToken ct,
        ILogger logger)
    {
        var order = await orders.GetForNotificationAsync(orderId, ct);
        if (order is null)
        {
            logger.LogWarning(
                "Order {OrderId} no longer readable; skipping booking notification.", orderId);
            return null;
        }

        // Không tra được event = không xác định được phạm vi để chọn template. Bỏ qua thay
        // vì gửi nội dung rơi về tầng fallback với loại thông báo sai.
        var catalogEvent = await events.GetByShowAsync(order.ShowId, ct);
        if (catalogEvent is null)
        {
            logger.LogWarning(
                "Show {ShowId} has no readable event; skipping booking notification for order {OrderId}.",
                order.ShowId, orderId);
            return null;
        }

        var showSchedule = await schedule.GetScheduleAsync(order.ShowId, ct);

        return new BookingNotificationContext(
            order.OrderId,
            order.BuyerUserId,
            catalogEvent.EventId,
            catalogEvent.Title,
            FormatShowName(showSchedule?.StartAt),
            order.Lines.Sum(l => l.Quantity),
            order.AmountMinor,
            order.Currency);
    }

    internal static async Task SendAsync(
        INotificationService notifications,
        BookingNotificationContext context,
        string notificationKey,
        NotificationType type,
        IReadOnlyDictionary<string, object> extra,
        string dedupKey,
        ILogger logger,
        CancellationToken ct)
    {
        try
        {
            await notifications.CreateNotificationAsync(
                context.BuyerUserId,
                notificationKey,
                context.ToTemplateData(extra),
                type,
                actionCode: null,
                payload: null,
                attachments: null,
                priority: NotificationPriority.Normal,
                // Phạm vi sự kiện quyết định template — truyền ở đây, ở BACKEND.
                eventId: context.EventId,
                // Gắn thông báo này với đúng message outbox đã sinh ra nó. Worker thử lại
                // sau khi một kênh hỏng sẽ gặp lại thông báo cũ và chỉ gửi lại kênh hỏng,
                // thay vì tạo bản ghi mới khiến người mua nhận trùng mỗi vòng retry.
                dedupKey: dedupKey);

            logger.LogInformation(
                "Sent {NotificationKey} to buyer {BuyerUserId} for order {OrderId} (event {EventId}).",
                notificationKey, context.BuyerUserId, context.OrderId, context.EventId);
        }
        catch (NotificationSuppressedException)
        {
            // Cấu hình chủ động tắt key này — coi như đã xử lý xong. Để lọt exception này sẽ
            // khiến worker retry rồi quarantine một message vốn chỉ bị bỏ qua có chủ ý.
            logger.LogInformation(
                "{NotificationKey} is disabled for event {EventId}; buyer {BuyerUserId} not notified.",
                notificationKey, context.EventId, context.BuyerUserId);
        }

        // NotificationDeliveryFailedException CỐ TÌNH không bắt ở đây: nó phải nổi lên để
        // outbox worker retry. Thông báo đã lưu kèm log Failed và dedupKey bảo đảm lần
        // retry chỉ gửi lại kênh chưa thành công.
    }

    /// <summary>
    /// Biến template lấy 100% từ dữ liệu backend đã xác thực. Tập biến phải khớp
    /// <see cref="NotificationKeyCatalog"/> — thiếu biến là chỗ trống trong nội dung gửi.
    /// </summary>
    private Dictionary<string, object> ToTemplateData(IReadOnlyDictionary<string, object> extra)
    {
        var data = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["BookingCode"] = ShortCode(OrderId),
            ["EventName"] = EventName,
            ["ShowName"] = ShowName,
            ["Quantity"] = Quantity,
            ["TotalAmount"] = FormatAmount(AmountMinor, Currency),
            ["Currency"] = Currency,
        };

        foreach (var (key, value) in extra)
        {
            data[key] = value;
        }

        return data;
    }

    /// <summary>Mã booking gọn để người dùng đối chiếu — dẫn xuất từ id order đã xác thực.</summary>
    private static string ShortCode(Guid orderId) => orderId.ToString("N")[..8].ToUpperInvariant();

    private static string FormatAmount(long amountMinor, string currency)
    {
        try
        {
            return CurrencyCatalog.FromMinor(amountMinor, currency)
                .ToString("N0", CultureInfo.GetCultureInfo("vi-VN"));
        }
        catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException or OverflowException)
        {
            // Currency lạ thì không làm hỏng cả thông báo: hiện đơn vị nhỏ thay vì bịa số tiền.
            return amountMinor.ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// Show không có trường tên trong Catalog, nên "tên suất diễn" dựng từ giờ bắt đầu —
    /// đúng thông tin người mua cần để tới giờ diễn ra.
    /// </summary>
    private static string FormatShowName(DateTime? startAt) =>
        startAt is { } start
            ? start.ToString("dd/MM/yyyy HH:mm", CultureInfo.GetCultureInfo("vi-VN"))
            : string.Empty;
}

/// <summary>Payload outbox của Payment: chỉ mang định danh, không mang nội dung gửi.</summary>
internal static class BookingOutboxPayload
{
    /// <summary>Danh sách biến rỗng dùng chung — tránh cấp phát lại cho mỗi lần gửi.</summary>
    internal static readonly IReadOnlyDictionary<string, object> EmptyExtras =
        new Dictionary<string, object>(StringComparer.Ordinal);

    // Outbox serialize bằng JsonSerializer mặc định (không camelCase policy), còn producer
    // ghi `new { orderId = ... }`. Không bật case-insensitive thì mọi message sẽ deserialize
    // ra OrderId = Guid.Empty.
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    internal static Guid ReadOrderId(OutboxMessage message)
    {
        var payload = JsonSerializer.Deserialize<OrderIdPayload>(message.PayloadJson, JsonOptions);

        return payload is null || payload.OrderId == Guid.Empty
            ? throw new InvalidOperationException($"Cannot resolve orderId from outbox message {message.Id}.")
            : payload.OrderId;
    }

    private sealed record OrderIdPayload(Guid OrderId);
}