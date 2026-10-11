using Microsoft.AspNetCore.Http;

namespace Ticketing.Infrastructure.Auth;

/// <summary>
/// Quy ước chung của platform: tổ chức đang hành động lấy từ route value <c>orgId</c> nếu có,
/// nếu không thì từ header <c>X-Organization-Id</c>.
///
/// <para>Nằm ở Infrastructure chứ không ở Identity để mọi module — kể cả module cấm tham chiếu
/// Identity — đọc cùng một chỗ. Nếu để trong Identity, mọi module muốn ràng buộc phạm vi tổ
/// chức đều phải mở đường phụ thuộc tới Identity, và bản sao rời rạc sẽ trôi lệch.</para>
///
/// <para><b>Đây chỉ là cách ĐỌC giá trị, không phải kiểm tra quyền.</b> Giá trị trong header do
/// client gửi lên; muốn tin nó thì phải hỏi Identity (membership + permission) — xem
/// <c>IOrgPermissionEvaluator</c>.</para>
/// </summary>
public static class OrganizationContext
{
    public const string HeaderName = "X-Organization-Id";

    public static Guid? TryRead(HttpContext httpContext)
    {
        // A route-scoped endpoint must authorize the same organization it acts on.
        // Otherwise a caller can authorize against an organization in the header
        // while targeting a different organization in the route.
        if (httpContext.Request.RouteValues.TryGetValue("orgId", out var value)
            && Guid.TryParse(value?.ToString(), out var orgId))
        {
            return orgId;
        }

        if (httpContext.Request.Headers.TryGetValue(HeaderName, out var header)
            && Guid.TryParse(header.FirstOrDefault(), out orgId))
        {
            return orgId;
        }

        return null;
    }
}
