using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Abstractions;
using Ticketing.Identity;
using Ticketing.Identity.Infrastructure;
using Ticketing.Api.Controllers;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class FeePolicyAdminControllerTests
{
    [Fact]
    public async Task DraftCanBeValidatedAndPublishedThenCannotBeEdited()
    {
        await using var db = CreateDb();
        var audit = new InMemoryAuditLogService();
        var actorId = Guid.NewGuid();
        var controller = CreateController(db, audit, actorId);

        var created = await controller.CreateDraft(ValidRequest(), CancellationToken.None);
        var createdResult = Assert.IsType<CreatedAtActionResult>(created.Result);
        var draft = Assert.IsType<FeePolicyDto>(createdResult.Value);

        var editRequest = ValidRequest() with { FixedPerOrderMinor = 2, ChangeNote = "revised draft" };
        var edited = Assert.IsType<OkObjectResult>(
            (await controller.EditDraft(draft.Id, editRequest, CancellationToken.None)).Result);
        Assert.Equal(2, Assert.IsType<FeePolicyDto>(edited.Value).FixedPerOrderMinor);

        var validation = Assert.IsType<OkObjectResult>(await controller.Validate(draft.Id, CancellationToken.None));
        using var validationJson = JsonDocument.Parse(JsonSerializer.Serialize(validation.Value));
        Assert.True(validationJson.RootElement.GetProperty("valid").GetBoolean());

        var published = await controller.Publish(draft.Id, CancellationToken.None);
        Assert.IsType<OkObjectResult>(published.Result);
        var stored = await db.FeePolicies.SingleAsync(policy => policy.Id == draft.Id);
        Assert.Equal(FeePolicyStatus.Active, stored.Status);
        Assert.Equal(actorId, stored.PublishedBy);
        Assert.NotNull(stored.PublishedAt);

        var edit = await controller.EditDraft(draft.Id, ValidRequest(), CancellationToken.None);
        Assert.Equal(StatusCodes.Status409Conflict, Assert.IsType<ConflictObjectResult>(edit.Result).StatusCode);
        Assert.Contains(audit.Entries, entry => entry.Action == "fee_policy.draft_created");
        Assert.Contains(audit.Entries, entry => entry.Action == "fee_policy.draft_updated");
        Assert.Contains(audit.Entries, entry => entry.Action == "fee_policy.validated");
        Assert.Contains(audit.Entries, entry => entry.Action == "fee_policy.published");
    }

    [Fact]
    public async Task PublishingANewDraftRetiresTheCurrentPolicyAndKeepsOneActive()
    {
        await using var db = CreateDb();
        var controller = CreateController(db, new InMemoryAuditLogService(), Guid.NewGuid());
        var first = Assert.IsType<FeePolicyDto>(Assert.IsType<CreatedAtActionResult>(
            (await controller.CreateDraft(ValidRequest(), CancellationToken.None)).Result).Value);
        Assert.IsType<OkObjectResult>((await controller.Publish(first.Id, CancellationToken.None)).Result);

        var second = Assert.IsType<FeePolicyDto>(Assert.IsType<CreatedAtActionResult>(
            (await controller.CreateDraft(ValidRequest(), CancellationToken.None)).Result).Value);
        Assert.Equal(first.Version + 1, second.Version);
        Assert.IsType<OkObjectResult>((await controller.Publish(second.Id, CancellationToken.None)).Result);

        Assert.Equal(1, await db.FeePolicies.CountAsync(policy => policy.Status == FeePolicyStatus.Active));
        var retired = await db.FeePolicies.SingleAsync(policy => policy.Id == first.Id);
        Assert.Equal(FeePolicyStatus.Retired, retired.Status);
        Assert.Equal(second.EffectiveFrom, retired.EffectiveTo);
    }

    [Fact]
    public void ControllerRequiresTheDedicatedGlobalFeePolicyPermission()
    {
        var permission = Assert.Single(typeof(FeePoliciesController)
            .GetCustomAttributes(typeof(RequirePermissionAttribute), inherit: true)
            .Cast<RequirePermissionAttribute>());
        Assert.Equal("financial.fee-policies.manage.global", permission.Permission);
    }

    private static BookingDbContext CreateDb() => new(new DbContextOptionsBuilder<BookingDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
        .Options);

    private static FeePoliciesController CreateController(BookingDbContext db, InMemoryAuditLogService audit, Guid actorId)
    {
        var controller = new FeePoliciesController(db, new TestCurrentUser(actorId), audit)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        return controller;
    }

    private static FeePolicyWriteRequest ValidRequest() => new(
        DateTime.UtcNow.AddMinutes(-1), "FixedPerOrder", null, 1, null, null, false, null,
        "HalfUp", ["VND"], "Organizer",
        new Dictionary<string, bool>
        {
            [nameof(RefundReason.OrganizerCancelled)] = true,
            [nameof(RefundReason.SystemError)] = true,
            [nameof(RefundReason.BuyerRequested)] = false
        },
        "test policy");

    private sealed class TestCurrentUser(Guid userId) : ICurrentUserContext
    {
        public Guid? UserId => userId;
        public string? UserEmail => null;
        public string? AuthStrength => "oidc";
        public bool IsAuthenticated => true;
        public IReadOnlyList<string> Roles => ["admin"];
        public bool HasRole(string role) => Roles.Contains(role, StringComparer.OrdinalIgnoreCase);
    }
}
