using Microsoft.EntityFrameworkCore;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Core.Contracts;

namespace Ticketing.Catalog.Infrastructure.Services;

public sealed class CatalogEventPayeeReader(CatalogDbContext db) : ICatalogEventPayeeReader
{
    public async Task<CatalogEventPayeeDto?> GetPayeeAsync(Guid eventId, CancellationToken cancellationToken = default)
    {
        var row = await db.Events.AsNoTracking()
            .Where(e => e.Id == eventId)
            .Select(e => new { e.BankName, e.BankBranch, e.BankAccountNumber, e.BankAccountHolder })
            .FirstOrDefaultAsync(cancellationToken);
        if (row is null || string.IsNullOrWhiteSpace(row.BankAccountNumber)) return null;
        return new CatalogEventPayeeDto(
            Blank(row.BankName), Blank(row.BankBranch), row.BankAccountNumber.Trim(), Blank(row.BankAccountHolder));
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
