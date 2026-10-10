using Microsoft.EntityFrameworkCore;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Core.Contracts;

namespace Ticketing.Catalog.Infrastructure.Services;

/// <summary>
/// Implementation của <see cref="ICatalogEventReader"/>.
/// Show không có cột <c>OrganizationId</c> — tổ chức nằm ở Event cha, nên tra theo suất
/// diễn phải join qua <c>Show.EventId</c>.
/// </summary>
public sealed class CatalogEventReader(CatalogDbContext db) : ICatalogEventReader
{
    public Task<CatalogEventContextDto?> GetByEventAsync(
        Guid eventId, CancellationToken cancellationToken = default) =>
        db.Events.AsNoTracking()
            .Where(e => e.Id == eventId)
            .Select(e => new CatalogEventContextDto(e.Id, e.Title, e.OrganizationId, e.BannerMediaId))
            .FirstOrDefaultAsync(cancellationToken);

    public Task<CatalogEventContextDto?> GetByShowAsync(
        Guid showId, CancellationToken cancellationToken = default) =>
        (
            from show in db.Shows.AsNoTracking()
            join evt in db.Events.AsNoTracking() on show.EventId equals evt.Id
            where show.Id == showId
            select new CatalogEventContextDto(evt.Id, evt.Title, evt.OrganizationId, evt.BannerMediaId))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<Guid>> GetShowIdsByEventAsync(
        Guid eventId, CancellationToken cancellationToken = default) =>
        await db.Shows.AsNoTracking()
            .Where(show => show.EventId == eventId)
            .Select(show => show.Id)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<CatalogEventContextDto>> ListByOrganizationAsync(
        Guid organizationId, CancellationToken cancellationToken = default) =>
        await db.Events.AsNoTracking()
            .Where(e => e.OrganizationId == organizationId)
            .OrderBy(e => e.StartAt)
            .Select(e => new CatalogEventContextDto(e.Id, e.Title, e.OrganizationId, e.BannerMediaId))
            .ToListAsync(cancellationToken);
}
