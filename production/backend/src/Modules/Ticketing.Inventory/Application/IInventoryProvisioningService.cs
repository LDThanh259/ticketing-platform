using Ticketing.MapDefinition.Application.Abstractions;

namespace Ticketing.Inventory.Application;

/// <summary>
/// Provisioning service — sinh InventoryUnit/InventoryBucket từ layout MapDefinition
/// khi Catalog publish event (ADR-010). Ghi 1 lần, không nằm trong transaction chung
/// với Booking (ADR-006 chỉ áp dụng cho luồng Hold).
/// </summary>
public interface IInventoryProvisioningService
{
    /// <summary>
    /// Sinh InventoryUnit cho từng ghế của một Section Seated.
    /// Idempotent: unique index (ShowId, SeatDefinitionId) chặn sinh trùng.
    /// </summary>
    Task<int> ProvisionSeatsAsync(
        Guid showId, Guid ticketTypeId, IReadOnlyList<SeatLayoutItem> seats,
        CancellationToken ct = default);

    /// <summary>
    /// Sinh InventoryBucket cho một Section GA.
    /// Idempotent: unique index TicketTypeId chặn sinh trùng.
    /// </summary>
    Task<Guid?> ProvisionGaBucketAsync(
        Guid showId, Guid ticketTypeId, int capacity,
        CancellationToken ct = default);
}
