using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Filters;
using Ticketing.Identity.Domain;

namespace Ticketing.Identity.Infrastructure;

/// <summary>
/// Handler cho policy "PrivilegedMfa" (IDENTITY-042):
///
///   - Chưa xác thực → không Succeed (authorization upstream quyết 401/403). Kiểm tra
///     này LUÔN chạy trước, kể cả khi MfaOptions.Enabled = false: fail-open chỉ bỏ
///     qua bằng chứng MFA, không bao giờ bỏ qua xác thực.
///   - MfaOptions.Enabled = false → Succeed (fail-open: rollback/môi trường chưa
///     có MFA ở IdP — phải log rõ lúc startup, xem IdentityModuleExtensions).
///   - Phiên đã xác thực nhưng KHÔNG có bằng chứng MFA (acr/amr) → Fail (403)
///     fail-closed, KHÔNG phân biệt role: endpoint đã khai [Authorize] policy này
///     là endpoint đặc quyền, ai tới đây cũng phải có phiên mạnh.
///   - Có bằng chứng MFA → Succeed + log access (actor, path, acr/amr, roles) —
///     không log token/secret/payload.
///
/// Bằng chứng chỉ được đọc từ ClaimsPrincipal — principal luôn được dựng từ token
/// server validate (session BFF lưu server-side hoặc bearer JWT đã kiểm chữ ký) —
/// nên request/body client không thể tự gán acr/amr/roles.
/// </summary>
public sealed class PrivilegedMfaAuthorizationHandler(
    MfaOptions options,
    ILogger<PrivilegedMfaAuthorizationHandler> logger)
    : AuthorizationHandler<PrivilegedMfaRequirement>
{
    private const string DenyLogMessage =
        "Privileged action denied: strong authentication (MFA) is required. "
        + "Actor={Actor} Path={Path} Roles={Roles} Acr={Acr} Amr={Amr} IsPrivilegedRole={IsPrivilegedRole}";

    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PrivilegedMfaRequirement requirement)
    {
        var user = context.User;
        if (user.Identity?.IsAuthenticated != true)
        {
            // Chưa xác thực: để authorization upstream trả 401/403 theo chuẩn hiện có.
            // Đặt TRƯỚC nhánh fail-open bên dưới — nếu không, Mfa:Enabled=false sẽ mở
            // cửa cho cả request anonymous vì policy này không có RequireAuthenticatedUser.
            return Task.CompletedTask;
        }

        if (!options.Enabled)
        {
            // Feature off (dev/rollback) — chỉ bỏ qua bằng chứng MFA, không bỏ xác thực.
            context.Succeed(requirement);
            return Task.CompletedTask;
        }

        var httpContext = (context.Resource as AuthorizationFilterContext)?.HttpContext
                          ?? context.Resource as HttpContext;
        var path = httpContext?.Request.Path.ToString() ?? "<unknown>";

        var evidence = AuthenticationStrengthEvaluator.Evaluate(user, options);
        if (evidence.IsStrong)
        {
            logger.LogInformation(
                "Privileged action allowed. Actor={Actor} Path={Path} Roles={Roles} Acr={Acr} Amr={Amr}",
                UserId(user), path, Roles(user), Summarize(evidence.Acr), Summarize(evidence.Amr));
            context.Succeed(requirement);
            return Task.CompletedTask;
        }

        // Deny. Chỉ log đầy đủ khi actor có vai trò đặc quyền (tránh spam log khi
        // tài khoản thường dò endpoint admin — họ sẽ bị chặn ở tầng permission).
        var roles = AuthenticationStrengthEvaluator.GetRoleClaims(user);
        var isPrivileged = roles.Count > 0
            && options.PrivilegedRoles.Any(r => roles.Contains(r, StringComparer.OrdinalIgnoreCase));
        if (isPrivileged)
        {
            logger.LogWarning(
                DenyLogMessage,
                UserId(user), path, Summarize(roles), Summarize(evidence.Acr), Summarize(evidence.Amr), true);
        }
        else
        {
            logger.LogDebug(DenyLogMessage,
                UserId(user), path, Summarize(roles), Summarize(evidence.Acr), Summarize(evidence.Amr), false);
        }

        context.Fail();
        return Task.CompletedTask;
    }

    private static string? UserId(ClaimsPrincipal user) => user.FindFirst("sub")?.Value;

    private static string Roles(ClaimsPrincipal user) => Summarize(AuthenticationStrengthEvaluator.GetRoleClaims(user));

    private static string Summarize(IReadOnlyList<string> values) =>
        values.Count == 0 ? "<none>" : string.Join(",", values);
}
