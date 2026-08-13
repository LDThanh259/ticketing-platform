namespace BookingConcurrencySpike.Models;

public class InventoryUnit
{
    public Guid id { get; set; }
    public Guid show_id { get; set; }
    public string label { get; set; } = "";
    public string? section { get; set; }
    public string status { get; set; } = "";
    public Guid? active_hold_id { get; set; }
    public DateTime? hold_expires_at { get; set; }
    public long version { get; set; }
}

public class InventoryBucket
{
    public Guid id { get; set; }
    public Guid show_id { get; set; }
    public Guid ticket_type_id { get; set; }
    public string ticket_type_name { get; set; } = "";
    public int sellable_capacity { get; set; }
    public int sold_quantity { get; set; }
    public int held_quantity { get; set; }
}

public class Hold
{
    public Guid id { get; set; }
    public Guid show_id { get; set; }
    public string actor_id { get; set; } = "";
    public string hold_type { get; set; } = "";
    public string status { get; set; } = "";
    public DateTime expires_at { get; set; }
    public DateTime created_at { get; set; }
    public string? idempotency_key { get; set; }
}

public class HoldItem
{
    public Guid id { get; set; }
    public Guid hold_id { get; set; }
    public Guid? inventory_unit_id { get; set; }
    public Guid? bucket_id { get; set; }
    public int quantity { get; set; }
}

public class IdempotencyRecord
{
    public Guid id { get; set; }
    public string scope { get; set; } = "";
    public string actor_id { get; set; } = "";
    public string key_hash { get; set; } = "";
    public string request_fingerprint { get; set; } = "";
    public string status { get; set; } = "";
    public Guid? resource_id { get; set; }
    public int? response_status { get; set; }
    public DateTime created_at { get; set; }
    public DateTime expires_at { get; set; }
}

public class Order
{
    public Guid id { get; set; }
    public Guid? hold_id { get; set; }
    public string actor_id { get; set; } = "";
    public string status { get; set; } = "";
    public long amount_minor { get; set; }
    public string currency { get; set; } = "VND";
    public DateTime expires_at { get; set; }
    public DateTime? paid_at { get; set; }
    public DateTime created_at { get; set; }
}

// ---- Request/Result DTOs ----

public record CreateReservedHoldRequest(
    Guid ShowId,
    Guid[] InventoryUnitIds,
    string ActorId,
    string IdempotencyKey,
    string RequestFingerprint
);

public record CreateGaHoldRequest(
    Guid ShowId,
    Guid BucketId,
    int Quantity,
    string ActorId,
    string IdempotencyKey,
    string RequestFingerprint
);

public enum HoldResultStatus
{
    Created,
    IdempotentReplay,
    InventoryUnavailable,
    IdempotencyConflict,
    Deadlock,
    Error
}

public record HoldResult(
    HoldResultStatus Status,
    Guid? HoldId = null,
    string? ErrorMessage = null,
    long LatencyMs = 0
);

public record PaymentEvent(
    Guid Id,
    string Provider,
    string ProviderEventId,
    Guid? OrderId,
    string EventType,
    long AmountMinor,
    string Currency,
    string? Outcome
);
