using Ticketing.Catalog.Application.Dtos;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain;

namespace Ticketing.Catalog.Application;

/// <summary>
/// Map domain entities sang DTO cho API response.
/// </summary>
public static class CatalogDtoMapper
{
    private static IReadOnlyList<(string Slug, string Name)> CategoriesFor(Event eventAggregate)
    {
        if (eventAggregate.CategoryAssignments.Count > 0)
            return eventAggregate.CategoryAssignments
                .OrderBy(a => a.Category.SortOrder)
                .Select(a => (a.Category.Slug, a.Category.Name))
                .ToList();

        return CategoryCatalog.TryResolveSlug(eventAggregate.Category, out var legacy)
            ? [(legacy.Slug, legacy.Name)]
            : [];
    }

    // TicketType không tự mang currency: mapper nhận của event sở hữu để mỗi price
    // đi ra cùng đơn vị với nó. Bỏ tham số này là mọi price trong response thành vô
    // nghĩa (client sẽ tự đoán VND).
    public static TicketTypeDto ToDto(this TicketType ticketType, string currency) => new()
    {
        Id = ticketType.Id,
        ShowId = ticketType.ShowId,
        SeatMapSectionId = ticketType.SeatMapSectionId,
        SalesMode = ticketType.SalesMode,
        PlannedCapacity = ticketType.PlannedCapacity,
        SeatDefinitionIds = ticketType.SeatAllocations.Select(allocation => allocation.SeatDefinitionId).ToList(),
        Name = ticketType.Name,
        Price = ticketType.Price,
        Currency = currency,
        Capacity = ticketType.Capacity,
        MinPerOrder = ticketType.MinPerOrder,
        MaxPerOrder = ticketType.MaxPerOrder,
        Description = ticketType.Description,
        ImageMediaId = ticketType.ImageMediaId,
        SaleStartAt = ticketType.SaleStartAt,
        SaleEndAt = ticketType.SaleEndAt,
        Status = ticketType.Status,
        CreatedAt = ticketType.CreatedAt,
        Revision = ticketType.Revision
    };

    public static ShowDto ToDto(this Show show, string currency) => new()
    {
        Id = show.Id,
        EventId = show.EventId,
        StartAt = show.StartAt,
        EndAt = show.EndAt,
        Status = show.Status,
        MapVersionId = show.MapVersionId,
        ConfigRevision = show.ConfigRevision,
        CreatedAt = show.CreatedAt,
        TicketTypes = show.TicketTypes.Select(t => t.ToDto(currency)).ToList()
    };

    public static EventDto ToDto(this Event eventAggregate) => new()
    {
        // Legacy events can be returned before the backfill migration runs.
        CategorySlugs = CategoriesFor(eventAggregate).Select(c => c.Slug).ToList(),
        CategoryNames = CategoriesFor(eventAggregate).Select(c => c.Name).ToList(),
        Id = eventAggregate.Id,
        Title = eventAggregate.Title,
        Description = eventAggregate.Description,
        Mode = eventAggregate.Mode,
        VenueId = eventAggregate.VenueId,
        VenueSnapshot = VenueSnapshotFor(eventAggregate),
        BannerMediaId = eventAggregate.BannerMediaId,
        BannerMobileMediaId = eventAggregate.BannerMobileMediaId,
        DeliveryMode = eventAggregate.DeliveryMode,
        RefundPolicy = eventAggregate.RefundPolicy,
        SupportContactName = eventAggregate.SupportContactName,
        SupportContactPhone = eventAggregate.SupportContactPhone,
        SeoKeywords = eventAggregate.SeoKeywords,
        BankName = eventAggregate.BankName,
        BankAccountNumber = eventAggregate.BankAccountNumber,
        BankAccountHolder = eventAggregate.BankAccountHolder,
        BankBranch = eventAggregate.BankBranch,
        OrganizerName = eventAggregate.OrganizerName,
        OrganizerInfo = eventAggregate.OrganizerInfo,
        OrganizerLogoMediaId = eventAggregate.OrganizerLogoMediaId,
        OrganizerId = eventAggregate.OrganizerId,
        Currency = eventAggregate.Currency,
        TimeZone = eventAggregate.TimeZone,
        StartAt = eventAggregate.StartAt,
        EndAt = eventAggregate.EndAt,
        Status = eventAggregate.Status,
        IsFeatured = eventAggregate.IsFeatured,
        ApprovedAt = eventAggregate.ApprovedAt,
        CancelReason = eventAggregate.CancelReason,
        CreatedAt = eventAggregate.CreatedAt,
        UpdatedAt = eventAggregate.UpdatedAt,
        Shows = eventAggregate.Shows.Select(s => s.ToDto(eventAggregate.Currency)).ToList()
    };

