using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Ticketing.Core.Contracts;
using Ticketing.Core.Resources;
using Ticketing.Notification.Application.Interfaces;
using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Api.Controllers;

/// <summary>
/// Quản lý template thông báo (admin).
///
/// <para><b>Đây là CRUD template phạm vi HỆ THỐNG.</b> Các template tạo ở đây có
/// <c>Scope = System</c> và không gắn event. Ban tổ chức không được đọc hay sửa: quyền
/// cấu hình thông báo sự kiện nằm ở <see cref="NotificationConfigController"/> với
/// phạm vi event riêng.</para>
///
/// <para>Trước đây endpoint này chỉ có <c>[Authorize]</c> — bất kỳ tài khoản đã đăng nhập
/// nào cũng tạo/sửa được template. <c>[RequirePermission]</c> bắt buộc backend mới là nơi
/// kiểm soát; ẩn nút ở frontend không thay thế được.</para>
/// </summary>
[ApiController]
[Authorize(Policy = "RequirePermission")]
[RequirePermission(NotificationPermissions.SystemTemplates)]
[Route("api/notification-templates")]
public class TemplatesController : ControllerBase
{
    private readonly INotificationDbContext _context;
    private readonly ILogger<TemplatesController> _logger;

    public TemplatesController(INotificationDbContext context, ILogger<TemplatesController> logger)
    {
        _context = context;
        _logger = logger;
    }

    /// <summary>
    /// Danh sách template hệ thống (không kèm versions).
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<ApiResponse<List<TemplateDto>>>> GetAll(CancellationToken ct)
    {
        var templates = await _context.NotificationTemplates
            .AsNoTracking()
            .Where(t => t.Scope == NotificationTemplateScope.System && t.EventId == null)
            .OrderBy(t => t.Code)
            .Select(t => new TemplateDto
            {
                Id = t.Id,
                Code = t.Code,
                Name = t.Name,
                CurrentVersion = t.CurrentVersion,
                IsActive = t.IsActive,
                IsPushEnabled = t.IsPushEnabled,
                IsEmailEnabled = t.IsEmailEnabled,
                IsSmsEnabled = t.IsSmsEnabled
            })
            .ToListAsync(ct);

        return Ok(ApiResponse<List<TemplateDto>>.Ok(templates));
    }

    /// <summary>
    /// Chi tiết template theo ID (kèm versions).
    /// </summary>
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ApiResponse<TemplateDetailDto>>> GetById(Guid id, CancellationToken ct)
    {
        var template = await _context.NotificationTemplates
            .AsNoTracking()
            .Include(t => t.Versions)
            .FirstOrDefaultAsync(
                t => t.Id == id && t.Scope == NotificationTemplateScope.System && t.EventId == null, ct);

        if (template == null)
        {
            return NotFound();
        }

        return Ok(ApiResponse<TemplateDetailDto>.Ok(MapToDetail(template)));
    }

    /// <summary>
    /// Chi tiết template theo Code (kèm versions).
    /// </summary>
    [HttpGet("by-code/{code}")]
    public async Task<ActionResult<ApiResponse<TemplateDetailDto>>> GetByCode(string code, CancellationToken ct)
    {
        var template = await _context.NotificationTemplates
            .AsNoTracking()
            .Include(t => t.Versions)
            .FirstOrDefaultAsync(
                t => t.Code == code && t.Scope == NotificationTemplateScope.System && t.EventId == null, ct);

        if (template == null)
        {
            return NotFound();
        }

        return Ok(ApiResponse<TemplateDetailDto>.Ok(MapToDetail(template)));
    }

    /// <summary>
    /// Tạo template mới.
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<ApiResponse<TemplateDto>>> Create(
        [FromBody] CreateTemplateRequest request, CancellationToken ct)
    {
        // Unique theo phạm vi: cùng một key vẫn có thể tồn tại ở EventDefault/EventSpecific,
// nên phải khoanh đúng phạm vi System — nếu không sẽ trùng unique index và 409 sai lý do.
        if (await _context.NotificationTemplates.AnyAsync(
                t => t.Code == request.Code
                     && t.Scope == NotificationTemplateScope.System
                     && t.EventId == null, ct))
        {
            return Conflict();
        }

        var template = NotificationTemplate.Create(request.Code, request.Name);
        template.UpdateChannelConfig(request.IsPushEnabled, request.IsEmailEnabled, request.IsSmsEnabled);

        _context.NotificationTemplates.Add(template);
        await _context.SaveChangesAsync(ct);

        _logger.LogInformation("Created notification template: {Code}", template.Code);

        var dto = new TemplateDto
        {
            Id = template.Id,
            Code = template.Code,
            Name = template.Name,
            CurrentVersion = template.CurrentVersion,
            IsActive = template.IsActive,
            IsPushEnabled = template.IsPushEnabled,
            IsEmailEnabled = template.IsEmailEnabled,
            IsSmsEnabled = template.IsSmsEnabled
        };

        return CreatedAtAction(nameof(GetById), new { id = template.Id },
            ApiResponse<TemplateDto>.Ok(dto, "Template created successfully"));
    }

