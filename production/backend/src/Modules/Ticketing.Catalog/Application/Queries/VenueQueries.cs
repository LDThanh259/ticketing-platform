using Ticketing.Catalog.Application;
using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Application.Dtos;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;

namespace Ticketing.Catalog.Application.Queries;

/// <summary>
/// Truy vấn Venue.
/// </summary>
public sealed class VenueQueries
{
    private readonly ICatalogRepository _repository;

    private readonly EventScope _scope;

    public VenueQueries(ICatalogRepository repository, EventScope? scope = null)
    {
        _repository = repository;
        _scope = scope ?? EventScope.Legacy(repository);
    }

    /// <summary>
    /// Q10: flag bật thì trả mọi địa điểm của tổ chức để sao chép sơ đồ (chỉ đọc; sửa địa điểm vẫn
    /// chỉ người tạo). Tắt thì chỉ địa điểm của chính người gọi như cũ.
    /// </summary>
    public async Task<List<VenueDto>> GetMyVenuesAsync(Guid organizerId, Guid organizationId, CancellationToken ct = default)
        => (_scope.MembershipEnabled
                ? await _repository.GetVenuesInOrganizationAsync(organizationId, ct)
                : await _repository.GetVenuesForOrganizerAsync(organizerId, organizationId, ct))
            .Select(venue => venue.ToDto() with { CanEdit = venue.OrganizerId == organizerId })
            .ToList();

    public async Task<VenueDto> GetVenueAsync(Guid venueId, CancellationToken ct = default)
    {
        var venue = await _repository.GetVenueByIdAsync(venueId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.VenueNotFound, $"Venue {venueId} not found.");
        return venue.ToDto();
    }
}