    public static VenueDto ToDto(this Venue venue) => new()
    {
        Id = venue.Id,
        Name = venue.Name,
        Province = venue.Province,
        District = venue.District,
        Ward = venue.Ward,
        AddressDetail = venue.AddressDetail,
        TimeZone = venue.TimeZone
    };

    private static VenueDto? VenueSnapshotFor(Event e) => e.VenueId is { } venueId && e.VenueName is not null
        ? new VenueDto
        {
            Id = venueId,
            Name = e.VenueName,
            Province = e.VenueProvince,
            District = e.VenueDistrict,
            Ward = e.VenueWard,
            AddressDetail = e.VenueAddressDetail
        }
        : null;

    /// <summary>
    /// Thứ tự suất diễn public: đang diễn ra trước, sắp diễn ra (gần nhất) tiếp theo,
    /// đã qua xuống cuối (mới nhất trong nhóm đã qua lên trước). Xếp theo cửa sổ thời gian
    /// thực so với <paramref name="nowUtc"/>, không chỉ theo Show.Status, vì worker nền
    /// chuyển trạng thái theo chu kỳ nên trạng thái lưu có thể trễ hơn thời gian thực.
    /// Tie-break bằng Id; vé trong mỗi suất theo giá tăng dần.
    /// </summary>
    private static IOrderedEnumerable<Show> OrderShowsForPublic(IEnumerable<Show> shows, DateTime now)
    {
        static int LifecycleRank(Show show, DateTime utcNow) =>
            show.Status == Domain.Enums.ShowStatus.Completed || show.EndAt <= utcNow ? 2
            : show.StartAt <= utcNow ? 0
            : 1;

        return shows
            .OrderBy(show => LifecycleRank(show, now))
            .ThenBy(show => LifecycleRank(show, now) == 2 ? -show.EndAt.Ticks : show.StartAt.Ticks)
            .ThenBy(show => show.EndAt.Ticks)
            .ThenBy(show => show.Id);
    }

    public static PublicEventDto ToPublicDto(this Event e, DateTime? nowUtc = null) => new()
    {
        // Keep legacy rows visible and filterable while assignments are being backfilled.
        CategorySlugs = CategoriesFor(e).Select(c => c.Slug).ToList(),
        CategoryNames = CategoriesFor(e).Select(c => c.Name).ToList(),
        Categories = CategoriesFor(e).Select(c => new PublicEventCategoryDto { Slug = c.Slug, Name = c.Name }).ToList(),
        CategorySlug = CategoriesFor(e).Select(c => c.Slug).FirstOrDefault(),
        CategoryName = CategoriesFor(e).Select(c => c.Name).FirstOrDefault(),
        Id = e.Id, Title = e.Title, Description = e.Description,
        Mode = e.Mode, VenueId = e.VenueId, BannerMediaId = e.BannerMediaId,
        VenueSnapshot = VenueSnapshotFor(e),
        BannerMobileMediaId = e.BannerMobileMediaId, DeliveryMode = e.DeliveryMode,
        RefundPolicy = e.RefundPolicy, SupportContactName = e.SupportContactName,
        SupportContactPhone = e.SupportContactPhone, OrganizerName = e.OrganizerName,
        OrganizerInfo = e.OrganizerInfo, OrganizerLogoMediaId = e.OrganizerLogoMediaId,
        StartAt = e.StartAt, EndAt = e.EndAt, Status = e.Status,
        IsFeatured = e.IsFeatured,
        Currency = e.Currency,
        TimeZone = e.TimeZone,
        // Cancelled shows are not sellable anywhere else either (public map scope,
        // publish payload, booking hold); keeping them here would advertise a
        // schedule nobody can buy. Completed shows stay as event history.
        // `now` được ghim một lần cho toàn bộ mapper để mọi suất trong cùng một
        // response dùng cùng mốc thời gian.
        Shows = OrderShowsForPublic(
                e.Shows.Where(s => s.Status != Domain.Enums.ShowStatus.Cancelled),
                (nowUtc ?? DateTime.UtcNow).ToUniversalTime())
            .Select(s => new PublicShowDto
            {
                Id = s.Id, StartAt = s.StartAt, EndAt = s.EndAt, Status = s.Status,
                TicketTypes = s.TicketTypes
                    .OrderBy(t => t.Price)
                    .ThenBy(t => t.Name, StringComparer.Ordinal)
                    .ThenBy(t => t.Id)
                    .Select(t => new PublicTicketTypeDto
                    {
                        Id = t.Id, SeatMapSectionId = t.SeatMapSectionId, SalesMode = t.SalesMode, Name = t.Name, Price = t.Price,
                        Currency = e.Currency, Capacity = t.Capacity,
                        MinPerOrder = t.MinPerOrder, MaxPerOrder = t.MaxPerOrder,
                        Description = t.Description, ImageMediaId = t.ImageMediaId,
                        SaleStartAt = t.SaleStartAt, SaleEndAt = t.SaleEndAt, Status = t.Status
                    }).ToList()
            }).ToList()
    };
}
