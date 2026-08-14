namespace Ticketing.Api.Services;

// Simple skeleton for organization membership authorization checks.
public sealed class OrgAuthorizationService
{
    public Task<bool> IsMemberAsync(string userId, string organizationId)
    {
        // Replace with real lookup. For now, scaffold returns false to ensure tests can cover negative path.
        return Task.FromResult(false);
    }
}
