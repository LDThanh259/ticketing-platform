using Microsoft.EntityFrameworkCore;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.Notification.Application.Interfaces;
using Ticketing.Notification.Domain.Constants;
using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Application.Services;

/// <summary>
/// Đọc/ghi cấu hình template theo phạm vi cho màn cấu hình.
/// Phân quyền do controller kiểm (mỗi phạm vi một permission riêng); service này chỉ
/// lo chuyện dữ liệu và quy tắc phạm vi.
/// </summary>
public interface INotificationConfigService
{
    IReadOnlyList<NotificationKeyGroupDto> GetKeyGroups();

    Task<NotificationConfigDto> GetConfigAsync(
        string key,
        NotificationTemplateScope scope,
        Guid? eventId,
        bool canManage,
        CancellationToken cancellationToken = default);

    Task<NotificationConfigDto> SaveAsync(
        SaveNotificationConfigRequest request,
        bool canManage,
        CancellationToken cancellationToken = default);

    Task<NotificationConfigPreviewDto> PreviewAsync(
        PreviewNotificationConfigRequest request,
        CancellationToken cancellationToken = default);
}

public sealed class NotificationConfigService : INotificationConfigService
{
    private readonly INotificationDbContext _context;
    private readonly ITemplateRenderingService _renderer;

    public NotificationConfigService(INotificationDbContext context, ITemplateRenderingService renderer)
    {
        _context = context;
        _renderer = renderer;
    }

    public IReadOnlyList<NotificationKeyGroupDto> GetKeyGroups() =>
    [
        new NotificationKeyGroupDto("event", NotificationKeyCatalog.All
            .Where(d => d.Group == NotificationKeyGroup.Event)
            .Select(ToDto).ToList()),
        new NotificationKeyGroupDto("system", NotificationKeyCatalog.All
            .Where(d => d.Group == NotificationKeyGroup.System)
            .Select(ToDto).ToList()),
    ];

    public async Task<NotificationConfigDto> GetConfigAsync(
        string key,
        NotificationTemplateScope scope,
        Guid? eventId,
        bool canManage,
        CancellationToken cancellationToken = default)
    {
        var definition = RequireKnownKey(key);
        var normalizedScope = NormalizeScope(definition, scope);
        var normalizedEventId = NormalizeEventId(normalizedScope, eventId);

        var own = await LoadOwnAsync(key, normalizedScope, normalizedEventId, cancellationToken);
        var effective = await ResolveEffectiveAsync(key, normalizedScope, normalizedEventId, cancellationToken);

        return await BuildAsync(
            definition, normalizedScope, normalizedEventId, own, effective, canManage, cancellationToken);
    }

    public async Task<NotificationConfigDto> SaveAsync(
        SaveNotificationConfigRequest request,
        bool canManage,
        CancellationToken cancellationToken = default)
    {
        var definition = RequireKnownKey(request.Key);
        var scope = NormalizeScope(definition, (NotificationTemplateScope)request.Scope);
        var eventId = NormalizeEventId(scope, request.EventId);

        ValidateContent(definition.Key, request);

        var template = await _context.NotificationTemplates
            .Include(t => t.Versions)
            .FirstOrDefaultAsync(
                t => t.Code == definition.Key && t.Scope == scope && t.EventId == eventId,
                cancellationToken);

        if (template is null)
        {
            template = NotificationTemplate.Create(
                definition.Key, definition.DisplayName, scope, eventId);
            template.UpdateChannelConfig(request.PushEnabled, request.EmailEnabled, request.SmsEnabled);
            template.SetActive(request.Enabled);
            template.AddVersion(
                request.PushTitle ?? string.Empty,
                request.PushContent ?? string.Empty,
                request.PushImageUrl ?? string.Empty,
                request.EmailSubject ?? string.Empty,
                request.EmailHtmlContent ?? string.Empty,
                request.EmailInlineImageUrl ?? string.Empty,
                request.SmsTextContent ?? string.Empty,
                [.. definition.Variables],
                Language(request.Language));
            _context.NotificationTemplates.Add(template);
        }
        else
        {
            template.UpdateChannelConfig(request.PushEnabled, request.EmailEnabled, request.SmsEnabled);
            template.SetActive(request.Enabled);
            template.AddVersion(
                request.PushTitle ?? string.Empty,
                request.PushContent ?? string.Empty,
                request.PushImageUrl ?? string.Empty,
                request.EmailSubject ?? string.Empty,
                request.EmailHtmlContent ?? string.Empty,
                request.EmailInlineImageUrl ?? string.Empty,
                request.SmsTextContent ?? string.Empty,
                [.. definition.Variables],
                Language(request.Language));
        }

        await _context.SaveChangesAsync(cancellationToken);

        var effective = await ResolveEffectiveAsync(definition.Key, scope, eventId, cancellationToken);
        return await BuildAsync(
            definition, scope, eventId, template, effective, canManage, cancellationToken);
    }

