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

        return row is null ? null : Map(row);
    }

    public async Task<IReadOnlyDictionary<Guid, TicketTypeValidationDto>> GetBatchByIdsAsync(
        IReadOnlyCollection<Guid> ticketTypeIds, CancellationToken cancellationToken = default)
    {
        var ids = ticketTypeIds.Distinct().ToArray();
        if (ids.Length == 0)
            return new Dictionary<Guid, TicketTypeValidationDto>();

        var rows = await WithEventCurrency(_db.TicketTypes.AsNoTracking().Where(x => ids.Contains(x.Id)))
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(r => r.TicketType.Id, Map);
    }

    public async Task<IReadOnlyList<TicketTypeValidationDto>> GetByShowAsync(
        Guid showId, CancellationToken cancellationToken = default)
    {
        var rows = await WithEventCurrency(_db.TicketTypes.AsNoTracking().Where(x => x.ShowId == showId))
            .ToListAsync(cancellationToken);

        return rows.Select(Map).ToList();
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
        join venueRow in _db.Venues.AsNoTracking()
            on catalogEvent.VenueId equals (Guid?)venueRow.Id into venueRows
        from venue in venueRows.DefaultIfEmpty()
        select new TicketTypeWithCurrency(
            ticketType, catalogEvent.Currency, catalogEvent.Title, show.StartAt, catalogEvent.Id, show.EndAt,
            catalogEvent.VenueName ?? (venue == null ? null : venue.Name),
            catalogEvent.VenueName != null ? catalogEvent.VenueProvince : venue == null ? null : venue.Province,
            catalogEvent.VenueName != null ? catalogEvent.VenueDistrict : venue == null ? null : venue.District,
            catalogEvent.VenueName != null ? catalogEvent.VenueWard : venue == null ? null : venue.Ward,
            catalogEvent.VenueName != null ? catalogEvent.VenueAddressDetail : venue == null ? null : venue.AddressDetail);

    /// <summary>Kiểu tham chiếu (không phải struct) để FirstOrDefault trả null được khi
    /// hạng vé không tồn tại — struct sẽ trả default và không phân biệt được với
    /// hàng hợp lệ.</summary>
    private sealed class TicketTypeWithCurrency(
        Domain.Entities.TicketType ticketType,
        string currency,
        string eventName,
        DateTime showStartAt,
        Guid eventId,
        DateTime showEndAt,
        string? venueName,
        string? venueProvince,
        string? venueDistrict,
        string? venueWard,
        string? venueAddressDetail)
    {
        public Domain.Entities.TicketType TicketType { get; } = ticketType;
        public string Currency { get; } = currency;
        public string EventName { get; } = eventName;
        public DateTime ShowStartAt { get; } = showStartAt;
        public Guid EventId { get; } = eventId;
        public DateTime ShowEndAt { get; } = showEndAt;
        public string? VenueName { get; } = venueName;
        public string? VenueProvince { get; } = venueProvince;
        public string? VenueDistrict { get; } = venueDistrict;
        public string? VenueWard { get; } = venueWard;
        public string? VenueAddressDetail { get; } = venueAddressDetail;
    }

    private static TicketTypeValidationDto Map(TicketTypeWithCurrency row) =>
        Map(row.TicketType, row.Currency, row);

    private static TicketTypeValidationDto Map(
        Domain.Entities.TicketType tt, string currency, TicketTypeWithCurrency row) =>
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
            SeatMapSectionId: tt.SeatMapSectionId,
            IsOnSale: tt.Status == TicketTypeStatus.OnSale,
            EventName: row.EventName,
            ShowStartAt: row.ShowStartAt,
            EventId: row.EventId,
            ShowEndAt: row.ShowEndAt,
            VenueName: row.VenueName,
            VenueProvince: row.VenueProvince,
            VenueDistrict: row.VenueDistrict,
            VenueWard: row.VenueWard,
            VenueAddressDetail: row.VenueAddressDetail);
}
