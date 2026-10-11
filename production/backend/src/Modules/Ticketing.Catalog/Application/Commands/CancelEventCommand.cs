namespace Ticketing.Catalog.Application.Commands;

public sealed record CancelEventCommand(Guid EventId, Guid OrganizerId, string Reason, Guid OrganizationId = default);
