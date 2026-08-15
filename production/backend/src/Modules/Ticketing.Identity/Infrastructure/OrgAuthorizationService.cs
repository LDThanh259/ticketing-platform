namespace Ticketing.Identity.Infrastructure;

// Interface + simple skeleton for organization membership authorization checks.
public interface IOrgAuthorizationService
{
    Task<bool> IsMemberAsync(string userId, string organizationId);
}

public class OrgAuthorizationService : IOrgAuthorizationService
{
    public Task<bool> IsMemberAsync(string userId, string organizationId)
    {
        // Replace with real lookup. For now, scaffold returns false to ensure tests can cover negative path.
        return Task.FromResult(false);
    }
}
