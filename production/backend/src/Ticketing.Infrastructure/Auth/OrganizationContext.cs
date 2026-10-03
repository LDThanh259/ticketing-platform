using Microsoft.AspNetCore.Http;

namespace Ticketing.Infrastructure.Auth;

/// <summary>
/// Quy ước chung của platform: tổ chức đang hành động lấy từ header <c>X-Organization-Id</c>
/// (hoặc route value <c>orgId</c>).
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
        if (httpContext.Request.Headers.TryGetValue(HeaderName, out var header)
            && Guid.TryParse(header.FirstOrDefault(), out var orgId))
        {
            return orgId;
        }

        if (httpContext.Request.RouteValues.TryGetValue("orgId", out var value)
            && Guid.TryParse(value?.ToString(), out orgId))
        {
            return orgId;
        }

        return null;
    }
}