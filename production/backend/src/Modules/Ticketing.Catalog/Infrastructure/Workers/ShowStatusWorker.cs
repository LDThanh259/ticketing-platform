using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Core.Abstractions;

namespace Ticketing.Catalog.Infrastructure.Workers;

/// <summary>
/// Background job nhẹ: tự động chuyển trạng thái hiển thị nội bộ.
/// <para>
/// - Show: Scheduled → Ongoing (tới StartAt), Ongoing → Completed (qua EndAt).
/// - Event: Published → Completed khi mọi Show kết thúc.
/// - TicketType: Scheduled → OnSale (tới SaleStartAt).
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

        // Event/Show đã hủy thì không được tiếp tục trôi trạng thái: giữ nguyên
        // terminal state để lịch sử hiển thị nhất quán (và để test được).
        var closedShowIds = (await db.Shows
                .Where(s => s.Status == ShowStatus.Cancelled
                    || db.Events.Any(e => e.Id == s.EventId && e.Status == EventStatus.Cancelled))
                .Select(s => s.Id)
                .ToListAsync(ct))
            .ToHashSet();

        // Show: Scheduled → Ongoing
        var toOngoing = await db.Shows
            .Where(s => s.Status == ShowStatus.Scheduled && s.StartAt <= now && !closedShowIds.Contains(s.Id))
            .ToListAsync(ct);
        foreach (var show in toOngoing)
        {
            show.MarkOngoing(now);
        }

        // Show: Ongoing → Completed
        var toCompleted = await db.Shows
            .Where(s => s.Status == ShowStatus.Ongoing && s.EndAt <= now && !closedShowIds.Contains(s.Id))
            .ToListAsync(ct);
        foreach (var show in toCompleted)
        {
            show.MarkCompleted(now);
        }

        // TicketType: Scheduled → OnSale
        var toOnSale = await db.TicketTypes
            .Where(t => t.Status == TicketTypeStatus.Scheduled
                && t.SaleStartAt <= now
                && !closedShowIds.Contains(t.ShowId))
            .ToListAsync(ct);
        foreach (var ticketType in toOnSale)
        {
            ticketType.MarkOnSale(now);
        }

        // TicketType: OnSale → Closed khi quá SaleEndAt
        var toClosed = await db.TicketTypes
            .Where(t => t.Status == TicketTypeStatus.OnSale
                && t.SaleEndAt <= now
                && !closedShowIds.Contains(t.ShowId))
            .ToListAsync(ct);
        foreach (var ticketType in toClosed)
        {
            ticketType.Close(now);
        }

        // Event: Published → Completed khi mọi Show của Event đã Completed/Cancelled
        var publishedEventIds = await db.Events
            .Where(e => e.Status == EventStatus.Published)
            .Select(e => e.Id)
            .ToListAsync(ct);
        foreach (var eventId in publishedEventIds)
        {
            var allDone = await db.Shows
                .Where(s => s.EventId == eventId)
                .AllAsync(s => s.Status == ShowStatus.Completed || s.Status == ShowStatus.Cancelled, ct);
            if (allDone)
            {
                // Include để invariant "mọi show đã terminal" của Event.MarkCompleted
                // được kiểm trên chính aggregate, không dựa vào navigation fixup.
                var eventAggregate = await db.Events
                    .Include(e => e.Shows)
                    .FirstOrDefaultAsync(e => e.Id == eventId, ct);
                if (eventAggregate is not null)
                {
                    eventAggregate.MarkCompleted(now);
                }
            }
        }

        if (toOngoing.Count > 0 || toCompleted.Count > 0 || toOnSale.Count > 0 || toClosed.Count > 0 || db.ChangeTracker.HasChanges())
        {
            await db.SaveChangesAsync(ct);
            _logger.LogInformation(
                "Catalog status transitions: {Ongoing} shows ongoing, {Completed} shows completed, {OnSale} ticket types on sale, {Closed} ticket types closed.",
                toOngoing.Count, toCompleted.Count, toOnSale.Count, toClosed.Count);
        }
    }
}
