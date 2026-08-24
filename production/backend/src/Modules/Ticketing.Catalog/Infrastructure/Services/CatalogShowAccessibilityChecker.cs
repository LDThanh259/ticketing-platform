using Microsoft.EntityFrameworkCore;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Core.Contracts;

namespace Ticketing.Catalog.Infrastructure.Services;

/// <summary>
/// Implementation của <see cref="IShowAccessibilityChecker"/> — đọc Show từ CatalogDbContext.
/// Show được phép subscribe availability realtime khi tồn tại và chưa kết thúc
/// (Status khác Cancelled/Completed — Scheduled/Ongoing vẫn cho xem sơ đồ ghế).
/// Catalog đăng ký trong AddCatalogModule; AvailabilityHub của Inventory consume qua interface.
/// </summary>
public sealed class CatalogShowAccessibilityChecker(CatalogDbContext db) : IShowAccessibilityChecker
{
    public async Task<bool> IsSubscribableAsync(Guid showId, CancellationToken cancellationToken = default)
    {
        var status = await db.Shows
            .AsNoTracking()
            .Where(s => s.Id == showId)
            .Select(s => (ShowStatus?)s.Status)
            .FirstOrDefaultAsync(cancellationToken);

        return status is ShowStatus.Scheduled or ShowStatus.Ongoing;
    }
}
