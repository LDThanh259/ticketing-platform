namespace Ticketing.Core.Contracts.IntegrationEvents;

/// <summary>
/// Event type constants cho outbox_messages.event_type của Identity module.
/// Đặt ở Core để Identity (publisher) và Notification (consumer) dùng chung một
/// giá trị mà không phải reference chéo module.
/// </summary>
public static class IdentityEventTypes
{
    public const string AccountActivatedManually = "identity.account_activated_manually";
}
