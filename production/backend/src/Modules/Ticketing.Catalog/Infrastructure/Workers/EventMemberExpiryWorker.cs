using Microsoft.Extensions.Hosting;
using Ticketing.Catalog.Application.EventMembers;

namespace Ticketing.Catalog.Infrastructure.Workers;

/// <summary>
/// Ghi <c>revoke_reason = expired</c> cho bản ghi nhân sự đã quá hạn. Quyền đã hết từ lúc quá hạn
/// (kiểm tra luôn so với <c>expires_at</c>); job chỉ làm dữ liệu nhất quán và phát tin thu hồi ca.
/// </summary>
public sealed class EventMemberExpiryWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<EventMemberExpiryWorker> logger) : BackgroundService
{
    private const int BatchSize = 200;
    private readonly TimeSpan _interval = TimeSpan.FromSeconds(configuration.GetValue("Catalog:EventMemberExpirySeconds", 300));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                int closed;
                do
                {
                    await using var scope = scopeFactory.CreateAsyncScope();
                    closed = await scope.ServiceProvider.GetRequiredService<EventMembershipService>()
                        .CloseExpiredAsync(BatchSize, stoppingToken);
                    if (closed > 0) logger.LogInformation("Closed {Count} expired event staff assignments.", closed);
                } while (closed == BatchSize && !stoppingToken.IsCancellationRequested);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Event staff expiry iteration failed.");
            }

            await Task.Delay(_interval, stoppingToken);
        }
    }
}
