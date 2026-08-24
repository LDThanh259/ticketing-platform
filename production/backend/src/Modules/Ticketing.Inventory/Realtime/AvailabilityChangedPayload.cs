namespace Ticketing.Inventory.Realtime;

/// <summary>
/// Payload thay đổi tồn kho — phát qua realtime transport
/// (PostgreSQL NOTIFY nội bộ → SignalR group availability:show:{showId}).
/// TargetType: "Bucket" | "Seat".
/// </summary>
public sealed record AvailabilityChangedPayload(
    Guid ShowId,
    string TargetType,
    Guid TargetId,
    string NewStatus,
    int? AvailableCount,
    long Version);
