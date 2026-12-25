using Microsoft.EntityFrameworkCore;
using Ticketing.Admission.Persistence;
using Ticketing.Core.Contracts.EventAccess;

namespace Ticketing.Admission.Application;

public sealed class CheckInShiftDirectory(AdmissionDbContext db) : ICheckInShiftDirectory
{
    public async Task<int> CountActiveAsync(
        Guid staffUserId, IReadOnlyCollection<Guid> showIds, DateTime at, CancellationToken cancellationToken = default)
    {
        if (showIds.Count == 0) return 0;
        return await db.Assignments.AsNoTracking().CountAsync(a =>
            a.StaffUserId == staffUserId
            && showIds.Contains(a.ShowId)
            && a.RevokedAt == null
            && (a.ValidUntil == null || a.ValidUntil > at), cancellationToken);
    }
}
