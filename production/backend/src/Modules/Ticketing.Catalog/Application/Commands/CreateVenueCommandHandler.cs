using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;

namespace Ticketing.Catalog.Application.Commands;

/// <summary>
/// Tạo Venue (địa điểm tổ chức offline).
/// </summary>
public sealed class CreateVenueCommandHandler
{
    private readonly ICatalogRepository _repository;
    private readonly ILogger<CreateVenueCommandHandler> _logger;

    public CreateVenueCommandHandler(
        ICatalogRepository repository,
        ILogger<CreateVenueCommandHandler> logger)
    {
        _repository = repository;
        _logger = logger;
    }

    public async Task<Venue> HandleAsync(CreateVenueCommand command, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(command.Name))
        {
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Venue name is required.");
        }

        var venue = Venue.Create(
            command.Name,
            command.Province,
            command.District,
            command.Ward,
            command.AddressDetail,
            command.OrganizerId);

        await _repository.AddVenueAsync(venue, ct);
        _logger.LogInformation("Catalog venue {VenueId} created.", venue.Id);
        return venue;
    }
}
