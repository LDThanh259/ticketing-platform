namespace Ticketing.Core.Contracts.EventAccess;

/// <summary>Các nguồn quyền trên một sự kiện.</summary>
public static class EventAccessSources
{
    /// <summary>Chủ hoặc quản trị BTC sở hữu sự kiện.</summary>
    public const string Organization = "organization";

    /// <summary>Người tạo sự kiện, với quyền BTC cũ của họ.</summary>
    public const string Creator = "creator";

    /// <summary>Nhân sự sự kiện còn hiệu lực.</summary>
    public const string EventMember = "event_member";
}

/// <summary>
/// Quyền thực tế của một người trên một sự kiện.
/// </summary>
/// <param name="OrganizationId">Tổ chức sở hữu, luôn lấy từ dữ liệu sự kiện.</param>
/// <param name="Sources">Các nguồn đang cho quyền, xem <see cref="EventAccessSources"/>.</param>
/// <param name="Roles">Vai trò sự kiện của bản ghi nhân sự chưa thu hồi, kể cả khi đang tạm khóa.</param>
/// <param name="Permissions">Mã quyền đang có hiệu lực, xem <see cref="EventPermissions"/>.</param>
/// <param name="MembershipSuspended">Bản ghi nhân sự nội bộ đang bị khóa vì thành viên BTC tạm ngưng.</param>
public sealed record EventAccessDto(
    Guid EventId,
    Guid OrganizationId,
    string Title,
    IReadOnlyList<string> Sources,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Permissions,
    Guid? MembershipId,
    string? MembershipSource,
    DateTime? MembershipExpiresAt,
    bool MembershipSuspended)
{
    public bool Has(string permission) => Permissions.Contains(permission, StringComparer.Ordinal);
}

/// <summary>
/// Bộ kiểm tra quyền cấp sự kiện dùng chung cho mọi module. Không nhận tổ chức từ người gọi: tổ
/// chức sở hữu luôn được suy ra từ sự kiện, để người ngoài BTC cũng dùng được và để header của
/// request không thể chỉ định phạm vi quyền.
///
/// <para>Khi <see cref="Abstractions.FeatureNames.EventMembershipV1"/> tắt, chỉ nguồn người tạo
/// được tính, đúng như hành vi trước khi có nhân sự sự kiện.</para>
/// </summary>
public interface IEventAccessEvaluator
{
    Task<bool> CanAsync(Guid userId, Guid eventId, string eventPermission, CancellationToken cancellationToken = default);

    /// <summary>
    /// Địa điểm của sự kiện (sơ đồ suất diễn sao chép từ địa điểm này). Null khi không có hoặc bản
    /// cài đặt không hỗ trợ: người gọi coi như không khớp.
    /// </summary>
    Task<Guid?> GetVenueIdAsync(Guid eventId, CancellationToken cancellationToken = default) => Task.FromResult<Guid?>(null);

    /// <returns>Null khi sự kiện không tồn tại hoặc người dùng không có quyền nào trên đó.</returns>
    Task<EventAccessDto?> GetAccessAsync(Guid userId, Guid eventId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Như <see cref="GetAccessAsync"/> cho nhiều sự kiện, giữ thứ tự đầu vào và bỏ sự kiện không
    /// có quyền. Bản mặc định gọi lần lượt; implementation thật gom truy vấn.
    /// </summary>
    async Task<IReadOnlyList<EventAccessDto>> GetAccessManyAsync(
        Guid userId, IReadOnlyCollection<Guid> eventIds, CancellationToken cancellationToken = default)
    {
        var result = new List<EventAccessDto>(eventIds.Count);
        foreach (var eventId in eventIds.Distinct())
            if (await GetAccessAsync(userId, eventId, cancellationToken) is { } dto) result.Add(dto);
        return result;
    }

    /// <summary>
    /// Sự kiện người dùng có <paramref name="eventPermission"/>, dùng để lọc TRƯỚC khi phân trang,
    /// đếm, tổng hợp hay xuất file. Trả danh sách id thay vì <c>IQueryable</c> vì mỗi module có
    /// <c>DbContext</c> riêng.
    /// </summary>
    /// <param name="organizationId">Chỉ để thu hẹp cho màn hình cấp BTC, không phải nguồn quyền.</param>
    Task<IReadOnlyCollection<Guid>> AccessibleEventIdsAsync(
        Guid userId, Guid? organizationId, string eventPermission, CancellationToken cancellationToken = default);
}
