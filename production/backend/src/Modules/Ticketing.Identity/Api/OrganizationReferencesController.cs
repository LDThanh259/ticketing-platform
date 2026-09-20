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
    public async Task<IActionResult> Roles() => OkResponse((await roles.ListAsync("organization", HttpContext.RequestAborted)).ToList());

    [HttpGet("permissions")]
    [RequirePermission("identity.roles.manage.org")]
    public async Task<IActionResult> Permissions()
    {
        var items = (await permissions.ListAsync(HttpContext.RequestAborted)).Where(p => p.Scope is "organization" or "both").ToList();
        return OkResponse(items);
    }

    private IActionResult OkResponse<T>(T data)
    {
        var response = ApiResponse<T>.Ok(data);
        return configuration.GetValue<bool>("ManualJsonFormatting", false) ? new JsonResult(response) : Ok(response);
    }
}
