namespace Ticketing.Booking.Domain;

/// <summary>
/// Bản ghi idempotency của Booking module (ADR-008 — mỗi module tự sở hữu bảng riêng theo scope).
/// Cùng key khác fingerprint → 409 IDEMPOTENCY_KEY_REUSED. Retention 24h.
/// </summary>
public class IdempotencyRecord
{
    public Guid Id { get; set; }
    public string Scope { get; set; } = default!;
    public Guid ActorId { get; set; }
    public string KeyHash { get; set; } = default!;
    public string RequestFingerprint { get; set; } = default!;
    public IdempotencyStatus Status { get; set; }
    public Guid? ResourceId { get; set; }
    public int? ResponseStatus { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
}
