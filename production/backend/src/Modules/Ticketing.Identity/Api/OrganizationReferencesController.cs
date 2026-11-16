using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Core.Models.Responses;
using Ticketing.Identity.Infrastructure;
using Ticketing.Infrastructure.Middleware;

namespace Ticketing.Identity.Api;

[ApiController]
[Authorize(Policy = "RequirePermission")]
[Authorize(Policy = "PrivilegedMfa")]
[Route("/api/v1/orgs/{orgId:guid}")]
public sealed class OrganizationReferencesController(IRoleService roles, IPermissionService permissions, IConfiguration configuration) : ControllerBase
{
    [HttpGet("roles")]
    [RequirePermission("identity.roles.manage.org")]
    public async Task<IActionResult> Roles(Guid orgId)
    {
        EnsureRequestOrganizationMatches(orgId);
        return OkResponse((await roles.ListAsync("organization", HttpContext.RequestAborted)).ToList());
    }

    [HttpGet("permissions")]
    [RequirePermission("identity.roles.manage.org")]
    public async Task<IActionResult> Permissions(Guid orgId)
    {
        EnsureRequestOrganizationMatches(orgId);
        var items = (await permissions.ListAsync(HttpContext.RequestAborted)).Where(p => p.Scope is "organization" or "both").ToList();
        return OkResponse(items);
    }

    private void EnsureRequestOrganizationMatches(Guid routeOrgId)
    {
        if (!Request.Headers.TryGetValue("X-Organization-Id", out var header)) return;
        if (header.Count != 1 || !Guid.TryParse(header[0], out var headerOrgId) || headerOrgId != routeOrgId)
            throw new Ticketing.Core.Exceptions.ValidationException(Ticketing.Core.Resources.BusinessErrorCodes.ValidationError,
                "X-Organization-Id must match the route organization.");
    }

    private IActionResult OkResponse<T>(T data)
    {
        var response = ApiResponse<T>.Ok(data);
        return configuration.GetValue<bool>("ManualJsonFormatting", false) ? new JsonResult(response) : Ok(response);
    }
}
