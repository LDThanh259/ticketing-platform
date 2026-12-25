using Ticketing.Catalog.Domain.Enums;
using Ticketing.Core.Money;

namespace Ticketing.Catalog.Application.Dtos;

/// <summary>
/// DTO tóm tắt một TicketType cho response API.
/// </summary>
public sealed record TicketTypeDto
{
    public Guid Id { get; init; }
    public Guid ShowId { get; init; }
    public Guid? SeatMapSectionId { get; init; }
    public TicketSalesMode SalesMode { get; init; } = TicketSalesMode.GeneralAdmission;
    public List<Guid> SeatDefinitionIds { get; init; } = new();
    public int? PlannedCapacity { get; init; }
    public string Name { get; init; } = null!;
    public decimal Price { get; init; }

    /// <summary>Currency của event sở hữu hạng vé — price không có nghĩa nếu thiếu nó.</summary>
    public string Currency { get; init; } = CurrencyCatalog.LegacyDefaultCode;
    public int Capacity { get; init; }
    public int MinPerOrder { get; init; }
    public int MaxPerOrder { get; init; }
    public string? Description { get; init; }
    public Guid? ImageMediaId { get; init; }
    public DateTime SaleStartAt { get; init; }
    public DateTime SaleEndAt { get; init; }
    public TicketTypeStatus Status { get; init; }
    public DateTime CreatedAt { get; init; }
    public int Revision { get; init; }
}

/// <summary>
/// DTO tóm tắt một Show cho response API.
/// </summary>
public sealed record ShowDto
{
    public Guid Id { get; init; }
    public Guid EventId { get; init; }
    public DateTime StartAt { get; init; }
    public DateTime EndAt { get; init; }
    public ShowStatus Status { get; init; }
    public Guid? MapVersionId { get; init; }
    public int ConfigRevision { get; init; } = 1;
    public DateTime CreatedAt { get; init; }
    public List<TicketTypeDto> TicketTypes { get; init; } = new();
}

/// <summary>
/// DTO một Event cho response API.
/// </summary>
public sealed record EventDto
{
    public VenueDto? VenueSnapshot { get; init; }
    public Guid Id { get; init; }
    public string Title { get; init; } = null!;
    public string? Description { get; init; }
    public List<string> CategorySlugs { get; init; } = new();
    public List<string> CategoryNames { get; init; } = new();
    public EventMode Mode { get; init; }
    public Guid? VenueId { get; init; }
    public Guid? BannerMediaId { get; init; }
    public Guid? BannerMobileMediaId { get; init; }
    public string? DeliveryMode { get; init; }
    public string? RefundPolicy { get; init; }
    public string? SupportContactName { get; init; }
    public string? SupportContactPhone { get; init; }
    public string? SeoKeywords { get; init; }
    public string? BankName { get; init; }
    public string? BankAccountNumber { get; init; }
    public string? BankAccountHolder { get; init; }
    public string? BankBranch { get; init; }
    public string? OrganizerName { get; init; }
    public string? OrganizerInfo { get; init; }
    public Guid? OrganizerLogoMediaId { get; init; }
    public Guid OrganizerId { get; init; }

    /// <summary>Tiền tệ của toàn bộ giá vé của sự kiện. Xem <see cref="CurrencyCatalog"/>.</summary>
    public string Currency { get; init; } = CurrencyCatalog.LegacyDefaultCode;

    /// <summary>Múi giờ IANA để hiển thị StartAt/EndAt (các mốc vẫn là UTC).</summary>
    public string TimeZone { get; init; } = Domain.EventTimeZone.Default;

    public DateTime StartAt { get; init; }
    public DateTime EndAt { get; init; }
    public EventStatus Status { get; init; }
    public bool IsFeatured { get; init; }
    public DateTime? ApprovedAt { get; init; }
    public string? CancelReason { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
    public List<ShowDto> Shows { get; init; } = new();
}

public sealed record PublicTicketTypeDto
{
    public Guid Id { get; init; }
    public Guid? SeatMapSectionId { get; init; }
    public TicketSalesMode SalesMode { get; init; } = TicketSalesMode.GeneralAdmission;
    public string Name { get; init; } = null!;
    public decimal Price { get; init; }
    public string Currency { get; init; } = CurrencyCatalog.LegacyDefaultCode;
    public int Capacity { get; init; }
    public int MinPerOrder { get; init; }
    public int MaxPerOrder { get; init; }
    public string? Description { get; init; }
    public Guid? ImageMediaId { get; init; }
    public DateTime SaleStartAt { get; init; }
    public DateTime SaleEndAt { get; init; }
    public TicketTypeStatus Status { get; init; }
}

public sealed record PublicShowDto
{
    public Guid Id { get; init; }
    public DateTime StartAt { get; init; }
    public DateTime EndAt { get; init; }
    public ShowStatus Status { get; init; }
    public List<PublicTicketTypeDto> TicketTypes { get; init; } = new();
}

public sealed record PublicEventCategoryDto
{
    public string Slug { get; init; } = null!;
    public string Name { get; init; } = null!;
}

public sealed record PublicEventDto
{
    public VenueDto? VenueSnapshot { get; init; }
    public Guid Id { get; init; }
    public string Title { get; init; } = null!;
    public string? Description { get; init; }
    public List<string> CategorySlugs { get; init; } = new();
    public List<string> CategoryNames { get; init; } = new();
    public List<PublicEventCategoryDto> Categories { get; init; } = new();
    public string? CategorySlug { get; init; }
    public string? CategoryName { get; init; }
    public EventMode Mode { get; init; }
    public Guid? VenueId { get; init; }
    public Guid? BannerMediaId { get; init; }
    public Guid? BannerMobileMediaId { get; init; }
    public string? DeliveryMode { get; init; }
    public string? RefundPolicy { get; init; }
    public string? SupportContactName { get; init; }
    public string? SupportContactPhone { get; init; }
    public string? OrganizerName { get; init; }
    public string? OrganizerInfo { get; init; }
    public Guid? OrganizerLogoMediaId { get; init; }
    public DateTime StartAt { get; init; }
    public DateTime EndAt { get; init; }
    public EventStatus Status { get; init; }
    public bool IsFeatured { get; init; }

    /// <summary>Tiền tệ của toàn bộ giá vé của sự kiện.</summary>
    public string Currency { get; init; } = CurrencyCatalog.LegacyDefaultCode;

    /// <summary>Múi giờ IANA để hiển thị giờ diễn.</summary>
    public string TimeZone { get; init; } = Domain.EventTimeZone.Default;

    public List<PublicShowDto> Shows { get; init; } = new();
}

/// <summary>
/// DTO một Venue cho response API.
/// </summary>
public sealed record VenueDto
{
    public Guid Id { get; init; }
    public string Name { get; init; } = null!;
    public string? Province { get; init; }
    public string? District { get; init; }
    public string? Ward { get; init; }
    public string? AddressDetail { get; init; }

    /// <summary>Múi giờ IANA; null trong snapshot cũ của sự kiện (dùng EventDto.TimeZone).</summary>
    public string? TimeZone { get; init; }

    /// <summary>
    /// Chỉ ở /venues/mine: người gọi sửa được địa điểm này (người tạo). Flag bật thì danh sách gồm
    /// mọi địa điểm của tổ chức để sao chép sơ đồ, nên cần phân biệt. Null ở các API khác.
    /// </summary>
    public bool? CanEdit { get; init; }
}

/// <summary>Id sự kiện public kèm id các show — dùng để chấm điểm trending trước khi nạp trang.</summary>
public sealed record PublicEventShowRef(Guid EventId, IReadOnlyList<Guid> ShowIds);
