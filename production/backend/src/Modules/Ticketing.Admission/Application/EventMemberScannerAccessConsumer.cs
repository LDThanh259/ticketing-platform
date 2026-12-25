using System.Text.Json;
using Microsoft.Extensions.Logging;
using Ticketing.Core.Contracts.IntegrationEvents;
using Ticketing.Infrastructure.Outbox;

namespace Ticketing.Admission.Application;

/// <summary>
/// Quyền soát vé của một lần tham gia sự kiện đổi (Catalog): thu hồi hoặc kẹp hạn các ca trỏ tới
/// lần tham gia đó. Ca cũ không có <c>EventMemberId</c> vẫn bị chặn lúc quét bởi
/// <see cref="StaffCheckInEligibility"/>. Chạy lại không ghi thêm nên an toàn khi outbox giao lại.
/// </summary>
public sealed class EventMemberScannerAccessConsumer(
    CheckInAssignmentStore assignments,
    ILogger<EventMemberScannerAccessConsumer> logger,
    TimeProvider? timeProvider = null) : IOutboxMessageConsumer
{
    public const string Name = "admission:event-member-scanner-access";

    public string EventType => EventMembershipEventTypes.ScannerAccessChanged;

    public string ConsumerName => Name;

    public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        EventMemberScannerAccessChangedIntegrationEvent? evt;
        try
        {
            evt = JsonSerializer.Deserialize<EventMemberScannerAccessChangedIntegrationEvent>(message.PayloadJson);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or FormatException)
        {
            throw new OutboxPermanentException($"Cannot deserialize ScannerAccessChanged message {message.Id}.", ex);
        }
        if (evt is null || evt.EventMemberId == Guid.Empty)
            throw new OutboxPermanentException($"ScannerAccessChanged message {message.Id} has no event member.");

        var validUntil = evt.ValidUntil is DateTime until ? DateTime.SpecifyKind(until, DateTimeKind.Utc) : (DateTime?)null;
        var changed = await assignments.ApplyEventMemberChangeAsync(
            evt.EventMemberId, evt.ScannerActive, validUntil, evt.OccurredAt.UtcDateTime,
            (timeProvider ?? TimeProvider.System).GetUtcNow().UtcDateTime, ct);
        logger.LogInformation(
            "Applied scanner access change ({Reason}) for event member {EventMemberId}: {Count} shifts updated.",
            evt.Reason, evt.EventMemberId, changed);
    }
}