    /// <summary>
    /// Cập nhật tên và cấu hình kênh của template.
    /// </summary>
    [HttpPut("{id:guid}")]
    public async Task<ActionResult<ApiResponse<bool>>> Update(
        Guid id, [FromBody] UpdateTemplateRequest request, CancellationToken ct)
    {
        var template = await _context.NotificationTemplates.FirstOrDefaultAsync(
            t => t.Id == id && t.Scope == NotificationTemplateScope.System && t.EventId == null, ct);
        if (template == null)
        {
            return NotFound();
        }

        template.UpdateChannelConfig(request.IsPushEnabled, request.IsEmailEnabled, request.IsSmsEnabled);
        await _context.SaveChangesAsync(ct);

        return Ok(ApiResponse<bool>.Ok(true, "Template updated"));
    }

    /// <summary>
    /// Danh sách versions của template.
    /// </summary>
    [HttpGet("{id:guid}/versions")]
    public async Task<ActionResult<ApiResponse<List<TemplateVersionDto>>>> GetVersions(Guid id, CancellationToken ct)
    {
        var isSystemTemplate = await _context.NotificationTemplates
            .AsNoTracking()
            .AnyAsync(t => t.Id == id && t.Scope == NotificationTemplateScope.System && t.EventId == null, ct);
        if (!isSystemTemplate) return NotFound();

        var versions = await _context.NotificationTemplateVersions
            .AsNoTracking()
            .Where(v => v.TemplateId == id)
            .OrderByDescending(v => v.Version)
            .Select(v => MapVersionToDto(v))
            .ToListAsync(ct);

        return Ok(ApiResponse<List<TemplateVersionDto>>.Ok(versions));
    }

    /// <summary>
    /// Chi tiết một version.
    /// </summary>
    [HttpGet("{id:guid}/versions/{versionId:guid}")]
    public async Task<ActionResult<ApiResponse<TemplateVersionDto>>> GetVersion(
        Guid id, Guid versionId, CancellationToken ct)
    {
        var version = await _context.NotificationTemplateVersions
            .AsNoTracking()
            .Where(v => v.TemplateId == id && v.Id == versionId)
            .Where(v => _context.NotificationTemplates.Any(t =>
                t.Id == id && t.Scope == NotificationTemplateScope.System && t.EventId == null))
            .FirstOrDefaultAsync(ct);

        if (version == null)
        {
            return NotFound();
        }

        return Ok(ApiResponse<TemplateVersionDto>.Ok(MapVersionToDto(version)));
    }

    /// <summary>
    /// Thêm version mới (tự động tăng số version).
    ///
    /// <para><b>Vì sao phải khoá.</b> Trước đây đọc <c>maxVersion</c> rồi insert là hai
    /// thao tác rời nhau không khoá. Hai request đồng thời cùng đọc max = 3 sẽ cùng tạo
    /// version 4, và <c>CurrentVersion</c> được cập nhật ở một lần ghi riêng — để lại trạng
    /// thái version không nhất quán. Nay toàn bộ thao tác nằm trong một transaction và giữ
    /// khoá hàng của template, nên request thứ hai phải chờ rồi mới đọc max đúng.</para>
    /// </summary>
    [HttpPost("{id:guid}/versions")]
    public async Task<ActionResult<ApiResponse<TemplateVersionDto>>> AddVersion(
        Guid id, [FromBody] CreateTemplateVersionRequest request, CancellationToken ct)
    {
        var exists = await _context.NotificationTemplates
            .AsNoTracking()
            .AnyAsync(t => t.Id == id && t.Scope == NotificationTemplateScope.System && t.EventId == null, ct);

        if (!exists)
        {
            return NotFound();
        }

        var isRelational = _context.Database.IsRelational();
        await using var transaction = isRelational
            ? await _context.Database.BeginTransactionAsync(ct)
            : null;

        // Row-level lock trên chính template: chặn hai request thêm version chạy song song
        // trên cùng một template. Các template khác không bị chặn.
        if (isRelational)
        {
            await _context.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT \"Id\" FROM \"NotificationTemplates\" WHERE \"Id\" = {id} FOR UPDATE", ct);
        }

