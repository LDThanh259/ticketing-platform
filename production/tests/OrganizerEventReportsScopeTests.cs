using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Ticketing.Admission.Application;
using Ticketing.Api.Controllers;
using Ticketing.Booking.Application.Queries;
using Ticketing.Catalog.Application.Queries;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Exceptions;
using Ticketing.Identity;
using Ticketing.Identity.Infrastructure;
using Ticketing.Infrastructure.Services;
using Ticketing.Payment.Application;
using Ticketing.Ticketing.Application;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class OrganizerEventReportsScopeTests
{
    [Fact]
    public async Task OrganizerA_ReportForBEventAndShow_Return404()
    {
        var organizationA = Guid.NewGuid();
        var organizationB = Guid.NewGuid();
        var organizerA = Guid.NewGuid();
        var organizerB = Guid.NewGuid();
        var eventA = NewEvent("A", organizerA, organizationA);
        var eventB = NewEvent("B", organizerB, organizationB);
        var showB = eventB.AddShow(eventB.StartAt.AddHours(1), eventB.EndAt.AddHours(-1));

        var options = new DbContextOptionsBuilder<CatalogDbContext>()
            .UseInMemoryDatabase($"organizer-scope-{Guid.NewGuid():N}")
            .Options;
        await using var catalog = new CatalogDbContext(options);
        catalog.Events.AddRange(eventA, eventB);
        await catalog.SaveChangesAsync();

        var currentUser = new ScopeTestCurrentUser(organizerA);
        var controller = new OrganizerEventReportsController(
            new OrganizerEventQueries(new CatalogRepository(catalog), new SystemDateTimeProvider()),
            tickets: null!,
            orders: null!,
            refunds: null!,
            checkIns: null!,
            currentUser,
            new ScopeTestPermissionEvaluator(),
            new InMemoryAuditLogService())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        controller.Request.Headers["X-Organization-Id"] = organizationA.ToString("D");

        var foreignEvent = await Assert.ThrowsAsync<NotFoundException>(
            () => controller.GetRevenueReport(eventB.Id, ct: CancellationToken.None));
        Assert.Equal(StatusCodes.Status404NotFound, foreignEvent.StatusCode);

        var foreignShow = await Assert.ThrowsAsync<NotFoundException>(
            () => controller.GetAttendees(eventA.Id, showId: showB.Id, ct: CancellationToken.None));
        Assert.Equal(StatusCodes.Status404NotFound, foreignShow.StatusCode);
    }

    [Fact]
    public async Task GetAttendees_SearchLongerThan100Characters_ReturnsBadRequest()
    {
        var controller = new OrganizerEventReportsController(
            eventQueries: null!, tickets: null!, orders: null!, refunds: null!, checkIns: null!,
            new ScopeTestCurrentUser(Guid.NewGuid()), new ScopeTestPermissionEvaluator(), new InMemoryAuditLogService())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        var result = await controller.GetAttendees(Guid.NewGuid(), q: new string('a', 101), ct: CancellationToken.None);

        Assert.IsType<BadRequestResult>(result.Result);
    }

    [Fact]
    public async Task Analytics_EnforcesEventScopeAndRecentOrderContractOmitsTechnicalId()
    {
        var organizationA = Guid.NewGuid();
        var organizationB = Guid.NewGuid();
        var organizerA = Guid.NewGuid();
        var organizerB = Guid.NewGuid();
        var eventA = NewEvent("A", organizerA, organizationA);
        var eventB = NewEvent("B", organizerB, organizationB);
        var options = new DbContextOptionsBuilder<CatalogDbContext>()
            .UseInMemoryDatabase($"organizer-analytics-scope-{Guid.NewGuid():N}")
            .Options;
        await using var catalog = new CatalogDbContext(options);
        catalog.Events.AddRange(eventA, eventB);
        await catalog.SaveChangesAsync();

        var controller = new OrganizerEventAnalyticsController(
            new OrganizerEventQueries(new CatalogRepository(catalog), new SystemDateTimeProvider()),
            inventory: null!,
            orders: null!,
            payments: null!,
            checkIns: null!,
            staffDirectory: null!,
            new ScopeTestCurrentUser(organizerA),
            new ScopeTestPermissionEvaluator(),
            new InMemoryAuditLogService())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        controller.Request.Headers["X-Organization-Id"] = organizationA.ToString("D");

        var foreignEvent = await Assert.ThrowsAsync<NotFoundException>(
            () => controller.GetInventory(eventB.Id, CancellationToken.None));

        Assert.Equal(StatusCodes.Status404NotFound, foreignEvent.StatusCode);
        Assert.DoesNotContain(
            typeof(OrganizerRecentOrderDto).GetProperties(),
            property => property.Name.Equals("OrderId", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(
            typeof(OrganizerStaffCheckInDto).GetProperties(),
            property => property.Name.Equals("StaffUserId", StringComparison.OrdinalIgnoreCase));
    }

    private static Event NewEvent(string title, Guid organizerId, Guid organizationId)
    {
        var start = DateTime.UtcNow.AddDays(1);
        return Event.Create(
            title: title,
            description: null,
            category: null,
            mode: EventMode.Online,
            venueId: null,
            bannerMediaId: null,
            bannerMobileMediaId: null,
            deliveryMode: null,
            refundPolicy: null,
            supportContactName: null,
            supportContactPhone: null,
            seoKeywords: null,
            bankName: null,
            bankAccountNumber: null,
            bankAccountHolder: null,
            bankBranch: null,
            organizerName: null,
            organizerInfo: null,
            organizerLogoMediaId: null,
            organizerId: organizerId,
            startAt: start,
            endAt: start.AddDays(1),
            organizationId: organizationId);
    }

    private sealed class ScopeTestCurrentUser(Guid userId) : ICurrentUserContext
    {
        public Guid? UserId => userId;
        public string? UserEmail => null;
        public string? AuthStrength => "oidc";
        public bool IsAuthenticated => true;
        public IReadOnlyList<string> Roles => [];
        public bool HasRole(string role) => false;
    }

    private sealed class ScopeTestPermissionEvaluator : IOrgPermissionEvaluator
    {
        public Task<bool> HasPermissionAsync(Guid userId, string permissionKey, Guid organizationId, CancellationToken cancellationToken = default)
            => Task.FromResult(false);
    }
}
