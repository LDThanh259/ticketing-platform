using System.Security.Claims;

namespace Ticketing.Identity.Infrastructure;

/// <summary>Kết quả đánh giá bằng chứng xác thực mạnh (MFA) trên principal.</summary>
public sealed record AuthenticationStrengthEvidence(
    bool IsStrong,
    IReadOnlyList<string> Acr,
    IReadOnlyList<string> Amr);

/// <summary>
/// Policy mapping "verified" acr/amr (IDENTITY-042, yêu cầu 1): ánh xạ phía server
/// quyết định một principal có được coi là xác thực MẠNH hay không.
///
/// Principal được dựng từ TOKEN DO SERVER VALIDATE:
///   - BFF session: SessionService.GetPrincipalFromSession đọc claim từ
///     id_token/access_token mà server nhận từ token endpoint Keycloak (lưu phía
///     server, browser chỉ giữ opaque session secret);
///   - Bearer JWT: JwtBearer validate chữ ký/issuer/audience/lifetime trước khi
///     claim được đưa vào principal.
///
/// Vì vậy không có đường nào để client tự khai báo acr/amr vào principal: cookie
/// session là secret random (tra cứu bằng hash), và JWT tự ký bị từ chối 401.
/// Phần đánh giá này chỉ so khớp claim với cấu hình realm (MfaOptions) — không
/// hardcode giá trị và không bao giờ đọc acr/amr từ request/body client.
/// </summary>
public static class AuthenticationStrengthEvaluator
{
    /// <summary>
    /// Strong khi: có ít nhất một `acr` trong VerifiedAcrValues HOẶC có ít nhất một
    /// `amr` trong MfaAmrValues (any-of). Thiếu cả hai, hoặc chỉ có password/giá trị
    /// không thuộc danh sách → không strong (deny fail-closed).
    /// </summary>
    public static AuthenticationStrengthEvidence Evaluate(ClaimsPrincipal principal, MfaOptions options)
    {
        var acr = principal.FindAll("acr").Select(c => c.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var amr = principal.FindAll("amr").Select(c => c.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var acrVerified = acr.Count > 0
            && options.VerifiedAcrValues.Any(v => acr.Contains(v, StringComparer.OrdinalIgnoreCase));
        var amrMfa = amr.Count > 0
            && options.MfaAmrValues.Any(v => amr.Contains(v, StringComparer.OrdinalIgnoreCase));

        return new AuthenticationStrengthEvidence(acrVerified || amrMfa, acr, amr);
    }

    /// <summary>
    /// Tập claim thể hiện vai trò (claim `roles` theo JWT hoặc ClaimTypes.Role).
    /// Dùng để log audit "vai trò đặc quyền" chứ không để quyết định deny —
    /// endpoint đặc quyền luôn fail-closed khi thiếu MFA.
    /// </summary>
    public static IReadOnlyList<string> GetRoleClaims(ClaimsPrincipal principal)
    {
        var roles = principal.FindAll("roles").Select(c => c.Value)
            .Concat(principal.FindAll(ClaimTypes.Role).Select(c => c.Value))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return roles;
    }
}
