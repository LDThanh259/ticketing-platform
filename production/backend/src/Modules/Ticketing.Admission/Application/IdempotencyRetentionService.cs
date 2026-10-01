using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Ticketing.Admission.Domain;
using Ticketing.Admission.Persistence;

namespace Ticketing.Admission.Application;

/// <summary>Cấu hình dọn bản ghi idempotency (D13 — đề xuất 7 ngày, owner chưa chốt).</summary>
public sealed class IdempotencyRetentionOptions
{
    public const string SectionName = "Admission:IdempotencyRetention";

    /// <summary>Số ngày giữ bản ghi đã hoàn tất. 0 = không dọn.</summary>
    public int RetentionDays { get; set; } = 7;

    /// <summary>Chu kỳ quét, phút.</summary>
    public int SweepIntervalMinutes { get; set; } = 60;

    /// <summary>Số bản ghi xoá mỗi lượt — xoá theo lô để không giữ khoá dài trên bảng đang ghi.</summary>
    public int BatchSize { get; set; } = 500;
}

/// <summary>
/// Dọn bản ghi idempotency cũ (Prompt 11.6).
///
/// <para><b>Chỉ xoá bản ghi ĐÃ HOÀN TẤT và đã cũ hơn retention.</b> Bản ghi
/// <see cref="IdempotencyStatus.InProgress"/> không bao giờ bị xoá dù cũ: nó đang là câu trả lời
/// cho một request đang chạy; xoá đi là biến một lần quét đang chờ thành một lần quét lại từ đầu
/// — tức làm hỏng đúng tính chất idempotent mà D1 yêu cầu. Bản ghi InProgress bị bỏ rơi thật sự
/// (crash giữa chừng) được xử lý bằng điều kiện tuổi riêng, không gộp vào đây.</para>
///
/// <para>Xoá theo lô: bảng đang được ghi mỗi lần quét vé, xoá một lần cả bảng sẽ giữ khoá và
/// chặn cổng vé đúng lúc đông nhất. Vòng lặp lấy mã theo lô cho tới khi hết bản ghi cũ.</para>
/// </summary>
public sealed class IdempotencyRetentionService(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    Microsoft.Extensions.Options.IOptions<IdempotencyRetentionOptions> options,
    ILogger<IdempotencyRetentionService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        if (settings.RetentionDays <= 0)
        {
            logger.LogInformation(
                "Idempotency retention tắt (RetentionDays <= 0) — bảng sẽ phình theo thời gian.");
            return;
        }

        var interval = TimeSpan.FromMinutes(Math.Max(1, settings.SweepIntervalMinutes));
        var batch = Math.Max(1, settings.BatchSize);

        // Lượt đầu chờ hết interval: vừa lúc khởi động thì bảng còn nhỏ, và một restart liên tiếp
        // không nên dồn quét vào đúng giây đông nhất.
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(interval, timeProvider, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            try
            {
                await SweepOnceAsync(batch, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Job dọn dẹp hỏng không được làm sập tiến trình; lượt sau sẽ thử lại.
                logger.LogError(ex, "Idempotency retention sweep thất bại — sẽ thử lại ở chu kỳ sau.");
            }
        }
    }

    /// <summary>
    /// Xoá một lô. Tách thành hàm public/internal để test gọi trực tiếp thay vì phải chờ chu kỳ —
    /// test theo thời gian thật là test sẽ đỏ theo tải máy, không phải theo logic.
    /// </summary>
    public async Task<int> SweepOnceAsync(int batchSize, CancellationToken ct)
    {
        // Cùng quy tắc với vòng lặp: RetentionDays <= 0 nghĩa là TẮT, không phải "xoá tất cả
        // những gì cũ hơn 0 ngày" (cách hiểu đó sẽ dọn sạch bảng sau mỗi lần chạy).
        if (options.Value.RetentionDays <= 0) return 0;

        var cutoff = timeProvider.GetUtcNow().UtcDateTime
            .AddDays(-options.Value.RetentionDays);

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdmissionDbContext>();

        var stale = await db.IdempotencyRecords
            .AsNoTracking()
            .Where(r => r.Status == IdempotencyStatus.Completed && r.CompletedAt < cutoff)
            .OrderBy(r => r.CompletedAt)
            .Select(r => r.Id)
            .Take(batchSize)
            .ToListAsync(ct);

        if (stale.Count == 0) return 0;

        await db.IdempotencyRecords
            .Where(r => stale.Contains(r.Id))
            .ExecuteDeleteAsync(ct);

        logger.LogInformation(
            "Idempotency retention: xoá {Count} bản ghi hoàn tất cũ hơn {Cutoff:O}", stale.Count, cutoff);
        return stale.Count;
    }
}