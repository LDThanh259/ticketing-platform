namespace Ticketing.Catalog.Application.Commands;

public sealed record CreateShowCommand(
    Guid EventId,
    Guid OrganizerId,
    DateTime StartAt,
    DateTime EndAt);