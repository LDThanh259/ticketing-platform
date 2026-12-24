using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Models.Responses;
using Ticketing.Identity.Infrastructure;

namespace Ticketing.Identity.Api;

[ApiController]
[Authorize]
[Route("/api/v1/identity/organizations")]
public sealed class AdminOrganizationsController(IOrganizationMembershipService memberships, IOrganizationLifecycleService lifecycle, IAuthorizationDecisionService decisions, IConfiguration configuration) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List()
    {
        var actor = Actor();
        if (await decisions.HasPermissionAsync(actor, "identity.organizations.read.global", null, HttpContext.RequestAborted)
            || await decisions.HasPermissionAsync(actor, "identity.organizations.manage.global", null, HttpContext.RequestAborted))
            return OkResponse(ApiResponse<IReadOnlyList<OrganizationDto>>.Ok(await lifecycle.ListAsync(HttpContext.RequestAborted)));
        return OkResponse(ApiResponse<IReadOnlyList<OrganizationSummaryDto>>.Ok(await memberships.ListManageableOrganizationsAsync(actor, HttpContext.RequestAborted)));
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id)
    {
        EnsureRequestOrganizationMatches(id);
        var actor = Actor();
        if (!await decisions.HasPermissionAsync(actor, "identity.organizations.read.global", null, HttpContext.RequestAborted)
            && !await decisions.HasPermissionAsync(actor, "identity.organizations.manage.global", null, HttpContext.RequestAborted)
            && !await decisions.HasPermissionAsync(actor, "identity.roles.manage.org", id, HttpContext.RequestAborted)) throw new ForbiddenException();
        return OkResponse(ApiResponse<OrganizationDto>.Ok(await lifecycle.GetAsync(id, HttpContext.RequestAborted)));
    }

    [HttpGet("owner-candidates")]
    public async Task<IActionResult> OwnerCandidates()
    {
        await EnsureGlobalManageAsync();
        return OkResponse(ApiResponse<IReadOnlyList<OrganizationUserCandidateDto>>.Ok(await lifecycle.ListOwnerCandidatesAsync(HttpContext.RequestAborted)));
    }

    [HttpPost]
    [Authorize(Policy = "PrivilegedMfa")]
    public async Task<IActionResult> Create([FromBody] CreateOrganizationRequest request)
    {
        await EnsureGlobalManageAsync();
        var organization = await lifecycle.CreateAsync(request, Actor(), HttpContext.RequestAborted);
        return StatusCode(StatusCodes.Status201Created, ApiResponse<OrganizationDto>.Ok(organization));
    }

    [HttpPost("{id:guid}/owner")]
    [Authorize(Policy = "PrivilegedMfa")]
    public async Task<IActionResult> RestoreOwner(Guid id, [FromBody] OrganizationOwnerRequest request)
    {
        EnsureRequestOrganizationMatches(id);
        var actor = Actor();
        await EnsureGlobalManageAsync();
        return OkResponse(ApiResponse<OrganizationDto>.Ok(await lifecycle.RestoreOwnerAsync(id, request.OwnerUserId, actor, HttpContext.RequestAborted)));
    }

    [HttpPatch("{id:guid}")]
    [Authorize(Policy = "PrivilegedMfa")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateOrganizationRequest request)
    {
        EnsureRequestOrganizationMatches(id);
        await EnsureGlobalManageAsync();
        return OkResponse(ApiResponse<OrganizationDto>.Ok(await lifecycle.UpdateAsync(id, request, Actor(), HttpContext.RequestAborted)));
    }

    [HttpPost("{id:guid}/disable")]
    [Authorize(Policy = "PrivilegedMfa")]
    public async Task<IActionResult> Disable(Guid id, [FromBody] OrganizationDisableRequest? request)
    {
        EnsureRequestOrganizationMatches(id);
        await EnsureGlobalManageAsync();
        var version = request?.EffectiveVersion ?? throw new ValidationException(Ticketing.Core.Resources.BusinessErrorCodes.ValidationError, "ExpectedVersion or row_version is required.");
        return OkResponse(ApiResponse<OrganizationDto>.Ok(await lifecycle.DisableAsync(id, version, Actor(), HttpContext.RequestAborted)));
    }

    private async Task EnsureGlobalManageAsync()
    {
        if (!await decisions.HasPermissionAsync(Actor(), "identity.organizations.manage.global", null, HttpContext.RequestAborted))
            throw new ForbiddenException();
    }

    private void EnsureRequestOrganizationMatches(Guid routeOrgId)
    {
        if (!Request.Headers.TryGetValue("X-Organization-Id", out var header)) return;
        if (header.Count != 1 || !Guid.TryParse(header[0], out var headerOrgId) || headerOrgId != routeOrgId)
            throw new ValidationException(Ticketing.Core.Resources.BusinessErrorCodes.ValidationError, "X-Organization-Id must match the route organization.");
    }

    private Guid Actor() => Guid.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : throw new UnauthorizedException(Ticketing.Core.Resources.BusinessErrorCodes.Unauthorized);

    private IActionResult OkResponse<T>(ApiResponse<T> response) => configuration.GetValue<bool>("ManualJsonFormatting", false) ? new JsonResult(response) : Ok(response);
}

public sealed record OrganizationDisableRequest(int? ExpectedVersion = null, int? RowVersion = null)
{
    public int? EffectiveVersion => ExpectedVersion ?? RowVersion;
}

public sealed record OrganizationOwnerRequest(Guid OwnerUserId);
