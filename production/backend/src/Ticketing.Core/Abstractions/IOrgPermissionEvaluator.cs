namespace Ticketing.Core.Abstractions;

/// <summary>
/// Hỏi Identity: user này có permission này trong tổ chức này không.
///
/// <para><b>Vì sao cần, khi đã có <see cref="ICurrentUserContext.HasPermission"/>.</b> Hàm đó đọc
/// claim <c>permissions</c> của token — mà token hệ thống không phát hành (chỉ có
/// sub/email/roles/auth_strength), nên nó luôn trả false. Tệ hơn: nó không nhận tham số tổ
/// chức, trong khi phần lớn permission là org-scoped. Kiểm tra bằng nó là kiểm tra sai, và im
/// lặng trả false khiến người đọc code tưởng đường này đang bảo vệ.</para>
///
/// <para>Implement bởi Identity (default-deny, tự kiểm tra actor có phải thành viên active
/// của tổ chức không). Nằm ở Core để module nào cũng hỏi được mà không mở phụ thuộc sang
/// Identity.</para>
/// </summary>
public interface IOrgPermissionEvaluator
{
    /// <summary>
    /// <paramref name="organizationId"/> là tổ chức NGƯỜI GỌI đang hành động, lấy từ header
    /// <c>X-Organization-Id</c> — không bao giờ lấy từ body, vì lấy từ body thì người gọi tự
    /// chọn được tổ chức mà mình được quyền.
    /// </summary>
    Task<bool> HasPermissionAsync(
        Guid userId, string permissionKey, Guid organizationId, CancellationToken cancellationToken = default);
}