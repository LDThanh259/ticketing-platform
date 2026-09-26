using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Catalog.Domain;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Catalog.Infrastructure.Workers;
using Xunit;

namespace Ticketing.Catalog.Tests.Infrastructure;

/// <summary>
/// ShowStatusWorker trước đây chuyển trạng thái mọi show/ticket theo giờ mà không
/// join event: sau khi hủy event, show vẫn trôi Ongoing → Completed và vé vẫn
/// Scheduled → OnSale. Đó là trôi trạng thái trên lịch sử đã kết thúc; regression
/// ở đây giữ terminal state cho event/show đã hủy.
/// </summary>
public sealed class ShowStatusWorkerTests
{
    private static readonly Guid Organizer = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid Organization = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
    private static readonly DateTime Now = new(2030, 6, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task ProcessAsync_SkipsShowsAndTicketsOfCancelledEvent()
    {
        await using var db = new CatalogDbContext(new DbContextOptionsBuilder<CatalogDbContext>()
            .UseInMemoryDatabase($"catalog-worker-{Guid.NewGuid():N}").Options);

        var cancelled = CreateEvent("Cancelled event");
        var cancelledShow = cancelled.AddShow(Now.AddDays(-2), Now.AddDays(-1));
        cancelledShow.AddTicketType(null, "GA", 100m, 10, 1, 4, null, null, Now.AddDays(-2), Now.AddDays(1));
        cancelled.Cancel("cancelled by organizer");

        var live = CreateEvent("Live event");
        var liveShow = live.AddShow(Now.AddDays(-2), Now.AddDays(-1));
        var liveTicket = liveShow.AddTicketType(null, "GA", 100m, 10, 1, 4, null, null, Now.AddDays(-2), Now.AddDays(1));
        live.SubmitForReview(autoApprove: true, now: Now.AddDays(-5));

        db.Events.AddRange(cancelled, live);
        await db.SaveChangesAsync();

        var worker = new ShowStatusWorker(
            new SingleScopeFactory(db),
            new FixedTime(Now),
            new ConfigurationBuilder().Build(),
            NullLogger<ShowStatusWorker>.Instance);
        await worker.ProcessAsync(CancellationToken.None);
        // Scheduled → Ongoing và Ongoing → Completed là hai lượt riêng của worker.
        await worker.ProcessAsync(CancellationToken.None);
        await worker.ProcessAsync(CancellationToken.None);

        var storedCancelled = await db.Shows.AsNoTracking().SingleAsync(s => s.Id == cancelledShow.Id);
        var storedLive = await db.Shows.AsNoTracking().SingleAsync(s => s.Id == liveShow.Id);
        var storedCancelledTicket = await db.TicketTypes.AsNoTracking().SingleAsync(t => t.Id == cancelledShow.TicketTypes[0].Id);
        var storedLiveTicket = await db.TicketTypes.AsNoTracking().SingleAsync(t => t.Id == liveTicket.Id);

        Assert.Equal(ShowStatus.Scheduled, storedCancelled.Status);
        Assert.Equal(ShowStatus.Completed, storedLive.Status);
        Assert.Equal(TicketTypeStatus.Scheduled, storedCancelledTicket.Status);
        Assert.Equal(TicketTypeStatus.OnSale, storedLiveTicket.Status);
    }

    private static Event CreateEvent(string title) => Event.Create(
        title: title, description: null, category: null, mode: EventMode.Online,
        venueId: null, bannerMediaId: Guid.NewGuid(), bannerMobileMediaId: null,
        deliveryMode: null, refundPolicy: null, supportContactName: null, supportContactPhone: null,
        seoKeywords: null, bankName: null, bankAccountNumber: null, bankAccountHolder: null,
        bankBranch: null, organizerName: null, organizerInfo: null, organizerLogoMediaId: null,
        organizerId: Organizer, startAt: Now.AddDays(-5), endAt: Now.AddDays(5), organizationId: Organization,
        now: Now.AddDays(-5));

    private sealed class SingleScopeFactory(CatalogDbContext db) : IServiceScopeFactory
    {
        public IServiceScope CreateScope() => new SingleScope(db);

        private sealed class SingleScope(CatalogDbContext db) : IServiceScope, IAsyncDisposable
        {
            public IServiceProvider ServiceProvider { get; } = new Services(db);
            public void Dispose() { }
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }

        private sealed class Services(CatalogDbContext db) : IServiceProvider
        {
            public object? GetService(Type serviceType)
                => serviceType == typeof(CatalogDbContext) ? db : null;
        }
    }

    private sealed class FixedTime(DateTime utcNow) : Ticketing.Core.Abstractions.IDateTimeProvider
    {
        public DateTime UtcNow { get; } = utcNow;
        public DateTimeOffset UtcNowOffset { get; } = new(utcNow, TimeSpan.Zero);
    }
}
