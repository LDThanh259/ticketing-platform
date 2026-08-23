using Ticketing.Inventory.Domain.Enums;

namespace Ticketing.Inventory.Domain;

/// <summary>
/// Một ghế cụ thể (InventoryUnit) cho một Show — snapshot trạng thái Available/Held/Sold
/// tại thời điểm publish. Sinh ra từ SeatDefinition (MapDefinition) qua IInventoryProvisioningService.
/// RowLabel/SeatNumber denormalize từ SeatDefinition lúc Provision và bất biến sau đó.
/// </summary>
public class InventoryUnit
{
    public Guid Id { get; set; }
    public Guid ShowId { get; set; }
    public Guid TicketTypeId { get; set; }

    /// <summary>FK logic sang Ticketing.MapDefinition.SeatDefinition — KHÔNG có FK constraint xuyên module.</summary>
    public Guid SeatDefinitionId { get; set; }

    /// <summary>Denormalized từ SeatDefinition lúc Provision — bất biến sau đó.</summary>
    public string RowLabel { get; set; } = default!;

    /// <summary>Denormalized từ SeatDefinition lúc Provision — bất biến sau đó.</summary>
    public string SeatNumber { get; set; } = default!;

    public InventoryUnitStatus Status { get; set; }

    /// <summary>Hold đang giữ ghế này (nếu Status = Held).</summary>
    public Guid? ActiveHoldId { get; set; }

    /// <summary>Thời điểm hold hết hạn (nếu Status = Held) — dùng cho reclaim trên access.</summary>
    public DateTime? HoldExpiresAt { get; set; }

    public DateTime? SoldAt { get; set; }

    /// <summary>Optimistic concurrency version.</summary>
    public long Version { get; set; }
}
