namespace Ticketing.Core.Contracts;

/// <summary>
/// Asks Identity whether a user has a permission at the requested scope.
/// Identity owns the implementation and the permission data.
/// </summary>
public interface IAuthorizationDecisionService
{
    Task<bool> HasPermissionAsync(
        Guid userId,
        string permissionKey,
        Guid? orgId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> CollectPermissionEffectsAsync(
        Guid userId,
        Guid? orgId,
        CancellationToken cancellationToken = default);
}
