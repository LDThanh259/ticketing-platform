using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Core.Abstractions;

namespace Ticketing.Catalog.Infrastructure.Workers;

/// <summary>
/// Background job nhẹ: tự động chuyển trạng thái hiển thị nội bộ.
/// <para>
/// - Published Show: Scheduled → Ongoing (tới StartAt), Ongoing → Completed (qua EndAt).
/// - Event: Published → Completed khi mọi Show kết thúc.
/// - Published TicketType: Scheduled → OnSale (tới SaleStartAt).
/// Draft và PendingReview giữ nguyên lịch để vẫn có thể chỉnh sửa hoặc nhân bản.
/// Không cần Outbox vì chỉ là thay đổi hiển thị nội bộ (đúng plan mục 3.2).
/// </para>
/// </summary>
public sealed class ShowStatusWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IDateTimeProvider _time;
    private readonly ILogger<ShowStatusWorker> _logger;
    private readonly TimeSpan _interval;

    public ShowStatusWorker(
        IServiceScopeFactory scopeFactory,
        IDateTimeProvider time,
        IConfiguration configuration,
        ILogger<ShowStatusWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _time = time;
        _logger = logger;
        _interval = TimeSpan.FromSeconds(configuration.GetValue("Catalog:StatusPollSeconds", 60));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Catalog ShowStatusWorker started (interval {Interval}).", _interval);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Catalog ShowStatusWorker iteration failed.");
            }

            await Task.Delay(_interval, stoppingToken);
        }
    }

    internal async Task ProcessAsync(CancellationToken ct)
    {
        var now = _time.UtcNow;

        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();

        if (!db.Database.IsRelational())
        {
            await ProcessNonRelationalAsync(db, now, ct);
            return;
        }

        // Conditional updates prevent two worker replicas (or a concurrent cancellation)
        // from overwriting a newer terminal status with a stale tracked entity.
        var toOngoing = await db.Shows
            .Where(s => s.Status == ShowStatus.Scheduled && s.StartAt <= now
                && db.Events.Any(e => e.Id == s.EventId && e.Status == EventStatus.Published))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(s => s.Status, ShowStatus.Ongoing)
                .SetProperty(s => s.UpdatedAt, now), ct);

        var toCompleted = await db.Shows
            .Where(s => s.Status == ShowStatus.Ongoing && s.EndAt <= now
                && db.Events.Any(e => e.Id == s.EventId && e.Status == EventStatus.Published))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(s => s.Status, ShowStatus.Completed)
                .SetProperty(s => s.UpdatedAt, now), ct);

        var toOnSale = await db.TicketTypes
            .Where(t => t.Status == TicketTypeStatus.Scheduled && t.SaleStartAt <= now
                && db.Shows.Any(s => s.Id == t.ShowId
                    && s.Status != ShowStatus.Cancelled
                    && db.Events.Any(e => e.Id == s.EventId && e.Status == EventStatus.Published)))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(t => t.Status, TicketTypeStatus.OnSale)
                .SetProperty(t => t.UpdatedAt, now), ct);

        // Keep the close transition and seat release atomic; also clean rows from older closed tickets.
        int toClosed;
        await using (var closeTransaction = await db.Database.BeginTransactionAsync(ct))
        {
            toClosed = await db.TicketTypes
                .Where(t => t.Status == TicketTypeStatus.OnSale && t.SaleEndAt <= now
                    && db.Shows.Any(s => s.Id == t.ShowId
                        && s.Status != ShowStatus.Cancelled
                        && db.Events.Any(e => e.Id == s.EventId && e.Status == EventStatus.Published)))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(t => t.Status, TicketTypeStatus.Closed)
                    .SetProperty(t => t.UpdatedAt, now), ct);

            await db.Set<TicketTypeSeatAllocation>()
                .Where(allocation => db.TicketTypes.Any(ticket =>
                    ticket.Id == allocation.TicketTypeId && ticket.Status == TicketTypeStatus.Closed))
                .ExecuteDeleteAsync(ct);
            await closeTransaction.CommitAsync(ct);
        }

        var eventsCompleted = await db.Events
            .Where(e => e.Status == EventStatus.Published
                && db.Shows.Where(s => s.EventId == e.Id)
                    .All(s => s.Status == ShowStatus.Completed || s.Status == ShowStatus.Cancelled))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(e => e.Status, EventStatus.Completed)
                .SetProperty(e => e.UpdatedAt, now), ct);

        if (toOngoing > 0 || toCompleted > 0 || toOnSale > 0 || toClosed > 0 || eventsCompleted > 0)
        {
            _logger.LogInformation(
                "Catalog status transitions: {Ongoing} shows ongoing, {Completed} shows completed, {OnSale} ticket types on sale, {Closed} ticket types closed, {EventsCompleted} events completed.",
                toOngoing, toCompleted, toOnSale, toClosed, eventsCompleted);
        }
    }

    private async Task ProcessNonRelationalAsync(CatalogDbContext db, DateTime now, CancellationToken ct)
    {
        var publishedShowIds = (await db.Shows
                .Where(s => db.Events.Any(e => e.Id == s.EventId && e.Status == EventStatus.Published))
                .Where(s => s.Status != ShowStatus.Cancelled)
                .Select(s => s.Id)
                .ToListAsync(ct))
            .ToHashSet();

        var shows = await db.Shows.Where(s => publishedShowIds.Contains(s.Id)).ToListAsync(ct);
        foreach (var show in shows)
        {
            if (show.Status == ShowStatus.Scheduled && show.StartAt <= now) show.MarkOngoing(now);
            else if (show.Status == ShowStatus.Ongoing && show.EndAt <= now) show.MarkCompleted(now);
        }

        var ticketTypes = await db.TicketTypes.Where(t => publishedShowIds.Contains(t.ShowId)).ToListAsync(ct);
        foreach (var ticketType in ticketTypes)
        {
            if (ticketType.Status == TicketTypeStatus.Scheduled && ticketType.SaleStartAt <= now)
                ticketType.MarkOnSale(now);
            else if (ticketType.Status == TicketTypeStatus.OnSale && ticketType.SaleEndAt <= now)
                ticketType.Close(now);
        }

        var events = await db.Events.Where(e => e.Status == EventStatus.Published).ToListAsync(ct);
        foreach (var eventAggregate in events)
        {
            var allDone = await db.Shows.Where(s => s.EventId == eventAggregate.Id)
                .AllAsync(s => s.Status == ShowStatus.Completed || s.Status == ShowStatus.Cancelled, ct);
            if (allDone)
            {
                var toComplete = await db.Events.Include(e => e.Shows)
                    .FirstOrDefaultAsync(e => e.Id == eventAggregate.Id, ct);
                toComplete?.MarkCompleted(now);
            }
        }

        if (db.ChangeTracker.HasChanges()) await db.SaveChangesAsync(ct);
    }
}
