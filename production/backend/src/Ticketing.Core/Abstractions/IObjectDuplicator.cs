namespace Ticketing.Core.Abstractions;

/// <summary>
/// Module adapter for duplicating an object type through the shared API.
/// Implementations own the object's copy rules and scope checks.
/// </summary>
public interface IObjectDuplicator
{
    string ObjectType { get; }
    string RequiredPermission { get; }

    Task<Guid> DuplicateAsync(
        Guid sourceId,
        Guid actorId,
        Guid organizationId,
        CancellationToken cancellationToken = default);
}
