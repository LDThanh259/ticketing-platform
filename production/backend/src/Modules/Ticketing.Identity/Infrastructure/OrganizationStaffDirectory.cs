using Ticketing.Core.Contracts;

namespace Ticketing.Identity.Infrastructure;

public sealed class OrganizationStaffDirectory(IOrganizationMembershipService memberships) : IOrganizationStaffDirectory
{
    public async Task<IReadOnlyList<OrganizationStaffMember>> ListActiveAsync(
        Guid organizationId, CancellationToken cancellationToken = default)
    {
        var members = await memberships.ListMembersAsync(organizationId, cancellationToken);
        return members
            .Where(member => member.Status == "active")
            .Select(member => new OrganizationStaffMember(member.UserId, member.Email, member.DisplayName))
            .ToArray();
    }

    // Đọc một dòng thay vì cả danh sách: đường quét vé gọi hàm này ở mỗi request.
    public async Task<bool> IsActiveAsync(
        Guid organizationId, Guid userId, CancellationToken cancellationToken = default) =>
        (await memberships.GetSnapshotAsync(organizationId, userId, cancellationToken))?.IsActive == true;

    public Task<OrganizationMembershipSnapshot?> GetMembershipAsync(
        Guid organizationId, Guid userId, CancellationToken cancellationToken = default) =>
        memberships.GetSnapshotAsync(organizationId, userId, cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, OrganizationMembershipSnapshot>> GetMembershipsAsync(
        Guid organizationId, IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default) =>
        (await memberships.ListSnapshotsAsync(organizationId, userIds, cancellationToken)).ToDictionary(s => s.UserId);

    public Task<IReadOnlyList<OrganizationMembershipSnapshot>> ListMembershipsForUserAsync(
        Guid userId, CancellationToken cancellationToken = default) =>
        memberships.ListSnapshotsForUserAsync(userId, cancellationToken);
}
