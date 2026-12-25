using Ticketing.Admission.Application;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Contracts;
using Ticketing.Core.Contracts.EventAccess;

namespace Ticketing.Admission.Tests;

/// <summary>Điều kiện người quét cho test: mặc định mọi người là thành viên đang hoạt động, flag tắt.</summary>
internal static class TestStaffEligibility
{
    public static StaffCheckInEligibility AllowAll() => new(new Directory(), new Flags(false));

    public static StaffCheckInEligibility With(
        Func<Guid, Guid, OrganizationMembershipSnapshot?> membership,
        bool eventMembership = false,
        IEventStaffDirectory? eventStaff = null) =>
        new(new Directory(membership), new Flags(eventMembership), eventStaff);

    private sealed class Flags(bool eventMembership) : IFeatureFlags
    {
        public bool IsEnabled(string feature) => feature == FeatureNames.EventMembershipV1 && eventMembership;
    }

    private sealed class Directory(Func<Guid, Guid, OrganizationMembershipSnapshot?>? membership = null) : IOrganizationStaffDirectory
    {
        private OrganizationMembershipSnapshot? Get(Guid organizationId, Guid userId) =>
            membership is null ? new(organizationId, userId, "active", 1, null) : membership(organizationId, userId);

        public Task<bool> IsActiveAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Get(organizationId, userId)?.IsActive == true);

        public Task<IReadOnlyList<OrganizationStaffMember>> ListActiveAsync(Guid organizationId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<OrganizationStaffMember>>([]);

        public Task<OrganizationMembershipSnapshot?> GetMembershipAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Get(organizationId, userId));

        public Task<IReadOnlyList<OrganizationMembershipSnapshot>> ListMembershipsForUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<OrganizationMembershipSnapshot>>([]);
    }
}
