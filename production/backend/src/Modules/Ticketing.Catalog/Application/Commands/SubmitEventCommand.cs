namespace Ticketing.Catalog.Application.Commands;

public sealed record SubmitEventCommand(Guid EventId, Guid OrganizerId, Guid OrganizationId = default);
