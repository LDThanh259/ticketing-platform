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
        var row = await WithEventCurrency(_db.TicketTypes.AsNoTracking().Where(x => x.Id == ticketTypeId))
            .FirstOrDefaultAsync(cancellationToken);

        return row is null ? null : Map(row.TicketType, row.Currency);
    }

    public async Task<IReadOnlyDictionary<Guid, TicketTypeValidationDto>> GetBatchByIdsAsync(
        IReadOnlyCollection<Guid> ticketTypeIds, CancellationToken cancellationToken = default)
    {
        var ids = ticketTypeIds.Distinct().ToArray();
        if (ids.Length == 0)
            return new Dictionary<Guid, TicketTypeValidationDto>();

        var rows = await WithEventCurrency(_db.TicketTypes.AsNoTracking().Where(x => ids.Contains(x.Id)))
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(r => r.TicketType.Id, r => Map(r.TicketType, r.Currency));
    }

    public async Task<IReadOnlyList<TicketTypeValidationDto>> GetByShowAsync(
        Guid showId, CancellationToken cancellationToken = default)
    {
        var rows = await WithEventCurrency(_db.TicketTypes.AsNoTracking().Where(x => x.ShowId == showId))
            .ToListAsync(cancellationToken);

        return rows.Select(r => Map(r.TicketType, r.Currency)).ToList();
    }

    /// <summary>
    /// Nối TicketType → Show → Event để lấy currency của event sở hữu nó.
    ///
    /// <para>JOIN tường minh chứ không đi qua navigation property: <c>TicketType</c> không
    /// có <c>Show</c> và <c>Show</c> không có <c>Event</c> (aggregate chỉ đi theo chiều
    /// Event → Shows → TicketTypes), nên `ticket.Show.Event` không dịch được trong LINQ.
    /// </para>
    /// </summary>
    private IQueryable<TicketTypeWithCurrency> WithEventCurrency(
        IQueryable<Domain.Entities.TicketType> query) =>
        from ticketType in query
        join show in _db.Shows.AsNoTracking() on ticketType.ShowId equals show.Id
        join catalogEvent in _db.Events.AsNoTracking() on show.EventId equals catalogEvent.Id
        select new TicketTypeWithCurrency(ticketType, catalogEvent.Currency);

    /// <summary>Kiểu tham chiếu (không phải struct) để FirstOrDefault trả null được khi
    /// hạng vé không tồn tại — struct sẽ trả default và không phân biệt được với
    /// hàng hợp lệ.</summary>
    private sealed class TicketTypeWithCurrency(
        Domain.Entities.TicketType ticketType, string currency)
    {
        public Domain.Entities.TicketType TicketType { get; } = ticketType;
        public string Currency { get; } = currency;
    }

    private static TicketTypeValidationDto Map(Domain.Entities.TicketType tt, string currency) =>
        new(
            TicketTypeId: tt.Id,
            ShowId: tt.ShowId,
            Name: tt.Name,
            Price: tt.Price,
            Currency: currency,
            MinPerOrder: tt.MinPerOrder,
            MaxPerOrder: tt.MaxPerOrder,
            IsActive: tt.Status == TicketTypeStatus.OnSale
                && DateTime.UtcNow >= tt.SaleStartAt
                && DateTime.UtcNow < tt.SaleEndAt,
            SalesStartAt: tt.SaleStartAt,
            SalesEndAt: tt.SaleEndAt,
            SeatMapSectionId: tt.SeatMapSectionId);
}
