using Microsoft.AspNetCore.Authorization;
using Ticketing.Identity;

namespace Ticketing.Identity.Domain;

/// <summary>
/// Requirement cho policy "PrivilegedMfa" (IDENTITY-042). Áp lên endpoint/action
/// đặc quyền (admin/review/refund) — request chỉ được xử lý khi phiên đã xác thực
/// MẠNH (bằng chứng acr/amr từ token do server validate). Không bao giờ tin
/// flag/AutoApprove/claim do client tự gửi.
/// </summary>
public sealed class PrivilegedMfaRequirement : IAuthorizationRequirement { }
