using Microsoft.Extensions.Logging;
using Ticketing.MapDefinition.Application.Abstractions;

namespace Ticketing.MapDefinition.Infrastructure.Services;

/// <summary>
/// Implementation tạm thời của <see cref="IInventoryLookupPort"/> — được dùng khi
/// Inventory CHƯA có bảng seat-level (order_seats / seat_holds). Trả về rỗng có
/// chủ đích để không chặn nhầm việc xóa ghế, đồng thời ghi log cảnh báo rằng guard
/// đang ở chế độ no-op. Khi Inventory ra đời, đăng ký implementation thật thay thế.
/// </summary>
public sealed class NoOpInventoryLookupPort(ILogger<NoOpInventoryLookupPort> logger) : IInventoryLookupPort
{
    public Task<IReadOnlyCollection<Guid>> GetSeatIdsWithActiveHoldsOrOrdersAsync(
        IEnumerable<Guid> seatDefinitionIds,
        CancellationToken cancellationToken = default)
    {
        var ids = seatDefinitionIds?.ToList() ?? [];
        if (ids.Count > 0)
        {
            logger.LogWarning(
                "IInventoryLookupPort is in no-op mode: {Count} seat(s) would be checked for active holds/orders, " +
                "but no seat-level inventory implementation is registered yet. Deletion proceeds without guard.",
                ids.Count);
        }

        return Task.FromResult<IReadOnlyCollection<Guid>>(Array.Empty<Guid>());
    }
}
