using Ticketing.Catalog.Application.Dtos;
using Ticketing.Catalog.Domain.Entities;

namespace Ticketing.Catalog.Application;

/// <summary>
/// Map domain entities sang DTO cho API response.
/// </summary>
public static class CatalogDtoMapper
{
    public static TicketTypeDto ToDto(this TicketType ticketType) => new()
    {
        Id = ticketType.Id,
        ShowId = ticketType.ShowId,
        SeatMapSectionId = ticketType.SeatMapSectionId,
        Name = ticketType.Name,
        Price = ticketType.Price,
        Capacity = ticketType.Capacity,
        MinPerOrder = ticketType.MinPerOrder,
        MaxPerOrder = ticketType.MaxPerOrder,
        Description = ticketType.Description,
        ImageMediaId = ticketType.ImageMediaId,
        SaleStartAt = ticketType.SaleStartAt,
        SaleEndAt = ticketType.SaleEndAt,
        Status = ticketType.Status,
        CreatedAt = ticketType.CreatedAt
    };

    public static ShowDto ToDto(this Show show) => new()
    {
        Id = show.Id,
        EventId = show.EventId,
        StartAt = show.StartAt,
        EndAt = show.EndAt,
        Status = show.Status,
        CreatedAt = show.CreatedAt,
        TicketTypes = show.TicketTypes.Select(ToDto).ToList()
    };

    public static EventDto ToDto(this Event eventAggregate) => new()
    {
        Id = eventAggregate.Id,
        Title = eventAggregate.Title,
        Description = eventAggregate.Description,
        Category = eventAggregate.Category,
        Mode = eventAggregate.Mode,
        VenueId = eventAggregate.VenueId,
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
        StartAt = eventAggregate.StartAt,
        EndAt = eventAggregate.EndAt,
        Status = eventAggregate.Status,
        ApprovedAt = eventAggregate.ApprovedAt,
        CancelReason = eventAggregate.CancelReason,
        CreatedAt = eventAggregate.CreatedAt,
        UpdatedAt = eventAggregate.UpdatedAt,
        Shows = eventAggregate.Shows.Select(ToDto).ToList()
    };

    public static VenueDto ToDto(this Venue venue) => new()
    {
        Id = venue.Id,
        Name = venue.Name,
        Province = venue.Province,
        District = venue.District,
        Ward = venue.Ward,
        AddressDetail = venue.AddressDetail
    };
}
