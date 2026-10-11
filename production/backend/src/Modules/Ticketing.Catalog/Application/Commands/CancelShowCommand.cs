namespace Ticketing.Catalog.Application.Commands;

public sealed record CancelShowCommand(
    Guid ShowId,
    Guid OrganizerId,
    string Reason,
    Guid OrganizationId = default);
