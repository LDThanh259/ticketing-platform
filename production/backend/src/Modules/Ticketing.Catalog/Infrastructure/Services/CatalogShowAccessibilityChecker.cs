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
        var visible = await (
            from show in db.Shows.AsNoTracking()
            join evt in db.Events.AsNoTracking() on show.EventId equals evt.Id
            where show.Id == showId
            select (show.Status == ShowStatus.Scheduled || show.Status == ShowStatus.Ongoing)
                && evt.Status == EventStatus.Published)
            .FirstOrDefaultAsync(cancellationToken);

        return visible;
    }
}
