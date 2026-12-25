using Ticketing.Catalog.Domain.Enums;
using System.Text.Json;

namespace Ticketing.Catalog.Api.DTOs;

/// <summary>POST /api/catalog/events</summary>
public sealed record CreateEventRequest
{
    public ExternalEventSourceRequest? ExternalSource { get; init; }
    public Ticketing.Catalog.Application.Dtos.VenueDto? VenueSnapshot { get; init; }
    public required string Title { get; init; }
    public string? Description { get; init; }
    public List<string> CategorySlugs { get; init; } = new();
    /// <summary>Deprecated. Use categorySlugs.</summary>
    public string? Category { get; init; }
    public string? CategorySlug { get; init; }
    public EventMode Mode { get; init; } = EventMode.Offline;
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
    public DateTime StartAt { get; init; }
    public DateTime EndAt { get; init; }

    /// <summary>
    /// ISO 4217 của toàn bộ giá vé sự kiện. Bỏ trống = USD cho event mới.
    /// Event cũ giữ currency đã lưu; mã không hợp lệ bị từ chối.
    /// </summary>
    public string? Currency { get; init; }

    /// <summary>Múi giờ IANA. Bỏ trống = múi giờ của địa điểm, không có địa điểm = Asia/Ho_Chi_Minh.</summary>
    public string? TimeZone { get; init; }

    /// <summary>Stable client key; retries reuse the same entity id.</summary>
    public Guid? ClientId { get; init; }
}

public sealed record UpdateEventPayoutRequest
{
    public string? BankName { get; init; }
    public string? BankAccountNumber { get; init; }
    public string? BankAccountHolder { get; init; }
    public string? BankBranch { get; init; }
}

public sealed record ExternalEventSourceRequest
{
    public required string Provider { get; init; }
    public required string SourceId { get; init; }
    public required string DatasetId { get; init; }
    public required string PayloadSha256 { get; init; }
    public string? SourceUrl { get; init; }
    public required JsonElement SourcePayload { get; init; }
    public required JsonElement ResolvedPayload { get; init; }
    public required JsonElement EntityManifest { get; init; }
}

public sealed record CompleteEventSourceRequest
{
    public required string Provider { get; init; }
    public required string SourceId { get; init; }

}
public sealed record UpdateEventRequest
{
    public Ticketing.Catalog.Application.Dtos.VenueDto? VenueSnapshot { get; init; }
    public required string Title { get; init; }
    public string? Description { get; init; }
    public List<string> CategorySlugs { get; init; } = new();
    /// <summary>Deprecated. Use categorySlugs.</summary>
    public string? Category { get; init; }
    public string? CategorySlug { get; init; }
    public EventMode Mode { get; init; } = EventMode.Offline;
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
    public DateTime StartAt { get; init; }
    public DateTime EndAt { get; init; }

    /// <summary>
    /// Đổi currency của sự kiện. null/blank = giữ nguyên. Bị từ chối khi sự kiện đã có
    /// order/payment, vì order đã chụp currency tại thời điểm checkout.
    /// </summary>
    public string? Currency { get; init; }

    /// <summary>Múi giờ IANA; null = giữ nguyên.</summary>
    public string? TimeZone { get; init; }
}

/// <summary>POST /api/catalog/events/{id}/submit</summary>
public sealed record SubmitEventRequest
{
    public bool AutoApprove { get; init; } = true;
}

/// <summary>POST /api/catalog/events/{id}/cancel</summary>
public sealed record CancelEventRequest
{
    public required string Reason { get; init; }

    /// <summary>false = không gửi thư báo hủy cho người mua (hoàn tiền vẫn chạy). Mặc định true.</summary>
    public bool NotifyBuyers { get; init; } = true;

    /// <summary>
    /// <c>version</c> từ cancel-preview. Có thể gửi qua header <c>If-Match</c> thay cho trường này.
    /// </summary>
    public DateTime? ExpectedUpdatedAt { get; init; }
}

/// <summary>POST /api/catalog/events/{eventId}/shows</summary>
public sealed record CreateShowRequest
{
    public DateTime StartAt { get; init; }
    public DateTime EndAt { get; init; }
    public Guid? ClientId { get; init; }
}

/// <summary>POST /api/catalog/shows/{showId}/cancel</summary>
public sealed record CancelShowRequest
{
    public required string Reason { get; init; }
}

public sealed record AssignMapVersionRequest
{
    public Guid MapVersionId { get; init; }
}

/// <summary>POST /api/catalog/shows/{showId}/ticket-types</summary>
public sealed record CreateTicketTypeRequest
{
    public Guid? SeatMapSectionId { get; init; }
    public required string Name { get; init; }
    public decimal Price { get; init; }
    public int Capacity { get; init; }
    public int MinPerOrder { get; init; } = 1;
    public int MaxPerOrder { get; init; } = 10;
    public string? Description { get; init; }
    public Guid? ImageMediaId { get; init; }
    public DateTime SaleStartAt { get; init; }
    public DateTime SaleEndAt { get; init; }
    public Guid? ClientId { get; init; }
    public List<Guid>? SeatDefinitionIds { get; init; }
    public TicketSalesMode? SalesMode { get; init; }
    public int? PlannedCapacity { get; init; }
}

/// <summary>
/// PUT /api/catalog/ticket-types/{id} — cập nhật draft ticket details, map
/// allocation, and capacity. Null details are applied only when their specified
/// flags are set; otherwise null means keep the current value.
/// </summary>
public sealed record UpdateTicketTypeRequest
{
    public Guid? SeatMapSectionId { get; init; }

    /// <summary>true = áp dụng SeatMapSectionId của payload (kể cả khi null để bỏ gắn).</summary>
    public bool SeatMapSectionSpecified { get; init; }

    public int? Capacity { get; init; }
    public List<Guid>? SeatDefinitionIds { get; init; }
    public TicketSalesMode? SalesMode { get; init; }
    public int? PlannedCapacity { get; init; }
    public bool SeatDefinitionIdsSpecified { get; init; }

    public string? Name { get; init; }
    public decimal? Price { get; init; }
    public int? MinPerOrder { get; init; }
    public int? MaxPerOrder { get; init; }
    public string? Description { get; init; }
    public bool DescriptionSpecified { get; init; }
    public Guid? ImageMediaId { get; init; }
    public bool ImageMediaIdSpecified { get; init; }
    public DateTime? SaleStartAt { get; init; }
    public DateTime? SaleEndAt { get; init; }

    /// <summary>Revision returned by the last ticket read; stale writes fail closed.</summary>
    public int? ExpectedRevision { get; init; }
}

/// <summary>POST /api/catalog/venues</summary>
public sealed record CreateVenueRequest
{
    public required string Name { get; init; }
    public string? Province { get; init; }
    public string? District { get; init; }
    public string? Ward { get; init; }
    public string? AddressDetail { get; init; }
    /// <summary>Múi giờ IANA; bỏ trống = Asia/Ho_Chi_Minh.</summary>
    public string? TimeZone { get; init; }
    public Guid? ClientId { get; init; }
}

/// <summary>PUT /api/catalog/venues/{id}</summary>
public sealed record UpdateVenueRequest
{
    public required string Name { get; init; }
    public string? Province { get; init; }
    public string? District { get; init; }
    public string? Ward { get; init; }
    public string? AddressDetail { get; init; }
    /// <summary>Múi giờ IANA; null = giữ nguyên.</summary>
    public string? TimeZone { get; init; }
}

public sealed record ReviewEventRequest(bool Approve, string? Reason, DateTime? ExpectedUpdatedAt = null, bool? IsFeatured = null);