    public async Task<NotificationConfigPreviewDto> PreviewAsync(
        PreviewNotificationConfigRequest request,
        CancellationToken cancellationToken = default)
    {
        var definition = RequireKnownKey(request.Key);
        var scope = NormalizeScope(definition, (NotificationTemplateScope)request.Scope);
        var eventId = NormalizeEventId(scope, request.EventId);

        var data = BuildSampleData(definition.Key, request.Data);

        var resolution = await ResolveEffectiveAsync(definition.Key, scope, eventId, cancellationToken);
        if (resolution.Template is null)
        {
            // Không có cấu hình nào ở phạm vi này và các tầng dưới — preview vẫn phải
            // phản ánh đúng cơ chế fallback sẽ dùng lúc dispatch.
            var fallback = NotificationFallbackDefaults.Render(definition.Key, data);
            return new NotificationConfigPreviewDto(
                fallback.PushTitle, fallback.PushContent,
                fallback.EmailSubject, fallback.EmailBody, fallback.SmsContent);
        }

        var content = await _renderer.RenderAsync(resolution.Template, data);
        return new NotificationConfigPreviewDto(
            content.PushTitle, content.PushContent,
            content.EmailSubject, content.EmailBody, content.SmsContent);
    }

    // ------------------------------------------------------------------
    // Scope rules
    // ------------------------------------------------------------------

    private static NotificationKeyDefinition RequireKnownKey(string key) =>
        NotificationKeyCatalog.Find(key ?? string.Empty)
        ?? throw new ValidationException(
            BusinessErrorCodes.NotificationKeyUnknown,
            $"Unknown notification key '{key}'.");

    /// <summary>
    /// Phạm vi phải khớp nhóm của key: key hệ thống chỉ cấu hình ở phạm vi System,
    /// key sự kiện chỉ ở EventDefault/EventSpecific. Cấu hình sự kiện không được
    /// ghi đè template hệ thống và ngược lại.
    /// </summary>
    private static NotificationTemplateScope NormalizeScope(
        NotificationKeyDefinition definition, NotificationTemplateScope requested)
    {
        var isSystemKey = definition.Group == NotificationKeyGroup.System;
        NotificationTemplateScope[] allowed = isSystemKey
            ? [NotificationTemplateScope.System]
            : [NotificationTemplateScope.EventDefault, NotificationTemplateScope.EventSpecific];

        if (!allowed.Contains(requested))
        {
            throw new ValidationException(
                BusinessErrorCodes.ValidationError,
                isSystemKey
                    ? $"Notification key '{definition.Key}' is a system notification and only supports the System scope."
                    : $"Notification key '{definition.Key}' is an event notification and does not support the System scope.");
        }

        return requested;
    }

    /// <summary>Chỉ phạm vi EventSpecific mới mang EventId; hai phạm vi còn lại luôn null.</summary>
    private static Guid? NormalizeEventId(NotificationTemplateScope scope, Guid? eventId) =>
        scope == NotificationTemplateScope.EventSpecific
            ? eventId ?? throw new ValidationException(
                BusinessErrorCodes.ValidationError, "Event scope requires eventId.")
            : null;

