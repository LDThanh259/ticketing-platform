namespace Ticketing.Core.Contracts;

/// <summary>Thông tin tối thiểu để chọn nhân viên đang hoạt động trong tổ chức.</summary>
public sealed record OrganizationStaffMember(Guid UserId, string? Email, string? DisplayName);

/// <summary>
/// Trạng thái hiện tại của một thành viên BTC.
/// </summary>
/// <param name="Generation">Lần tham gia tổ chức; tăng mỗi lần quay lại sau khi rời.</param>
/// <param name="SuspendedAt">Thời điểm bắt đầu đợt tạm ngưng hiện tại; null khi không tạm ngưng.</param>
public sealed record OrganizationMembershipSnapshot(
    Guid OrganizationId,
    Guid UserId,
    string Status,
    int Generation,
    DateTime? SuspendedAt)
{
    public bool IsActive => Status == "active";

    /// <summary>Phân công nội bộ cấp ở lần tham gia <paramref name="generation"/> còn hiệu lực không.</summary>
    public bool IsActiveGeneration(int? generation) => IsActive && generation == Generation;
}

/// <summary>Tra cứu thành viên active dùng chung giữa các module, không tham chiếu trực tiếp Identity.</summary>
public interface IOrganizationStaffDirectory
{
    Task<IReadOnlyList<OrganizationStaffMember>> ListActiveAsync(Guid organizationId, CancellationToken cancellationToken = default);
    Task<bool> IsActiveAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken = default);

    /// <returns>Null khi người dùng chưa từng là thành viên, hoặc tổ chức không còn hoạt động.</returns>
    Task<OrganizationMembershipSnapshot?> GetMembershipAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Như <see cref="GetMembershipAsync"/> cho nhiều người của cùng một tổ chức, trong một lượt
    /// đọc. Người chưa từng là thành viên không có trong kết quả. Bản mặc định gọi lần lượt.
    /// </summary>
    async Task<IReadOnlyDictionary<Guid, OrganizationMembershipSnapshot>> GetMembershipsAsync(
        Guid organizationId, IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<Guid, OrganizationMembershipSnapshot>();
        foreach (var userId in userIds.Distinct())
            if (await GetMembershipAsync(organizationId, userId, cancellationToken) is { } snapshot)
                result[userId] = snapshot;
        return result;
    }

    /// <summary>Mọi tư cách thành viên chưa rời của một người, ở các tổ chức đang hoạt động.</summary>
    Task<IReadOnlyList<OrganizationMembershipSnapshot>> ListMembershipsForUserAsync(Guid userId, CancellationToken cancellationToken = default);
}
