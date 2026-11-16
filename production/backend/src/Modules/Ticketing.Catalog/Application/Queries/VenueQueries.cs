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

    public VenueQueries(ICatalogRepository repository) => _repository = repository;

    public async Task<List<VenueDto>> GetMyVenuesAsync(Guid organizerId, Guid organizationId, CancellationToken ct = default)
        => (await _repository.GetVenuesForOrganizerAsync(organizerId, organizationId, ct))
            .Select(venue => venue.ToDto())
            .ToList();

    public async Task<VenueDto> GetVenueAsync(Guid venueId, CancellationToken ct = default)
    {
        var venue = await _repository.GetVenueByIdAsync(venueId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.VenueNotFound, $"Venue {venueId} not found.");
        return venue.ToDto();
    }
}
