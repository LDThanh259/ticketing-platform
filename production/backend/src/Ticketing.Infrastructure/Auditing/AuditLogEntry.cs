namespace Ticketing.Infrastructure.Auditing;

public sealed record AuditLogEntry(
    Guid Id,
    Guid? ActorUserId,
    string Action,
    string? TargetType,
    string? TargetId,
    AuditMetadata? Metadata,
    string? IpAddress,
    string? UserAgent,
    DateTimeOffset CreatedAt);
