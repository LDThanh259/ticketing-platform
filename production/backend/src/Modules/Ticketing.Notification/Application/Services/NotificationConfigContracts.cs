using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Application.Services;

/// <summary>Một notification key kèm tập biến hợp lệ, phục vụ màn cấu hình.</summary>
public sealed record NotificationKeyDto(
    string Key,
    string DisplayName,
    int Group,
    IReadOnlyList<string> Variables);

/// <summary>Key theo nhóm hiển thị: "event" hoặc "system".</summary>
public sealed record NotificationKeyGroupDto(string Group, IReadOnlyList<NotificationKeyDto> Keys);

/// <summary>Quyền người gọi đang có trên từng phạm vi cấu hình.</summary>
public sealed record NotificationConfigCapabilitiesDto(
    bool CanManageSystem,
    bool CanManageEventDefaults,
    bool CanManageEvent);

/// <summary>Cấu hình riêng của một phạm vi (một dòng NotificationTemplate).</summary>
public sealed record NotificationScopeConfigDto(
    bool Enabled,
    string Language,
    bool PushEnabled,
    bool EmailEnabled,
    bool SmsEnabled,
    string? PushTitle,
    string? PushContent,
    string? PushImageUrl,
    string? EmailSubject,
    string? EmailHtmlContent,
    string? EmailInlineImageUrl,
    string? SmsTextContent,
    IReadOnlyList<string> Variables,
    int Version,
    DateTime? UpdatedAt);

/// <summary>Nội dung đã render — dùng cho phần xem trước.</summary>
public sealed record NotificationConfigPreviewDto(
    string? PushTitle,
    string? PushContent,
    string? EmailSubject,
    string? EmailBody,
    string? SmsContent);

/// <summary>
/// Cấu hình của một notification key trong phạm vi đang chọn, kèm nguồn đang có hiệu lực.
/// <para><c>Config == null</c> nghĩa là phạm vi này chưa có cấu hình riêng — người quản trị
/// đang thấy và sẽ kế thừa nội dung ở tầng dưới, nêu rõ bằng <c>InheritedFrom</c>.</para>
/// </summary>
public sealed record NotificationConfigDto(
    string Key,
    string DisplayName,
    int Group,
    int Scope,
    Guid? EventId,
    bool CanManage,
    IReadOnlyList<string> Variables,
    NotificationScopeConfigDto? Config,
    /// <summary>"eventSpecific" | "eventDefault" | "system" — null khi chưa có cấu hình nào.</summary>
    string? EffectiveSource,
    /// <summary>Tầng đang được kế thừa khi <c>Config</c> là null; null nghĩa là chưa có gì để kế thừa.</summary>
    string? InheritedFrom,
    bool EffectiveSuppressed,
    NotificationConfigPreviewDto? Preview);

/// <summary>Lưu cấu hình cho (key, phạm vi, event).</summary>
public sealed class SaveNotificationConfigRequest
{
    public string Key { get; set; } = string.Empty;
    public int Scope { get; set; }
    public Guid? EventId { get; set; }
    public bool Enabled { get; set; } = true;
    public string Language { get; set; } = "vi";
    public bool PushEnabled { get; set; } = true;
    public bool EmailEnabled { get; set; }
    public bool SmsEnabled { get; set; }
    public string? PushTitle { get; set; }
    public string? PushContent { get; set; }
    public string? PushImageUrl { get; set; }
    public string? EmailSubject { get; set; }
    public string? EmailHtmlContent { get; set; }
    public string? EmailInlineImageUrl { get; set; }
    public string? SmsTextContent { get; set; }
}

/// <summary>Xem trước nội dung sẽ gửi cho một phạm vi.</summary>
public sealed class PreviewNotificationConfigRequest
{
    public string Key { get; set; } = string.Empty;
    public int Scope { get; set; }
    public Guid? EventId { get; set; }
    /// <summary>Giá trị mẫu theo tập biến hợp lệ của key. Thiếu thì backend tự dựng mẫu.</summary>
    public Dictionary<string, string>? Data { get; set; }
}