    /// <summary>
    /// Chặn lưu nội dung sai: biến chưa khai báo và cú pháp <c>{{...}}</c> hỏng đều bị
    /// từ chối trước khi chạm DB.
    /// </summary>
    private static void ValidateContent(string key, SaveNotificationConfigRequest request)
    {
        var result = NotificationTemplateValidator.Validate(key, new Dictionary<string, string?>
        {
            ["pushTitle"] = request.PushTitle,
            ["pushContent"] = request.PushContent,
            ["pushImageUrl"] = request.PushImageUrl,
            ["emailSubject"] = request.EmailSubject,
            ["emailHtmlContent"] = request.EmailHtmlContent,
            ["emailInlineImageUrl"] = request.EmailInlineImageUrl,
            ["smsTextContent"] = request.SmsTextContent,
        });

        if (result.IsValid)
        {
            return;
        }

        var errors = result.Issues
            .GroupBy(i => i.Field)
            .ToDictionary(g => g.Key, g => g.Select(i => i.Message).Distinct().ToArray());

        throw new ValidationException(
            BusinessErrorCodes.NotificationTemplateVariableInvalid,
            "Template contains undeclared variables or invalid syntax.",
            errors);
    }

    /// <summary>
    /// Dữ liệu preview chỉ được chứa biến của key — biến lạ bị bỏ, và biến thiếu thì
    /// lấy giá trị mẫu để preview luôn render đủ.
    /// </summary>
    private static Dictionary<string, object> BuildSampleData(
        string key, IReadOnlyDictionary<string, string>? provided)
    {
        var allowed = NotificationTemplateValidator.AllowedVariables(key);
        var data = NotificationTemplateValidator.SampleData(key);

        if (provided is null)
        {
            return data;
        }

        foreach (var variable in allowed)
        {
            if (provided.TryGetValue(variable, out var value) && !string.IsNullOrEmpty(value))
            {
                data[variable] = value;
            }
        }

        return data;
    }

    private static string Language(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "vi" : value.Trim().ToLowerInvariant();

    // ------------------------------------------------------------------
    // Queries
    // ------------------------------------------------------------------

    private Task<NotificationTemplate?> LoadOwnAsync(
        string key, NotificationTemplateScope scope, Guid? eventId, CancellationToken cancellationToken) =>
        _context.NotificationTemplates
            .Include(t => t.Versions)
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Code == key && t.Scope == scope && t.EventId == eventId, cancellationToken);

    /// <summary>
    /// Nguồn đang có hiệu lực — cùng thứ tự với lúc dispatch: cấu hình riêng của phạm vi
    /// này trước, rồi mới tới tầng kế thừa. Dùng lại đúng bộ quy tắc đó để màn cấu hình
    /// không hiển thị khác với điều hệ thống thực sự gửi.
    /// </summary>
    private async Task<NotificationTemplateResolution> ResolveEffectiveAsync(
        string key, NotificationTemplateScope scope, Guid? eventId, CancellationToken cancellationToken)
    {
        // Phạm vi đang xem luôn là tầng ưu tiên cao nhất: nếu có dòng riêng thì nó có hiệu lực,
        // kể cả khi bị tắt (lựa chọn có chủ ý → không rơi xuống tầng dưới).
        if (scope == NotificationTemplateScope.System)
        {
            var system = await LoadOwnAsync(key, NotificationTemplateScope.System, null, cancellationToken);
            return Evaluate(system, NotificationTemplateSource.System);
        }

        if (scope == NotificationTemplateScope.EventSpecific)
        {
            var own = await LoadOwnAsync(key, NotificationTemplateScope.EventSpecific, eventId, cancellationToken);
            return own is not null
                ? Evaluate(own, NotificationTemplateSource.EventSpecific)
                : await ResolveEventFallbackAsync(key, eventId, cancellationToken);
        }

        // EventDefault: dòng riêng của phạm vi này, hoặc kế thừa từ cấu hình hệ thống.
        var eventDefault = await LoadOwnAsync(key, NotificationTemplateScope.EventDefault, null, cancellationToken);
        if (eventDefault is not null)
        {
            return Evaluate(eventDefault, NotificationTemplateSource.EventDefault);
        }

        var systemTemplate = await LoadOwnAsync(key, NotificationTemplateScope.System, null, cancellationToken);
        return systemTemplate is not null
            ? NotificationTemplateResolution.FromTemplate(systemTemplate, NotificationTemplateSource.System)
            : NotificationTemplateResolution.None;
    }

