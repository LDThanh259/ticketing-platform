using System.Collections.Concurrent;

namespace Ticketing.Identity.Infrastructure;

public sealed record RoleDto(
    Guid Id, string Name, string? Description, string Scope, bool IsSystem,
    int PermissionVersion, int RowVersion, DateTime CreatedAt, DateTime UpdatedAt);

public sealed record PermissionDto(
    Guid Id, string Key, string Module, string Scope, string? Description,
    DateTime CreatedAt, DateTime UpdatedAt, bool IsBuiltIn = false);

public sealed record RolePermissionSnapshot(Guid RoleId, int PermissionVersion, IReadOnlyList<string> PermissionKeys);

public sealed record UserRoleAssignment(
    Guid UserId, Guid RoleId, Guid? OrgId, string RoleName, string RoleScope,
    int PermissionVersion, Guid? AssignedBy, DateTime AssignedAt);

public sealed record UserPermissionAssignment(
    Guid UserId, Guid PermissionId, Guid? OrgId, string PermissionKey, string Effect,
    Guid? AssignedBy, DateTime AssignedAt);

public sealed record CreateRoleRequest(string Name, string? Description, string Scope = "global", bool IsSystem = false);

public sealed record UpdateRoleRequest(string Name, string? Description, int ExpectedRowVersion);

public sealed record CreatePermissionRequest(string Key, string Module, string Scope = "both", string? Description = null);

public sealed record UserDto(
    Guid Id, string? ExternalSubject, string? Email, string? DisplayName,
    string Status, DateTime? LockedUntil, string? LockReason, string? BanReason,
    int FailedLoginCount, DateTime? LastLoginAt, DateTime CreatedAt, DateTime UpdatedAt, int RowVersion,
    bool EmailConfirmed = false);

public sealed record UserCreateRequest(string Email, string Password, string? DisplayName = null);

public sealed record UserUpdateRequest(string? DisplayName, string? Email, int ExpectedRowVersion);
public sealed record UserSearchResult(
    IReadOnlyList<UserDto> Items, int Matched, int Page, int Total, int Active, int Locked, int Banned);
public sealed record UpdatePermissionRequest(string Key, string Module, string Scope = "both", string? Description = null);

public sealed record UserLockRequest(int DurationMinutes = 15, string? Reason = null);

public sealed record AssignRoleRequest(Guid RoleId, Guid? OrgId = null);

public sealed record AssignPermissionRequest(Guid PermissionId, Guid? OrgId = null, string Effect = "allow");

public sealed record UserReasonRequest(string? Reason = null);
public sealed record AddOrganizationMemberRequest(Guid UserId, string Status = "active");
public sealed record UpdateOrganizationMemberRequest(string Status, int ExpectedRowVersion);
public sealed record OrganizationMemberDto(Guid Id, Guid OrgId, Guid UserId, string? Email, string? DisplayName, string Status, DateTime JoinedAt, DateTime UpdatedAt, int RowVersion);
public sealed record OrganizationSummaryDto(Guid Id, string DisplayName, string? Slug, string Status);
public sealed record OrganizationDto(Guid Id, string LegalName, string DisplayName, string Status, int Version, string? Slug, DateTime CreatedAt, DateTime UpdatedAt);
public sealed record CreateOrganizationRequest(string LegalName, string DisplayName, string? Slug, Guid? OwnerUserId = null);
public sealed record UpdateOrganizationRequest(string LegalName, string DisplayName, string? Slug, int? ExpectedVersion = null, int? RowVersion = null);
public sealed record OrganizationUserCandidateDto(Guid Id, string? Email, string? DisplayName, string Status);

/// <summary>
/// Shared in-memory backing store for the four Rbac services so that tests can
/// exercise the same cross-service semantics as Postgres (unique assignments per
/// scope, permission_version bumps, etc.) without a database.
/// </summary>
public sealed class InMemoryRbacStore
{
    public sealed record RoleRow(Guid Id, string Name, string? Description, string Scope, bool IsSystem, int PermissionVersion, int RowVersion, DateTime CreatedAt, DateTime UpdatedAt);
    public sealed record PermissionRow(Guid Id, string Key, string Module, string Scope, string? Description, DateTime CreatedAt, DateTime UpdatedAt);
    public sealed record UserRoleRow(Guid Id, Guid UserId, Guid RoleId, Guid? OrgId, Guid? AssignedBy, DateTime AssignedAt);
    public sealed record UserPermissionRow(Guid Id, Guid UserId, Guid PermissionId, Guid? OrgId, string Effect, Guid? AssignedBy, DateTime AssignedAt);
    public sealed record OrganizationMemberRow(Guid Id, Guid OrgId, Guid UserId, string Status, DateTime JoinedAt, DateTime UpdatedAt, int RowVersion, int MembershipGeneration = 1, DateTime? SuspendedAt = null);

    public ConcurrentDictionary<Guid, RoleRow> Roles { get; } = new();
    public ConcurrentDictionary<Guid, PermissionRow> Permissions { get; } = new();
    public ConcurrentDictionary<Guid, SortedSet<Guid>> RolePermissions { get; } = new();
    public ConcurrentDictionary<Guid, ConcurrentDictionary<(Guid RoleId, Guid? OrgId), UserRoleRow>> UserRolesByUser { get; } = new();
    public ConcurrentDictionary<Guid, ConcurrentDictionary<(Guid PermissionId, Guid? OrgId), UserPermissionRow>> UserPermissionsByUser { get; } = new();
    public ConcurrentDictionary<Guid, byte> KnownUsers { get; } = new();
    public ConcurrentDictionary<(Guid OrgId, Guid UserId), OrganizationMemberRow> OrgMembers { get; } = new();
    public ConcurrentDictionary<Guid, (string DisplayName, string? Slug, string Status)> Organizations { get; } = new();
    public ConcurrentDictionary<Guid, OrganizationDto> OrganizationDetails { get; } = new();

    public OrganizationMemberRow AddOrgMember(Guid orgId, Guid userId, string status = "active")
    {
        Organizations.TryAdd(orgId, ($"Organization {orgId}", null, "active"));
        var now = DateTime.UtcNow;
        var row = OrganizationMemberTransition.New(orgId, userId, status, now);
        OrgMembers[(orgId, userId)] = row;
        return row;
    }

    public static bool SameScope(Guid? a, Guid? b) =>
        a is null ? b is null : b is not null && a.Value == b.Value;
}
