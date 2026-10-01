using Microsoft.EntityFrameworkCore;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Core.Contracts;

namespace Ticketing.Catalog.Infrastructure.Services;

/// <summary>
/// Implementation của <see cref="ICatalogShowMapReader"/> — đọc map version của show từ
/// CatalogDbContext. Đăng ký trong AddCatalogModule.
/// </summary>
public sealed class CatalogShowMapReader(CatalogDbContext db) : ICatalogShowMapReader
{
    public Task<Guid?> GetMapVersionIdAsync(
        Guid showId, CancellationToken cancellationToken = default) =>
        db.Shows.AsNoTracking()
            .Where(x => x.Id == showId)
            .Select(x => x.MapVersionId)
            .FirstOrDefaultAsync(cancellationToken)!;
}
