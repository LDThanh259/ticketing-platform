using Ticketing.Media.Domain.Entities;
using Npgsql;

namespace Ticketing.Media.Application.Abstractions;

/// <summary>
/// Repository for MediaAsset — trừu tượng hóa persisted data giúp cho việc test dễ dàng.
/// </summary>
public interface IMediaRepository
{
    Task AddAsync(MediaAsset asset, CancellationToken ct = default);
    Task<MediaAsset?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<MediaAsset?> GetByStorageKeyAsync(string key, CancellationToken ct = default);
    Task UpdateAsync(MediaAsset asset, CancellationToken ct = default);
    Task CommitWithOutboxAsync(Func<NpgsqlConnection?, NpgsqlTransaction?, Task> writeOutbox, CancellationToken ct = default);
    Task<PagedResult<MediaAsset>> GetAllAsync(int page, int pageSize, string? module, string? status, CancellationToken ct = default);
}

/// <summary>
/// Tạo metadata upload session/part cho chunked.
/// </summary>
public interface IUploadSessionRepository
{
    Task AddSessionAsync(MediaUploadSession session, CancellationToken ct = default);
    Task<MediaUploadSession?> GetSessionByIdAsync(Guid sessionId, CancellationToken ct = default);
    Task UpdateSessionAsync(MediaUploadSession session, CancellationToken ct = default);
    Task AddPartAsync(MediaUploadPart part, CancellationToken ct = default);
    Task<List<MediaUploadPart>> GetPartsAsync(Guid sessionId, CancellationToken ct = default);
    Task<List<MediaUploadSession>> GetExpiredSessionsAsync(DateTime now, CancellationToken ct = default);
    Task<bool> TryClaimExpiredSessionAsync(Guid sessionId, DateTime now, CancellationToken ct = default);
}
