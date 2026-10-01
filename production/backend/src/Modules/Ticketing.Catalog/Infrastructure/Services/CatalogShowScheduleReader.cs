using Microsoft.EntityFrameworkCore;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Core.Contracts;

namespace Ticketing.Catalog.Infrastructure.Services;

/// <summary>
/// Implementation của <see cref="ICatalogShowScheduleReader"/> — lịch show từ CatalogDbContext.
/// Đăng ký trong AddCatalogModule.
/// </summary>
public sealed class CatalogShowScheduleReader(CatalogDbContext db) : ICatalogShowScheduleReader
{
    public async Task<ShowScheduleDto?> GetScheduleAsync(
        Guid showId, CancellationToken cancellationToken = default)
    {
        // Status là enum lưu dạng chuỗi nên so sánh ở bộ nhớ, không dịch được xuống SQL.
        var row = await db.Shows.AsNoTracking()
            .Where(x => x.Id == showId)
            .Select(x => new { x.StartAt, x.EndAt, x.Status })
            .FirstOrDefaultAsync(cancellationToken);
        if (row is null) return null;

        return new ShowScheduleDto(
            DateTime.SpecifyKind(row.StartAt, DateTimeKind.Utc),
            DateTime.SpecifyKind(row.EndAt, DateTimeKind.Utc),
            row.Status == ShowStatus.Cancelled);
    }
}