    private async Task<NotificationTemplateResolution> ResolveEventFallbackAsync(
        string key, Guid? eventId, CancellationToken cancellationToken)
    {
        // Cùng chuỗi với NotificationTemplateResolver: riêng event → mặc định admin.
        var own = await LoadOwnAsync(key, NotificationTemplateScope.EventSpecific, eventId, cancellationToken);
        if (own is not null)
        {
            return Evaluate(own, NotificationTemplateSource.EventSpecific);
        }

        var fallback = await LoadOwnAsync(key, NotificationTemplateScope.EventDefault, null, cancellationToken);
        if (fallback is not null)
        {
            return Evaluate(fallback, NotificationTemplateSource.EventDefault);
        }

        // Template hệ thống không thuộc chuỗi của thông báo sự kiện.
        return NotificationTemplateResolution.None;
    }

    private static NotificationTemplateResolution Evaluate(
        NotificationTemplate? template, NotificationTemplateSource source) =>
        template is null
            ? NotificationTemplateResolution.None
            : template.IsActive
                ? NotificationTemplateResolution.FromTemplate(template, source)
                : NotificationTemplateResolution.SuppressedByConfig;

    private static NotificationKeyDto ToDto(NotificationKeyDefinition d) =>
        new(d.Key, d.DisplayName, (int)d.Group, d.Variables);

    private async Task<NotificationConfigDto> BuildAsync(
        NotificationKeyDefinition definition,
        NotificationTemplateScope scope,
        Guid? eventId,
        NotificationTemplate? own,
        NotificationTemplateResolution effective,
        bool canManage,
        CancellationToken cancellationToken)
    {
        var config = own is null ? null : ToScopeConfig(own);

        NotificationConfigPreviewDto? preview = null;
        if (effective.Template is { } template)
        {
            var content = await _renderer.RenderAsync(
                template, NotificationTemplateValidator.SampleData(definition.Key));
            preview = new NotificationConfigPreviewDto(
                content.PushTitle, content.PushContent,
                content.EmailSubject, content.EmailBody, content.SmsContent);
        }

        return new NotificationConfigDto(
            definition.Key,
            definition.DisplayName,
            (int)definition.Group,
            (int)scope,
            eventId,
            canManage,
            definition.Variables,
            config,
            effective.Source?.ToString().ToLowerInvariant(),
            config is null ? effective.Source?.ToString().ToLowerInvariant() : null,
            effective.Suppressed,
            preview);
    }

    private static NotificationScopeConfigDto ToScopeConfig(NotificationTemplate template)
    {
        var version = template.GetCurrentVersion();
        return new NotificationScopeConfigDto(
            template.IsActive,
            version?.Language ?? "vi",
            template.IsPushEnabled,
            template.IsEmailEnabled,
            template.IsSmsEnabled,
            version?.PushTitle,
            version?.PushContent,
            version?.PushImageUrl,
            version?.EmailSubject,
            version?.EmailHtmlContent,
            version?.EmailInlineImageUrl,
            version?.SmsTextContent,
            version?.Variables ?? (IReadOnlyList<string>)Array.Empty<string>(),
            template.CurrentVersion,
            template.UpdatedAt);
    }
}