using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Ticketing.Core.Resources;
using Ticketing.Identity.Application;
using Ticketing.Identity.Infrastructure.Persistence.Auth;
using Ticketing.Infrastructure.Middleware;
using Ticketing.Infrastructure.Outbox;

namespace Ticketing.Identity.Api;

/// <summary>
/// Phát lại sự kiện đồng bộ hồ sơ cho toàn bộ người dùng sang module Notification.
///
/// <para><b>Vì sao cần.</b> Notification gửi email/SMS dựa trên bảng mirror
/// <c>NotificationUsers</c>, được đồng bộ bằng event <c>identity.user_profile_changed</c>
/// chỉ phát ra TỪ LÚC sự kiện đó tồn tại. Người dùng đã đăng ký trước đó không có event nào
/// nên vẫn thiếu hàng mirror — kênh Email/SMS của họ tiếp tục bị bỏ qua. Endpoint này là
/// đường sửa chữa: phát lại event cho từng user, consumer upsert nên chạy lại vô hại.</para>
///
/// <para><b>Vì sao không tự chạy lúc khởi động.</b> Worker nền quét toàn bộ bảng users mỗi
/// lần deploy là tải không cần thiết và âm thầm; để admin chủ động gọi khi thực sự cần là
/// rõ ràng và kiểm soát được.</para>
///
/// <para><b>Vận hành.</b> Idempotent — chạy lại nhiều lần không tạo bản ghi trùng. Với dữ
/// liệu lớn nên gọi theo lô nhỏ qua tham số <c>take</c>/<c>skip</c>.</para>
/// </summary>
[ApiController]
[Authorize(Policy = "RequirePermission")]
[Authorize(Policy = "PrivilegedMfa")]
[Route("/api/v1/identity/users/profile-sync")]
public class AdminProfileSyncController : ControllerBase
{
    /// <summary>Trần mỗi lượt gọi để một lần bấm nút không ghi hàng chục nghìn event.</summary>
    private const int MaxBatchSize = 1000;

    private readonly UserManager<ApplicationUser> _users;
    private readonly IOutboxRepository _outbox;
    private readonly ILogger<AdminProfileSyncController> _logger;

    public AdminProfileSyncController(
        UserManager<ApplicationUser> users,
        IOutboxRepository outbox,
        ILogger<AdminProfileSyncController> logger)
    {
        _users = users;
        _outbox = outbox;
        _logger = logger;
    }

    /// <summary>
    /// Phát lại <c>identity.user_profile_changed</c> cho một lô người dùng.
    /// </summary>
    /// <param name="take">Số user tối đa trong lô (mặc định 500, tối đa 1000).</param>
    /// <param name="skip">Bỏ qua N user đầu để chia lô.</param>
    [HttpPost("replay")]
    [RequirePermission("identity.users.read.global")]
    public async Task<IActionResult> Replay([FromQuery] int take = 500, [FromQuery] int skip = 0)
    {
        var batchSize = Math.Clamp(take, 1, MaxBatchSize);
        var offset = Math.Max(0, skip);

        var batch = await _users.Users
            .OrderBy(u => u.Id)
            .Skip(offset)
            .Take(batchSize)
            .Select(u => new { u.Id, u.Email, u.PhoneNumber, u.UserName })
            .ToListAsync(HttpContext.RequestAborted);

        foreach (var user in batch)
        {
            await _outbox.WriteAsync(
                "identity.user",
                user.Id.ToString("D"),
                AccountService.UserProfileChangedEventType,
                new
                {
                    userId = user.Id,
                    email = user.Email,
                    phoneNumber = user.PhoneNumber,
                    username = user.UserName
                },
                HttpContext.RequestAborted);
        }

        _logger.LogInformation(
            "Replayed identity.user_profile_changed for {Count} user(s) (skip={Skip}).",
            batch.Count, offset);

        // remaining = còn bao nhiêu user chưa xét; dùng để client biết còn lô nào nữa.
        var total = await _users.Users.CountAsync(HttpContext.RequestAborted);

        return Ok(ApiResponse<ProfileSyncResult>.Ok(new ProfileSyncResult(
            batch.Count,
            total,
            offset + batch.Count,
            batch.Count == batchSize)));
    }
}

/// <summary>Kết quả một lượt phát lại sự kiện đồng bộ hồ sơ.</summary>
public sealed record ProfileSyncResult(
    int Replayed,
    int TotalUsers,
    int NextSkip,
    bool HasMore);