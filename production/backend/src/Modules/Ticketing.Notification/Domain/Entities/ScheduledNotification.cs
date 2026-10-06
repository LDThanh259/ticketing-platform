using System.Text.Json;

namespace Ticketing.Notification.Domain.Entities;

/// <summary>
/// Thông báo được lên lịch gửi vào tương lai.
/// Lưu nội dung đã render (snapshot) — worker dùng snapshot này khi đến hạn,
/// không render lại từ template.
/// </summary>
public class ScheduledNotification
{
    /// <summary>
    /// Khoá nội bộ lưu trong <see cref="Data"/>. Public vì chúng MÔ TẢ ĐỊNH DẠNG ĐÃ LƯU:
    /// tầng trên (service) và test đều phải đọc/ghi đúng tên này.
    /// </summary>
    public const string KeyActionCode = "_ActionCode";

    /// <summary>Khoá nội bộ lưu trong <see cref="Data"/>: payload gốc của yêu cầu.</summary>
    public const string KeyPayload = "_Payload";

    /// <summary>Khoá nội bộ lưu trong <see cref="Data"/>: attachment gốc của yêu cầu.</summary>
    public const string KeyAttachments = "_Attachments";

    /// <summary>Khoá nội bộ lưu trong <see cref="Data"/>: priority gốc của yêu cầu.</summary>
    public const string KeyPriority = "_Priority";

    /// <summary>Khoá nội bộ lưu trong <see cref="Data"/>: số lần đã thử gửi.</summary>
    public const string KeyRetryCount = "_RetryCount";

