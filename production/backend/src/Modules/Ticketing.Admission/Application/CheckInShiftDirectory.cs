using Microsoft.EntityFrameworkCore;
using Ticketing.Admission.Persistence;
using Ticketing.Core.Contracts.EventAccess;

namespace Ticketing.Admission.Application;

public sealed class CheckInShiftDirectory(AdmissionDbContext db) : ICheckInShiftDirectory
{
    public async Task<int> CountActiveAsync(Guid eventMemberId, DateTime at, CancellationToken cancellationToken = default)
    {
        return await db.Assignments.AsNoTracking().CountAsync(a =>
            a.EventMemberId == eventMemberId
            && a.RevokedAt == null
            && (a.ValidUntil == null || a.ValidUntil > at), cancellationToken);
    }
}
