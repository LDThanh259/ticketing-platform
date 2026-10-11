namespace Ticketing.Admission.Domain;

/// <summary>Trạng thái bản ghi idempotency của Admission.</summary>
public enum IdempotencyStatus
{
    /// <summary>Đang xử lý. Client thử lại sẽ nhận 409 kèm <c>Retry-After</c>.</summary>
    InProgress = 0,

    /// <summary>Đã có kết quả; lần gọi sau trả lại nguyên response đã lưu.</summary>
    Completed = 1
}

/// <summary>
/// Bản ghi idempotency RIÊNG của Admission (D1) — không dùng chung store của Booking vì
/// scope, fingerprint và vòng đời khác nhau; dùng chung sẽ khiến một khóa của Booking có thể
/// va chạm với khóa của check-in.
///
/// <para><b>Không lưu khóa thô.</b> Chỉ lưu SHA-256 của key để một bản ghi bị đọc lỡ (dump DB,
/// log) không lộ được khóa mà client gửi lên.</para>
///
/// <para><b>Fingerprint</b> là hash của payload chuẩn hoá (showId + gateId + hash token). Cùng
/// key + khác fingerprint ⇒ <c>IDEMPOTENCY_KEY_REUSED</c> 409, vì đó là dấu hiệu client bị
/// lập trình sai hoặc bị dùng lại key cho một việc khác.</para>
/// </summary>
public sealed class CheckInIdempotencyRecord
{
    /// <summary>Khóa chính.</summary>
    public Guid Id { get; set; }

    /// <summary>Scope cố định của nghiệp vụ (D1: <c>checkins:create</c>).</summary>
    public string Scope { get; set; } = string.Empty;

    /// <summary>Staff gửi request — một phần của scope D1 <c>(showId, staffActorId, key)</c>.</summary>
    public Guid StaffUserId { get; set; }

    /// <summary>Show — phần còn lại của scope D1.</summary>
    public Guid ShowId { get; set; }

    /// <summary>SHA-256 (hex) của header <c>Idempotency-Key</c>. Không lưu bản thô.</summary>
    public string KeyHash { get; set; } = string.Empty;

    /// <summary>SHA-256 (hex) của payload chuẩn hoá; dùng phát hiện tái sử dụng key.</summary>
    public string Fingerprint { get; set; } = string.Empty;

    /// <summary>Trạng thái bản ghi.</summary>
    public IdempotencyStatus Status { get; set; } = IdempotencyStatus.InProgress;

    /// <summary>HTTP status của response gốc (dùng khi replay).</summary>
    public int? StatusCode { get; set; }

    /// <summary>Body response gốc (JSON) để replay trả về y hệt, kèm cả trường thời gian.</summary>
    public string? ResponseBody { get; set; }

    /// <summary>Lúc bản ghi được tạo (DB clock).</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>Lúc hoàn tất; mốc cho retention D13 (7 ngày).</summary>
    public DateTime? CompletedAt { get; set; }
}
