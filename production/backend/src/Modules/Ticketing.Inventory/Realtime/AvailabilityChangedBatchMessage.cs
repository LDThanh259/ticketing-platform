namespace Ticketing.Inventory.Realtime;

/// <summary>
/// Một thay đổi trong event availability gửi xuống client qua AvailabilityHub.
/// Mirror của <see cref="AvailabilityChangedPayload"/> (payload NOTIFY nội bộ) —
/// tách contract client để payload nội bộ được tự do tiến hóa.
/// </summary>
public sealed record AvailabilityChangedMessage(
    string TargetType,
    Guid TargetId,
    string NewStatus,
    int? AvailableCount,
    long Version);

/// <summary>
/// Event batch duy nhất gửi tới group "availability:show:{showId}" qua AvailabilityHub
/// (khuyến nghị đề án: chỉ dùng batch để giảm overhead per-message).
///
/// sequence: số thứ tự monotonic theo show trên từng logical publisher (instance API).
/// Client KHÔNG coi event là durable: thấy sequence bị nhảy (gap) hoặc version giảm
/// thì phải fetch lại snapshot REST — SignalR chỉ là delivery realtime, DB là source of truth.
/// </summary>
public sealed record AvailabilityChangedBatchMessage(
    Guid ShowId,
    long Sequence,
    IReadOnlyList<AvailabilityChangedMessage> Changes);
