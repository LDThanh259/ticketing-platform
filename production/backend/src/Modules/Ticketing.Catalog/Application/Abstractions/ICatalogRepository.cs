using Ticketing.Catalog.Application.Dtos;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Core.Models.Paging;
using Npgsql;

namespace Ticketing.Catalog.Application.Abstractions;

/// <summary>
/// Repository cho Catalog aggregates. Trừu tượng hóa persisted data để test dễ dàng.
/// </summary>
public interface ICatalogRepository
{
    // --- Venue ---
    Task<Venue?> GetVenueByIdAsync(Guid id, CancellationToken ct = default);
    Task<List<Venue>> GetVenuesForOrganizerAsync(Guid organizerId, Guid organizationId, CancellationToken ct = default);
    Task<List<Venue>> GetVenuesInOrganizationAsync(Guid organizationId, CancellationToken ct = default);
    Task<bool> UpdateVenueWithLockAsync(Guid venueId, Action<Venue> update, CancellationToken ct = default);
    Task AddVenueAsync(Venue venue, CancellationToken ct = default);

    // --- Event (aggregate root, load kèm Shows + TicketTypes) ---
    Task<Event?> GetEventByIdAsync(Guid id, CancellationToken ct = default);
    Task<Event?> GetEventForOrganizerAsync(Guid id, Guid organizerId, Guid organizationId = default, CancellationToken ct = default);
    /// <summary>Như <see cref="GetEventForOrganizerAsync"/> nhưng không lọc người tạo; người gọi đã kiểm quyền sự kiện.</summary>
    Task<Event?> GetEventInOrganizationAsync(Guid id, Guid organizationId, CancellationToken ct = default);
    Task<EventOwnership?> GetEventOwnershipAsync(Guid id, CancellationToken ct = default);
    Task<Guid?> GetEventIdByShowIdAsync(Guid showId, CancellationToken ct = default);
    Task<Guid?> GetEventIdByTicketTypeIdAsync(Guid ticketTypeId, CancellationToken ct = default);
    Task<Event?> GetEventByShowIdAsync(Guid showId, CancellationToken ct = default);
    Task<Event?> GetEventByTicketTypeIdAsync(Guid ticketTypeId, CancellationToken ct = default);
    Task<Guid?> GetShowIdForTicketTypeAsync(Guid ticketTypeId, CancellationToken ct = default);
    /// <summary>Currency của event sở hữu hạng vé (projection hẹp cho mapper).</summary>
    Task<string?> GetEventCurrencyByTicketTypeIdAsync(Guid ticketTypeId, CancellationToken ct = default);
    /// <summary>Currency của event sở hữu show (projection hẹp cho mapper).</summary>
    Task<string?> GetEventCurrencyByShowIdAsync(Guid showId, CancellationToken ct = default);
    Task<List<Event>> GetEventsForOrganizerAsync(Guid organizerId, Guid organizationId = default, CancellationToken ct = default);
    /// <summary>Lọc + đếm + phân trang tại DB cho danh sách Ban tổ chức (không tải toàn bộ events).</summary>
    Task<PagedResult<EventDto>> SearchOrganizerEventsAsync(
        Application.Queries.OrganizerEventFilter filter, Guid organizerId, Guid organizationId, CancellationToken ct = default);
    /// <summary>Sự kiện trong <paramref name="eventIds"/> thuộc đúng organizer + organization (kèm suất và hạng vé); id ngoài phạm vi bị bỏ qua.</summary>
    /// <summary>Sự kiện trong <paramref name="eventIds"/> thuộc tổ chức, không lọc người tạo.</summary>
    Task<List<Event>> GetEventsInOrganizationByIdsAsync(
        IReadOnlyCollection<Guid> eventIds, Guid organizationId, CancellationToken ct = default);
    Task<List<Event>> GetEventsForOrganizerByIdsAsync(
        IReadOnlyCollection<Guid> eventIds, Guid organizerId, Guid organizationId, CancellationToken ct = default);
    /// <summary>Số sự kiện mỗi tab trạng thái, cùng phạm vi và từ khóa <c>q</c> nhưng bỏ qua <c>status</c>.</summary>
    Task<Application.Queries.OrganizerEventFacets> CountOrganizerEventFacetsAsync(
        Application.Queries.OrganizerEventFilter filter, Guid organizerId, Guid organizationId, CancellationToken ct = default);
    Task<List<Event>> GetPublicEventsAsync(CancellationToken ct = default);
    /// <summary>Checks for a public offline show with an assigned map at the venue.</summary>
    Task<bool> HasPublicEventForVenueAsync(Guid venueId, CancellationToken ct = default);
    Task<IReadOnlyList<Guid>> GetPublicAssignedMapVersionIdsAsync(Guid venueId, CancellationToken ct = default);
    Task<IReadOnlyList<string>> GetPublicShowMapImageUrlsAsync(Guid venueId, CancellationToken ct = default);
    /// <summary>Show-owned map snapshot; null when the show has not initialized one.</summary>
    Task<Ticketing.Core.Contracts.MapDefinition.VenueMapDto?> GetShowMapAsync(Guid showId, CancellationToken ct = default);
    /// <summary>Legacy import utility; the old assignment handler is not registered in the running application.</summary>
    Task MaterializeLegacyShowMapAsync(Guid showId, Ticketing.Core.Contracts.MapDefinition.VenueMapDto snapshot, CancellationToken ct = default);
    Task<List<Event>> GetAllEventsForAdminAsync(CancellationToken ct = default);
    Task<PagedResult<PublicEventDto>> SearchPublicEventsAsync(Application.Queries.PublicEventFilter filter, CancellationToken ct = default);
    /// <summary>Id sự kiện + id show của toàn bộ tập public đã lọc, theo thứ tự mặc định (cho trending).</summary>
    Task<IReadOnlyList<PublicEventShowRef>> ListPublicEventShowRefsAsync(Application.Queries.PublicEventFilter filter, CancellationToken ct = default);
    /// <summary>DTO public theo danh sách id, giữ thứ tự truyền vào; bỏ qua id không còn public.</summary>
    Task<IReadOnlyList<PublicEventDto>> GetPublicEventDtosByIdsAsync(IReadOnlyList<Guid> eventIds, CancellationToken ct = default);
    Task AddEventAsync(Event eventAggregate, CancellationToken ct = default);
    Task AddEventWithSourceAsync(Event eventAggregate, CatalogEventSource? source, CancellationToken ct = default);
    Task<List<string>> RegisteredTicketboxIdsAsync(string[] ids, CancellationToken ct);
    Task<CatalogEventSource?> GetImportSourceAsync(
        string provider, string sourceId, Guid organizationId, CancellationToken ct = default);
    Task<List<EventCategory>> GetCategoriesBySlugsAsync(IEnumerable<string> slugs, CancellationToken ct = default);
    /// <summary>Danh mục cho menu public: đang bật và có sự kiện công khai, theo SortOrder.</summary>
    Task<List<EventCategory>> ListCategoriesWithPublicEventsAsync(CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
    Task CommitEventAsync(
        Guid eventId,
        Guid? venueId,
        Func<Event?, Task> prepare,
        Func<Event?, NpgsqlConnection?, NpgsqlTransaction?, Task> writeOutbox,
        CancellationToken ct = default,
        Guid? targetVenueId = null); // target is also venue-locked when a draft changes venue
}

public static class CatalogRepositoryFilters
{
    public static bool IsPubliclyVisible(this EventStatus status) =>
        status is EventStatus.Published or EventStatus.Completed;
}

public sealed record EventOwnership(Guid EventId, Guid OrganizerId, Guid OrganizationId);
