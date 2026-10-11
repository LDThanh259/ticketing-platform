using Microsoft.EntityFrameworkCore;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Core.Contracts;

namespace Ticketing.Catalog.Infrastructure.Services;

/// <summary>
/// Implementation của <see cref="IShowOrganizationResolver"/>.
///
/// <para>Show không có cột <c>OrganizationId</c> — tổ chức nằm ở Event cha (Show thuộc một
/// Event), nên phải join. Không suy tổ chức từ venue: một venue có thể phục vụ nhiều tổ chức.</para>
///
/// <para>Show mồ côi (không còn event cha) trả <c>null</c> chứ không ném: đối với
/// Admission, "không truy vết được" và "show không tồn tại" phải dẫn tới cùng một kết luận
/// là không cấp được phân công.</para>
/// </summary>
public sealed class CatalogShowOrganizationResolver(CatalogDbContext db) : IShowOrganizationResolver
{
    public async Task<Guid?> GetOrganizationIdAsync(
        Guid showId, CancellationToken cancellationToken = default)
    {
        return await (
            from show in db.Shows.AsNoTracking()
            join evt in db.Events.AsNoTracking() on show.EventId equals evt.Id
            where show.Id == showId
            select (Guid?)evt.OrganizationId)
            .FirstOrDefaultAsync(cancellationToken);
    }
}