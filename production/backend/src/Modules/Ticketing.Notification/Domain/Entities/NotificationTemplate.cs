namespace Ticketing.Notification.Domain.Entities;

/// <summary>
/// Mẫu thông báo (template) với các phiên bản nội dung theo ngôn ngữ.
/// </summary>
public class NotificationTemplate
{
    public Guid Id { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public int CurrentVersion { get; private set; }
    public bool IsActive { get; private set; }
    public bool IsPushEnabled { get; private set; }
    public bool IsEmailEnabled { get; private set; }
    public bool IsSmsEnabled { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? UpdatedAt { get; private set; }

    public List<NotificationTemplateVersion> Versions { get; private set; } = new();

    private NotificationTemplate() { }

    public static NotificationTemplate Create(string code, string name)
        => new()
        {
            Id = Guid.NewGuid(),
            Code = code,
            Name = name,
            CurrentVersion = 1,
            IsActive = true,
            IsPushEnabled = true,
            IsEmailEnabled = false,
            IsSmsEnabled = false,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

    public void UpdateChannelConfig(bool push, bool email, bool sms)
    {
        IsPushEnabled = push;
        IsEmailEnabled = email;
        IsSmsEnabled = sms;
        UpdatedAt = DateTime.UtcNow;
    }

    public void AddVersion(
        string pushTitle,
        string pushContent,
        string pushImageUrl,
        string emailSubject,
        string emailHtmlContent,
        string emailInlineImageUrl,
        string smsTextContent,
        List<string> variables,
        string language = "en")
    {
        CurrentVersion++;
        Versions.Add(NotificationTemplateVersion.Create(
            Id, CurrentVersion,
            pushTitle, pushContent, pushImageUrl,
            emailSubject, emailHtmlContent, emailInlineImageUrl,
            smsTextContent,
            variables, language));
        UpdatedAt = DateTime.UtcNow;
    }

    public NotificationTemplateVersion? GetCurrentVersion()
        => Versions.FirstOrDefault(v => v.Version == CurrentVersion);
}

/// <summary>
/// Phiên bản nội dung của template.
/// </summary>
public class NotificationTemplateVersion
{
    public Guid Id { get; private set; }
    public Guid TemplateId { get; private set; }
    public int Version { get; private set; }

    public string PushTitle { get; private set; } = string.Empty;
    public string PushContent { get; private set; } = string.Empty;
    public string PushImageUrl { get; private set; } = string.Empty;

    public string EmailSubject { get; private set; } = string.Empty;
    public string EmailHtmlContent { get; private set; } = string.Empty;
    public string EmailInlineImageUrl { get; private set; } = string.Empty;

    public string SmsTextContent { get; private set; } = string.Empty;

    public List<string> Variables { get; private set; } = new();
    public string Language { get; private set; } = "vi";
    public DateTime CreatedAt { get; private set; }

    public NotificationTemplate? Template { get; private set; }

    private NotificationTemplateVersion() { }

    public static NotificationTemplateVersion Create(
        Guid templateId,
        int version,
        string pushTitle,
        string pushContent,
        string pushImageUrl,
        string emailSubject,
        string emailHtmlContent,
        string emailInlineImageUrl,
        string smsTextContent,
        List<string> variables,
        string language)
        => new()
        {
            Id = Guid.NewGuid(),
            TemplateId = templateId,
            Version = version,
            PushTitle = pushTitle,
            PushContent = pushContent,
            PushImageUrl = pushImageUrl,
            EmailSubject = emailSubject,
            EmailHtmlContent = emailHtmlContent,
            EmailInlineImageUrl = emailInlineImageUrl,
            SmsTextContent = smsTextContent,
            Variables = variables ?? new List<string>(),
            Language = language,
            CreatedAt = DateTime.UtcNow
        };

    /// <summary>
    /// Render chuẩn: chỉ hỗ trợ cú pháp {{key}}.
    /// </summary>
    public string RenderField(string? template, Dictionary<string, object> data)
    {
        if (string.IsNullOrEmpty(template))
        {
            return string.Empty;
        }

        var result = template;
        foreach (var kvp in data)
        {
            result = result.Replace($"{{{{{kvp.Key}}}}}", kvp.Value?.ToString() ?? string.Empty);
        }

        return result;
    }
}
