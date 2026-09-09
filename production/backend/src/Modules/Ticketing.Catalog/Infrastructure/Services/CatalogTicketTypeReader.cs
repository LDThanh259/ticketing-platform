using Microsoft.EntityFrameworkCore;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Core.Contracts;

namespace Ticketing.Catalog.Infrastructure.Services;

/// <summary>
/// Implementation của <see cref="ICatalogTicketTypeReader"/> — đọc TicketType từ CatalogDbContext.
/// Interface thuộc Booking module; Catalog đăng ký implementation này trong AddCatalogModule
/// (module graph: Booking → Catalog, giống Catalog → MapDefinition).
/// </summary>
public sealed class CatalogTicketTypeReader : ICatalogTicketTypeReader
{
    private readonly CatalogDbContext _db;

    public CatalogTicketTypeReader(CatalogDbContext db)
    {
        _db = db;
    }

    public async Task<TicketTypeValidationDto?> GetByIdAsync(
        Guid ticketTypeId, CancellationToken cancellationToken = default)
    {
        var tt = await _db.TicketTypes
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == ticketTypeId, cancellationToken);

        return tt is null ? null : Map(tt);
    }

    public async Task<IReadOnlyDictionary<Guid, TicketTypeValidationDto>> GetBatchByIdsAsync(
        IReadOnlyCollection<Guid> ticketTypeIds, CancellationToken cancellationToken = default)
    {
        var ids = ticketTypeIds.Distinct().ToArray();
        if (ids.Length == 0)
            return new Dictionary<Guid, TicketTypeValidationDto>();

        var rows = await _db.TicketTypes
            .AsNoTracking()
            .Where(x => ids.Contains(x.Id))
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(x => x.Id, Map);
    }

    public async Task<IReadOnlyList<TicketTypeValidationDto>> GetByShowAsync(
        Guid showId, CancellationToken cancellationToken = default)
    {
        var rows = await _db.TicketTypes
            .AsNoTracking()
            .Where(x => x.ShowId == showId)
            .ToListAsync(cancellationToken);

        return rows.Select(Map).ToList();
    }

    private static TicketTypeValidationDto Map(Domain.Entities.TicketType tt) =>
        new(
            TicketTypeId: tt.Id,
            ShowId: tt.ShowId,
            Name: tt.Name,
            Price: tt.Price,
            MinPerOrder: tt.MinPerOrder,
            MaxPerOrder: tt.MaxPerOrder,
            IsActive: tt.Status == TicketTypeStatus.OnSale
                && DateTime.UtcNow >= tt.SaleStartAt
                && DateTime.UtcNow < tt.SaleEndAt,
            SalesStartAt: tt.SaleStartAt,
            SalesEndAt: tt.SaleEndAt);
}