    /// <summary>Khoá nội bộ lưu trong <see cref="Data"/>: mốc thời gian được thử lại tiếp.</summary>
    public const string KeyNextAttemptAt = "_NextAttemptAt";

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public Guid TemplateId { get; private set; }
    public NotificationContent Content { get; private set; } = new();
    public Dictionary<string, object> Data { get; private set; } = new();
    public NotificationType Type { get; private set; }
    public DateTime ScheduledAt { get; private set; }
    public string Timezone { get; private set; } = "UTC";
    public string RetryConfig { get; private set; } = string.Empty;
    public int MaxRetries { get; private set; }
    public ScheduledNotificationStatus Status { get; private set; }
    public DateTime? SentAt { get; private set; }
    public DateTime? CancelledAt { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? UpdatedAt { get; private set; }

    private ScheduledNotification() { }

    public static ScheduledNotification Create(
        Guid userId,
        Guid templateId,
        NotificationContent content,
        NotificationType type,
        DateTime scheduledAt,
        string timezone = "UTC",
        int maxRetries = 3,
        Dictionary<string, object>? data = null)
        => new()
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TemplateId = templateId,
            Content = content ?? new NotificationContent(),
            Type = type,
            ScheduledAt = scheduledAt,
            Timezone = timezone,
            MaxRetries = maxRetries,
            Status = ScheduledNotificationStatus.Pending,
            Data = data ?? new Dictionary<string, object>(),
            RetryConfig = string.Empty,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

    public bool MarkAsSent()
    {
        if (Status is ScheduledNotificationStatus.Sent or ScheduledNotificationStatus.Cancelled)
        {
            return false;
        }

        Status = ScheduledNotificationStatus.Sent;
        SentAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
        return true;
    }

    /// <summary>
    /// Giao việc gửi cho một worker cụ thể. Chuyển sang <see cref="ScheduledNotificationStatus.Processing"/>
    /// để các bản sao khác của API không nhặt lại cùng lịch.
    ///
    /// <para><b>Vì sao cần trạng thái trung gian.</b> Trước đây worker đọc lịch <c>Pending</c> rồi
    /// gửi, không khoá gì: chạy N replica thì N worker cùng thấy một lịch và cùng tạo thông báo.
    /// Lệnh claim của worker là so-sánh-thắng-thua nguyên tử ở tầng DB
    /// (<c>UPDATE ... WHERE Id = @id AND Status = 'Pending'</c>), nên chỉ một worker thắng.</para>
    /// </summary>
    /// <returns>False nếu lịch không còn ở trạng thái có thể nhặt (đã gửi/hủy/worker khác giữ).</returns>
    public bool TryClaim(DateTime nowUtc)
    {
        if (Status != ScheduledNotificationStatus.Pending || ScheduledAt > nowUtc)
        {
            return false;
        }

        Status = ScheduledNotificationStatus.Processing;
        UpdatedAt = nowUtc;
        return true;
    }

    /// <summary>Trả lịch về hàng đợi để worker sau thử lại, hoặc đánh dấu hỏng vĩnh viễn.</summary>
    public bool MarkAsFailed() => MarkAsFailed(DateTime.UtcNow);

    private bool MarkAsFailed(DateTime nowUtc)
    {
        if (Status is ScheduledNotificationStatus.Cancelled)
        {
            return false;
        }

        Status = ScheduledNotificationStatus.Failed;
        UpdatedAt = nowUtc;
        return true;
    }

    /// <summary>
    /// Ghi nhận một lần gửi hỏng: tăng bộ đếm và đặt lịch thử lại có backoff, hoặc kết thúc
    /// vĩnh viễn khi đã hết <see cref="MaxRetries"/>.
    ///
    /// <para><b>Vì sao không đánh dấu Failed ngay.</b> Trước đây chỉ cần một lần lỗi là lịch rơi
    /// vào <c>Failed</c> vĩnh viễn, dù provider (Brevo/FCM) thường chỉ hỏng tạm thời. Người dùng
    /// mất thông báo sau một sự cố kéo dài vài giây.</para>
    /// </summary>
    /// <returns>True nếu còn lượt thử lại, false nếu đã hết retry và lịch chuyển Failed.</returns>
    public bool RecordFailedAttempt(DateTime nowUtc)
    {
        if (Status is ScheduledNotificationStatus.Cancelled
            or ScheduledNotificationStatus.Sent
            or ScheduledNotificationStatus.Failed)
        {
            return false;
        }

        var attempts = RetryCount + 1;
        if (attempts > MaxRetries)
        {
            MarkAsFailed(nowUtc);
            return false;
        }

        Data[KeyRetryCount] = attempts;
        Data[KeyNextAttemptAt] = NextAttemptAtUtc(nowUtc, attempts);
        Status = ScheduledNotificationStatus.Pending;
        UpdatedAt = nowUtc;
        return true;
    }

    /// <summary>Đã hết số lần thử cho phép chưa (không tính lần đang chạy).</summary>
    public bool HasRetriesLeft() => RetryCount < MaxRetries;

    /// <summary>Số lần gửi đã hỏng, đọc từ <see cref="Data"/> (0 = chưa thử lần nào).</summary>
    public int RetryCount
    {
        get => ReadInt(KeyRetryCount);
        private set => Data[KeyRetryCount] = value;
    }

    /// <summary>
    /// Mốc thời gian sớm nhất được thử lại. Worker bỏ qua lịch chưa tới mốc này để tránh
    /// quét nóng mỗi vòng 5 phút khi đang chờ backoff.
    /// </summary>
    public DateTime? NextAttemptAtUtc()
    {
        if (!Data.TryGetValue(KeyNextAttemptAt, out var raw) || raw is null)
        {
            return null;
        }

        return Unwrap(raw) switch
        {
            DateTime dt => dt,
            // jsonb đọc lại trả chuỗi ISO; giá trị gốc trong bộ nhớ là DateTime.
            string s when DateTime.TryParse(
                s, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.RoundtripKind, out var parsed) => parsed,
            _ => null
        };
    }

    /// <summary>Trả về actionCode/payload/attachments/priority mà yêu cầu ban đầu đã lưu.</summary>
    internal bool TryGetOriginalRequest(
        out string? actionCode,
        out Dictionary<string, object>? payload,
        out List<NotificationAttachment>? attachments,
        out NotificationPriority priority)
    {
        actionCode = Unwrap(Data.GetValueOrDefault(KeyActionCode)) as string;
        priority = ReadPriority();

        payload = null;
        if (Data.TryGetValue(KeyPayload, out var rawPayload))
        {
            payload = ReadDictionary(rawPayload);
        }

        attachments = null;
        if (Data.TryGetValue(KeyAttachments, out var rawAttachments))
        {
            attachments = ReadAttachments(rawAttachments);
        }

        return actionCode is not null || payload is not null || attachments is not null;
    }

    /// <summary>
    /// Backoff luỹ thừa có chặn trần: 1, 2, 4, 8… phút. Trần 30 phút để một lịch hỏng do
    /// sự cố kéo dài vẫn thử lại trong phiên đó thay vì nằm im tới lần deploy kế tiếp.
    /// </summary>
    private static DateTime NextAttemptAtUtc(DateTime nowUtc, int attempts)
    {
        var minutes = Math.Min(30, Math.Pow(2, attempts - 1));
        return nowUtc.AddMinutes(minutes);
    }

    /// <summary>
    /// Bóc giá trị vô hướng ra khỏi <c>JsonElement</c> nếu có.
    ///
    /// <para><b>Vì sao cần.</b> Cột <c>Data</c> là jsonb ánh xạ qua
    /// <c>Dictionary&lt;string, object&gt;</c>. Giá trị gốc do code đặt vào (DateTime, int,
    /// string) được đọc lại dưới dạng <c>JsonElement</c> — <c>JsonElement.ToString()</c> cho
    /// chuỗi nhưng <c>as string</c> thì luôn null. Thiếu bước bóc này, mốc backoff và số lần
    /// thử đọc ra null sau khi đi qua database, tức backoff bị bỏ qua âm thầm.</para>
    /// </summary>
    private static object? Unwrap(object? raw)
        => raw is JsonElement { ValueKind: JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False }
            ? raw.ToString()
            : raw;

    private NotificationPriority ReadPriority()
        => Data.TryGetValue(KeyPriority, out var raw)
           && int.TryParse(Unwrap(raw)?.ToString(), System.Globalization.NumberStyles.Integer,
               System.Globalization.CultureInfo.InvariantCulture, out var value)
           && Enum.IsDefined(typeof(NotificationPriority), value)
            ? (NotificationPriority)value
            : NotificationPriority.Normal;

    private int ReadInt(string key)
        => Data.TryGetValue(key, out var raw)
           && int.TryParse(raw?.ToString(), System.Globalization.NumberStyles.Integer,
               System.Globalization.CultureInfo.InvariantCulture, out var value)
            ? value
            : 0;

    /// <summary>
    /// jsonb là <c>Dictionary&lt;string, object&gt;</c> nên giá trị lồng về có thể về dạng
    /// <c>JsonElement</c> tuỳ đường deserialize. Đọc qua JsonElement cho phép cả hai.
    ///
    /// <para><b>Vì sao có nhánh fallback.</b> Ngay sau khi tạo lịch (cùng DbContext) giá trị
    /// vẫn là object gốc do <c>ScheduleNotificationAsync</c> đặt vào — kiểu ẩn danh, không
    /// phải <c>JsonElement</c> và cũng không phải kiểu đích. Nếu chỉ xử lý hai kiểu đó thì
    /// gửi lịch ngay trong cùng scope sẽ mất payload/attachment, còn sau khi đọc lại từ DB
    /// thì lại có — cùng một dữ liệu cho hai kết quả khác nhau. Chuẩn hoá qua JSON cho mọi
    /// kiểu còn lại nên kết quả không phụ thuộc đường đi của đối tượng.</para>
    /// </summary>
    private static Dictionary<string, object>? ReadDictionary(object? raw)
    {
        if (raw is Dictionary<string, object> typed)
        {
            return typed;
        }

        if (raw is JsonElement element && element.ValueKind == JsonValueKind.Object)
        {
            return JsonSerializer.Deserialize<Dictionary<string, object>>(element.GetRawText());
        }

        return raw is null
            ? null
            : JsonSerializer.Deserialize<Dictionary<string, object>>(
                JsonSerializer.Serialize(raw));
    }

    private static List<NotificationAttachment>? ReadAttachments(object? raw)
    {
        List<StoredAttachment>? items = raw switch
        {
            List<NotificationAttachment> typed => typed
                .Select(a => new StoredAttachment(a.FileName, a.FilePath, a.ContentType, a.FileSize))
                .ToList(),
            JsonElement { ValueKind: JsonValueKind.Array } element =>
                JsonSerializer.Deserialize<List<StoredAttachment>>(element.GetRawText()),
            null => null,
            _ => JsonSerializer.Deserialize<List<StoredAttachment>>(JsonSerializer.Serialize(raw))
        };

        return items?
            .Select(i => NotificationAttachment.Restore(i.FileName, i.FilePath, i.ContentType, i.FileSize))
            .ToList();
    }

    /// <summary>
    /// Dữ liệu gốc của attachment khi lên lịch — chỉ giữ trường có giá trị để JSON gọn,
    /// khớp với thứ <c>ScheduleNotificationAsync</c> nhét vào <c>Data</c>.
    /// </summary>
    private sealed record StoredAttachment(string? FileName, string? FilePath, string? ContentType, long FileSize);

    public bool Cancel(DateTime? nowUtc = null)
    {
        if (Status != ScheduledNotificationStatus.Pending)
        {
            return false;
        }

        Status = ScheduledNotificationStatus.Cancelled;
        CancelledAt = nowUtc ?? DateTime.UtcNow;
        UpdatedAt = nowUtc ?? DateTime.UtcNow;
        return true;
    }

    public bool IsDue()
        => ScheduledAt <= DateTime.UtcNow && Status == ScheduledNotificationStatus.Pending;
}

/// <summary>
/// Trạng thái của thông báo lên lịch.
/// </summary>
public enum ScheduledNotificationStatus
{
    Pending = 0,
    Sent = 1,
    Cancelled = 2,
    Failed = 3,

    /// <summary>
    /// Một worker đã nhặt lịch này và đang gửi. Chỉ tồn tại trong thời gian gửi:
    /// worker luôn kết thúc bằng Sent (thành công) hoặc quay về Pending/Failed (lỗi),
    /// nên lịch không bị kẹt vĩnh viễn ở trạng thái này.
    /// </summary>
    Processing = 4
}
