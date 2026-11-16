using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Contracts;
using Ticketing.Core.Resources;
using Ticketing.Infrastructure.Auth;
using Ticketing.Notification.Api.Controllers;
using Ticketing.Notification.Application.Services;
using Xunit;

namespace Ticketing.Notification.Tests.Api;

public sealed class NotificationConfigAuthorizationTests
{
    [Fact]
    public async Task EventPermission_IsEvaluatedForCurrentUserAndOrganization()
    {
        var userId = Guid.NewGuid();
        var organizationId = Guid.NewGuid();
        var permissions = new RecordingPermissionDecisionService(
            (user, key, org) => user == userId
                && key == NotificationPermissions.EventTemplates
                && org == organizationId);
        var controller = CreateController(userId, organizationId, permissions);

        var result = await controller.GetKeys(CancellationToken.None);

        Assert.IsType<OkObjectResult>(result.Result);
        Assert.Contains(permissions.Calls, call =>
            call.UserId == userId
            && call.PermissionKey == NotificationPermissions.EventTemplates
            && call.OrganizationId == organizationId);
    }

    [Fact]
    public async Task PermissionGrantedToAnotherUser_DoesNotExposeCapabilities()
    {
        var expectedUserId = Guid.NewGuid();
        var requestUserId = Guid.NewGuid();
        var organizationId = Guid.NewGuid();
        var permissions = new RecordingPermissionDecisionService(
            (user, key, org) => user == expectedUserId
                && key == NotificationPermissions.EventTemplates
                && org == organizationId);
        var controller = CreateController(requestUserId, organizationId, permissions);

        var result = await controller.GetKeys(CancellationToken.None);

        Assert.IsType<ForbidResult>(result.Result);
        Assert.All(permissions.Calls, call => Assert.Equal(requestUserId, call.UserId));
    }

    [Fact]
    public async Task SystemPermission_IsCheckedAtGlobalScope()
    {
        var userId = Guid.NewGuid();
        var organizationId = Guid.NewGuid();
        var permissions = new RecordingPermissionDecisionService(
            (user, key, org) => user == userId
                && key == NotificationPermissions.SystemTemplates
                && org is null);
        var controller = CreateController(userId, organizationId, permissions);

        var result = await controller.GetKeys(CancellationToken.None);

        Assert.IsType<OkObjectResult>(result.Result);
        Assert.Contains(permissions.Calls, call =>
            call.UserId == userId
            && call.PermissionKey == NotificationPermissions.SystemTemplates
            && call.OrganizationId is null);
        Assert.DoesNotContain(permissions.Calls, call =>
            call.PermissionKey == NotificationPermissions.SystemTemplates
            && call.OrganizationId == organizationId);
    }

    private static NotificationConfigController CreateController(
        Guid userId,
        Guid organizationId,
        IAuthorizationDecisionService permissions)
    {
        var context = new DefaultHttpContext();
        context.Request.Headers[OrganizationContext.HeaderName] = organizationId.ToString();
        return new NotificationConfigController(
            new NotificationConfigService(null!, null!),
            permissions,
            null!,
            new TestUserContext(userId),
            NullLogger<NotificationConfigController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = context }
        };
    }

    private sealed class TestUserContext(Guid userId) : ICurrentUserContext
    {
        public Guid? UserId { get; } = userId;
        public string? UserEmail => null;
        public string? AuthStrength => "oidc";
        public bool IsAuthenticated => true;
        public IReadOnlyList<string> Roles => [];
        public bool HasRole(string role) => false;
    }

    private sealed class RecordingPermissionDecisionService(
        Func<Guid, string, Guid?, bool> isAllowed) : IAuthorizationDecisionService
    {
        public List<(Guid UserId, string PermissionKey, Guid? OrganizationId)> Calls { get; } = [];

        public Task<bool> HasPermissionAsync(
            Guid userId,
            string permissionKey,
            Guid? orgId,
            CancellationToken cancellationToken = default)
        {
            Calls.Add((userId, permissionKey, orgId));
            return Task.FromResult(isAllowed(userId, permissionKey, orgId));
        }

        public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> CollectPermissionEffectsAsync(
            Guid userId,
            Guid? orgId,
            CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<string>>>(
                new Dictionary<string, IReadOnlyList<string>>());
    }
}
