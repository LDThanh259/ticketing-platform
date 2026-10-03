using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Ticketing.Core.Models.Paging;
using Ticketing.Media.Application.Abstractions;
using Ticketing.Media.Domain.Entities;

namespace Ticketing.Media.Infrastructure.Persistence.Repositories;

/// <summary>
/// EF implementation cho IMediaRepository và IUploadSessionRepository.
/// Lưu data trong MediaDbContext. Sẽ hoàn thiện mapping sau khi có DbContext.
/// </summary>
public sealed class MediaRepository : IMediaRepository, IUploadSessionRepository
{
    private readonly MediaDbContext _db;

    public MediaRepository(MediaDbContext db)
    {
        _db = db;
    }

    public async Task AddAsync(MediaAsset asset, CancellationToken ct = default)
    {
        await _db.MediaAssets.AddAsync(asset, ct);
        await _db.SaveChangesAsync(ct);
    }

    public async Task<MediaAsset?> GetByIdAsync(Guid id, CancellationToken ct = default)
        => await _db.MediaAssets.Include(a => a.Variants)
            .FirstOrDefaultAsync(a => a.Id == id, ct);

    public async Task UpdateAsync(MediaAsset asset, CancellationToken ct = default)
    {
        _db.MediaAssets.Update(asset);
        await _db.SaveChangesAsync(ct);
    }

    public async Task CommitWithOutboxAsync(Func<NpgsqlConnection?, NpgsqlTransaction?, Task> writeOutbox, CancellationToken ct = default)
    {
        if (!_db.Database.IsRelational())
        {
            await _db.SaveChangesAsync(ct);
            await writeOutbox(null, null);
            return;
        }

        // BeginTransactionAsync opens the connection itself — an extra OpenConnectionAsync
        // would leave the connection open after commit, pinning a pool slot for the scope.
        await using var transaction = await _db.Database.BeginTransactionAsync(ct);
        try
        {
            await _db.SaveChangesAsync(ct);
            var connection = (NpgsqlConnection)_db.Database.GetDbConnection();
            await writeOutbox(connection, (NpgsqlTransaction)transaction.GetDbTransaction());
            await transaction.CommitAsync(ct);
        }
        catch
        {
            await transaction.RollbackAsync(ct);
            throw;
        }
    }

    public Task<MediaAsset?> GetByStorageKeyAsync(string key, CancellationToken ct = default)
        => _db.MediaAssets.FirstOrDefaultAsync(a => a.StorageKey == key, ct);

    public async Task<PagedResult<MediaAsset>> GetAllAsync(
        int page,
        int pageSize,
        string? module,
        string? status,
        Guid organizationId,
        CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);

        // Lọc tổ chức NGAY TRONG TRUY VẤN, không lọc ở controller: admin danh sách được
        // phép đọc asset của tổ chức mình có quyền, không phải của mọi tổ chức.
        var query = _db.MediaAssets.AsNoTracking()
            .Where(a => a.CreatedOrganizationId == organizationId);
        if (!string.IsNullOrWhiteSpace(module))
        {
            query = query.Where(a => a.OwnerModule == module);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(a => a.Status.ToString() == status);
        }

        var total = await query.LongCountAsync(ct);
        var items = await query
            .OrderByDescending(a => a.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Include(a => a.Variants)
            .ToListAsync(ct);

        return new PagedResult<MediaAsset>(items, total, page, pageSize);
    }

    public async Task AddSessionAsync(MediaUploadSession session, CancellationToken ct = default)
    {
        await _db.UploadSessions.AddAsync(session, ct);
        await _db.SaveChangesAsync(ct);
    }

    public async Task<MediaUploadSession?> GetSessionByIdAsync(Guid sessionId, CancellationToken ct = default)
    {
        return await _db.UploadSessions.FirstOrDefaultAsync(s => s.Id == sessionId, ct);
    }

    public async Task UpdateSessionAsync(MediaUploadSession session, CancellationToken ct = default)
    {
        _db.UploadSessions.Update(session);
        await _db.SaveChangesAsync(ct);
    }

    public async Task AddPartAsync(MediaUploadPart part, CancellationToken ct = default)
    {
        var existing = await _db.UploadParts.FirstOrDefaultAsync(p =>
            p.UploadSessionId == part.UploadSessionId && p.PartNumber == part.PartNumber, ct);
        if (existing is not null)
        {
            _db.UploadParts.Remove(existing);
        }
        await _db.UploadParts.AddAsync(part, ct);
        await _db.SaveChangesAsync(ct);
    }

    public async Task<List<MediaUploadPart>> GetPartsAsync(Guid sessionId, CancellationToken ct = default)
    {
        return await _db.UploadParts
            .Where(p => p.UploadSessionId == sessionId)
            .OrderBy(p => p.PartNumber)
            .ToListAsync(ct);
    }

    public async Task<List<MediaUploadSession>> GetExpiredSessionsAsync(DateTime now, CancellationToken ct = default)
    {
        return await _db.UploadSessions
            .Where(s => s.Status == UploadSessionStatus.InProgress && s.ExpiresAt < now)
            .ToListAsync(ct);
    }

    public Task<bool> TryClaimExpiredSessionAsync(Guid sessionId, DateTime now, CancellationToken ct = default)
        => _db.UploadSessions
            .Where(s => s.Id == sessionId && s.Status == UploadSessionStatus.InProgress && s.ExpiresAt < now)
            .ExecuteUpdateAsync(setters => setters.SetProperty(s => s.Status, UploadSessionStatus.Expired), ct)
            .ContinueWith(t => t.Result > 0, ct);
}
