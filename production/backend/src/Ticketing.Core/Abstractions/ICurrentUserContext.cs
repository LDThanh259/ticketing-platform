namespace Ticketing.Core.Abstractions;

/// <summary>
/// Abstraction for accessing current authenticated User Context.
/// Zero-dependency contract defined in Core.
///
/// <para><b>Cố ý KHÔNG có <c>HasPermission</c>/<c>Permissions</c> ở đây.</b> Bản cũ đọc claim
/// <c>permissions</c> mà token hệ thống không bao giờ phát hành, nên nó luôn trả false — đã
/// làm chết hai endpoint (cấp phân công quét vé của Admission, danh sách media của
/// Operations) mà không ai thấy. Quyền thật nằm trong DB và phải hỏi Identity theo
/// (userId, orgId) qua <see cref="IOrgPermissionEvaluator"/>; đưa nó vào context là đặt
/// biến cứng vào token, thu hồi quyền không có hiệu lực cho tới khi token hết hạn.</para>
/// </summary>
public interface ICurrentUserContext
{
    Guid? UserId { get; }
    string? UserEmail { get; }
    string? AuthStrength { get; } // "oidc", "guest", "none"
    bool IsAuthenticated { get; }
    IReadOnlyList<string> Roles { get; }

    bool HasRole(string role);
}
