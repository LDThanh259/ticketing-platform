using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;

namespace Ticketing.Catalog.Application.Commands;

/// <summary>
/// Cập nhật Venue (đổi tên/địa chỉ địa điểm hiện có).
/// Quan trọng: khi organizer chỉnh sửa sự kiện, frontend PHẢI tái dùng venueId
/// cũ (qua endpoint này) thay vì tạo venue mới — nếu không, sơ đồ ghế đã lưu
/// theo venueId cũ sẽ "mất" khỏi trang chi tiết.
/// </summary>
public sealed record UpdateVenueCommand(
    Guid Id,
    Guid OrganizerId,
    string Name,
    string? Province,
    string? District,
    string? Ward,
    string? AddressDetail,
    Guid OrganizationId = default,
    string? TimeZone = null);

public sealed class UpdateVenueCommandHandler
{
    private readonly ICatalogRepository _repository;
    private readonly ILogger<UpdateVenueCommandHandler> _logger;

    public UpdateVenueCommandHandler(
        ICatalogRepository repository,
        ILogger<UpdateVenueCommandHandler> logger)
    {
        _repository = repository;
        _logger = logger;
    }

    public async Task<Domain.Entities.Venue> HandleAsync(UpdateVenueCommand command, CancellationToken ct = default)
    {
        if (command.OrganizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");
        if (string.IsNullOrWhiteSpace(command.Name))
        {
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Venue name is required.");
        }
        if (command.TimeZone is not null && !Domain.EventTimeZone.IsValid(command.TimeZone))
            throw new ValidationException(BusinessErrorCodes.ValidationError, $"Time zone '{command.TimeZone}' is not a valid IANA time zone.");

        var venue = await _repository.GetVenueByIdAsync(command.Id, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.NotFound, $"Venue {command.Id} không tồn tại.");

        if (venue.OrganizerId != command.OrganizerId || (command.OrganizationId != default && venue.OrganizationId != command.OrganizationId))
            throw new NotFoundException(BusinessErrorCodes.NotFound, $"Venue {command.Id} không tồn tại.");

        if (!await _repository.UpdateVenueWithLockAsync(venue.Id,
                locked => locked.Update(command.Name.Trim(), command.Province, command.District, command.Ward, command.AddressDetail, command.TimeZone), ct))
            throw new NotFoundException(BusinessErrorCodes.NotFound, $"Venue {command.Id} không tồn tại.");

        _logger.LogInformation("Catalog venue {VenueId} updated.", venue.Id);
        return venue;
    }
}
