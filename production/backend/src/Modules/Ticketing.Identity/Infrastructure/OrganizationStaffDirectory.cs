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

    public async Task<bool> IsActiveAsync(
        Guid organizationId, Guid userId, CancellationToken cancellationToken = default)
    {
        var members = await memberships.ListMembersAsync(organizationId, cancellationToken);
        return members.Any(member => member.UserId == userId && member.Status == "active");
    }
}
