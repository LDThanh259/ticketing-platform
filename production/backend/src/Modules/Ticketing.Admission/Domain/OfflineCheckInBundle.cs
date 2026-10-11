namespace Ticketing.Admission.Domain;

/// <summary>Server-recorded snapshot authorizing one staff member's offline scans for a gate.</summary>
public sealed class OfflineCheckInBundle
{
    public Guid Id { get; set; }
    public Guid StaffUserId { get; set; }
    public Guid ShowId { get; set; }
    public Guid GateId { get; set; }
    public Guid AssignmentId { get; set; }
    public DateTime AssignmentValidFrom { get; set; }
    public DateTime? AssignmentValidUntil { get; set; }
    public DateTime IssuedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
}

/// <summary>Ticket state captured when an offline bundle is issued.</summary>
public sealed class OfflineCheckInBundleTicket
{
    public Guid BundleId { get; set; }
    public Guid TicketId { get; set; }
    public int TokenVersion { get; set; }
    public string? SeatLabel { get; set; }
    public Guid? SectionId { get; set; }
}

/// <summary>One token-verified scan uploaded from a device's offline queue.</summary>
public sealed class OfflineCheckInEvent
{
    public Guid Id { get; set; }
    public Guid BundleId { get; set; }
    public Guid TicketId { get; set; }
    public Guid StaffUserId { get; set; }
    public Guid ShowId { get; set; }
    public Guid GateId { get; set; }
    public DateTime ScannedAt { get; set; }
    public DateTime SyncedAt { get; set; }
    public DateTime? CheckedInAt { get; set; }
    public string Fingerprint { get; set; } = string.Empty;
    public string Outcome { get; set; } = "AlreadyUsed";
    public string? DeviceId { get; set; }
    public int ClockSkewSeconds { get; set; }
    public bool AssignmentWindowViolation { get; set; }
    public bool TicketRevokedAtSync { get; set; }
    public Guid? ConflictWithEventId { get; set; }
}

/// <summary>Durable warning for a ticket admitted offline after its revocation was committed.</summary>
public sealed class OfflineRevokedAdmission
{
    public Guid OfflineEventId { get; set; }
    public Guid TicketId { get; set; }
    public Guid ShowId { get; set; }
    public Guid GateId { get; set; }
    public Guid StaffUserId { get; set; }
    public DateTime ScannedAt { get; set; }
    public DateTime SyncedAt { get; set; }
    public DateTime? RevokedAt { get; set; }
}
