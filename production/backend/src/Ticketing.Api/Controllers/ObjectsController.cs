using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Models.Responses;
using Ticketing.Infrastructure.Auth;

namespace Ticketing.Api.Controllers;

[ApiController]
[Route("api/objects")]
[Authorize]
public sealed class ObjectsController : ControllerBase
{
    private readonly ICurrentUserContext _currentUser;
    private readonly IOrgPermissionEvaluator _permissions;
    private readonly IEnumerable<IObjectDuplicator> _duplicators;

    public ObjectsController(
        ICurrentUserContext currentUser,
        IOrgPermissionEvaluator permissions,
        IEnumerable<IObjectDuplicator> duplicators)
    {
        _currentUser = currentUser;
        _permissions = permissions;
        _duplicators = duplicators;
    }

    [HttpPost("{objectType}/{id:guid}/duplicate")]
    public async Task<ActionResult<ApiResponse<DuplicateObjectResponse>>> Duplicate(
        string objectType,
        Guid id,
        CancellationToken cancellationToken)
    {
        if (_currentUser.UserId is not Guid actorId) return Unauthorized();
        if (OrganizationContext.TryRead(HttpContext) is not Guid organizationId) return Forbid();

        var duplicator = _duplicators.SingleOrDefault(candidate =>
            string.Equals(candidate.ObjectType, objectType, StringComparison.OrdinalIgnoreCase));
        if (duplicator is null) return NotFound();
        if (!await _permissions.HasPermissionAsync(
                actorId, duplicator.RequiredPermission, organizationId, cancellationToken))
            return Forbid();

        var duplicateId = await duplicator.DuplicateAsync(id, actorId, organizationId, cancellationToken);
        return Ok(ApiResponse<DuplicateObjectResponse>.Ok(
            new DuplicateObjectResponse(duplicator.ObjectType, duplicateId), "Object duplicated."));
    }
}

public sealed record DuplicateObjectResponse(string ObjectType, Guid Id);
