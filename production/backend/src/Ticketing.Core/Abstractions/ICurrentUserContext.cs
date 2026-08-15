namespace Ticketing.Core.Abstractions;

/// <summary>
/// Abstraction for accessing current authenticated User Context.
/// Zero-dependency contract defined in Core.
/// </summary>
public interface ICurrentUserContext
{
    Guid? UserId { get; }
    string? UserEmail { get; }
    string? AuthStrength { get; } // "oidc", "guest", "none"
    bool IsAuthenticated { get; }
    IReadOnlyList<string> Roles { get; }
    IReadOnlyList<string> Permissions { get; }

    bool HasPermission(string permission);
    bool HasRole(string role);
}
