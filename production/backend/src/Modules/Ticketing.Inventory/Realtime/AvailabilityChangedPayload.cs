namespace Ticketing.Inventory.Realtime;

/// <summary>
/// Payload thay đổi tồn kho — phát qua SSE (Phase 5).
/// TargetType: "Bucket" | "Seat".
/// </summary>
public sealed record AvailabilityChangedPayload(
    Guid ShowId,
    string TargetType,
    Guid TargetId,
    string NewStatus,
    int? AvailableCount,
    long Version);
