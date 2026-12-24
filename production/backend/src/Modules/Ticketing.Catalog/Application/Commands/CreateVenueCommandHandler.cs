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
        if (command.OrganizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");
        if (string.IsNullOrWhiteSpace(command.Name))
        {
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Venue name is required.");
        }

        if (command.ClientId is { } clientId && clientId != Guid.Empty)
        {
            var existing = await _repository.GetVenueByIdAsync(clientId, ct);
            if (existing is not null)
            {
                if (existing.OrganizerId != command.OrganizerId || existing.OrganizationId != command.OrganizationId)
                    throw new ConflictException(BusinessErrorCodes.Forbidden, "Client venue id is already in use.");
                return existing;
            }
        }

        if (!Domain.EventTimeZone.IsValid(command.TimeZone))
            throw new ValidationException(BusinessErrorCodes.ValidationError, $"Time zone '{command.TimeZone}' is not a valid IANA time zone.");

        var venue = Venue.Create(
            command.Name,
            command.Province,
            command.District,
            command.Ward,
            command.AddressDetail,
            command.OrganizerId,
            command.OrganizationId,
            id: command.ClientId,
            timeZone: command.TimeZone);

        await _repository.AddVenueAsync(venue, ct);
        _logger.LogInformation("Catalog venue {VenueId} created.", venue.Id);
        return venue;
    }
}
