namespace Ticketing.Core.Contracts;

/// <summary>Thông tin tối thiểu để chọn nhân viên đang hoạt động trong tổ chức.</summary>
public sealed record OrganizationStaffMember(Guid UserId, string? Email, string? DisplayName);

/// <summary>Tra cứu thành viên active dùng chung giữa các module, không tham chiếu trực tiếp Identity.</summary>
public interface IOrganizationStaffDirectory
{
    Task<IReadOnlyList<OrganizationStaffMember>> ListActiveAsync(Guid organizationId, CancellationToken cancellationToken = default);
    Task<bool> IsActiveAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken = default);
}