        var maxVersion = await _context.NotificationTemplateVersions
            .Where(v => v.TemplateId == id)
            .MaxAsync(v => (int?)v.Version, ct) ?? 0;
        var nextVersion = maxVersion + 1;

        var newVersion = NotificationTemplateVersion.Create(
            id, nextVersion,
            request.PushTitle ?? string.Empty,
            request.PushContent ?? string.Empty,
            request.PushImageUrl ?? string.Empty,
            request.EmailSubject ?? string.Empty,
            request.EmailHtmlContent ?? string.Empty,
            request.EmailInlineImageUrl ?? string.Empty,
            request.SmsTextContent ?? string.Empty,
            request.Variables ?? new List<string>(),
            request.Language ?? "vi");

        _context.NotificationTemplateVersions.Add(newVersion);
        await _context.SaveChangesAsync(ct);

        // Cập nhật CurrentVersion trong cùng transaction bằng ExecuteUpdateAsync (tránh
        // concurrency check trên parent). Cùng transaction với insert nên không còn trạng
        // thái "có version nhưng CurrentVersion chưa trỏ tới".
        await _context.NotificationTemplates
            .Where(t => t.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.CurrentVersion, nextVersion), ct);

        if (transaction is not null)
        {
            await transaction.CommitAsync(ct);
        }

        _logger.LogInformation("Added version {Version} to template {Id}", nextVersion, id);

        return CreatedAtAction(
            nameof(GetVersion),
            new { id, versionId = newVersion.Id },
            ApiResponse<TemplateVersionDto>.Ok(MapVersionToDto(newVersion), $"Version {nextVersion} created"));
    }

    private static TemplateDetailDto MapToDetail(NotificationTemplate t) => new()
    {
        Id = t.Id,
        Code = t.Code,
        Name = t.Name,
        CurrentVersion = t.CurrentVersion,
        IsActive = t.IsActive,
        IsPushEnabled = t.IsPushEnabled,
        IsEmailEnabled = t.IsEmailEnabled,
        IsSmsEnabled = t.IsSmsEnabled,
        Versions = t.Versions?.Select(MapVersionToDto).ToList() ?? new()
    };

    private static TemplateVersionDto MapVersionToDto(NotificationTemplateVersion v) => new()
    {
        Id = v.Id,
        TemplateId = v.TemplateId,
        Version = v.Version,
        PushTitle = v.PushTitle,
        PushContent = v.PushContent,
        PushImageUrl = v.PushImageUrl,
        EmailSubject = v.EmailSubject,
        EmailHtmlContent = v.EmailHtmlContent,
        EmailInlineImageUrl = v.EmailInlineImageUrl,
        SmsTextContent = v.SmsTextContent,
        Variables = v.Variables,
        Language = v.Language
    };
}

public class TemplateDto
{
    public Guid Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int CurrentVersion { get; set; }
    public bool IsActive { get; set; }
    public bool IsPushEnabled { get; set; }
    public bool IsEmailEnabled { get; set; }
    public bool IsSmsEnabled { get; set; }
}

public class TemplateDetailDto : TemplateDto
{
    public List<TemplateVersionDto> Versions { get; set; } = new();
}

public class TemplateVersionDto
{
    public Guid Id { get; set; }
    public Guid TemplateId { get; set; }
    public int Version { get; set; }
    public string? PushTitle { get; set; }
    public string? PushContent { get; set; }
    public string? PushImageUrl { get; set; }
    public string? EmailSubject { get; set; }
    public string? EmailHtmlContent { get; set; }
    public string? EmailInlineImageUrl { get; set; }
    public string? SmsTextContent { get; set; }
    public List<string>? Variables { get; set; }
    public string? Language { get; set; }
}

public class CreateTemplateRequest
{
    /// <summary>Mã template duy nhất (dùng hằng số trong NotificationTemplateConstants khi có thể).</summary>
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsPushEnabled { get; set; } = true;
    public bool IsEmailEnabled { get; set; } = false;
    public bool IsSmsEnabled { get; set; } = false;
}

public class UpdateTemplateRequest
{
    public bool IsPushEnabled { get; set; }
    public bool IsEmailEnabled { get; set; }
    public bool IsSmsEnabled { get; set; }
}

public class CreateTemplateVersionRequest
{
    public string? PushTitle { get; set; }
    public string? PushContent { get; set; }
    public string? PushImageUrl { get; set; }
    public string? EmailSubject { get; set; }
    public string? EmailHtmlContent { get; set; }
    public string? EmailInlineImageUrl { get; set; }
    public string? SmsTextContent { get; set; }
    public List<string>? Variables { get; set; }
    public string? Language { get; set; } = "vi";
}
