using Microsoft.AspNetCore.Http;
using Npgsql;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Models.Paging;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Infrastructure.RabbitMq;
using Ticketing.Media.Application.Abstractions;
using Ticketing.Media.Domain.Entities;

namespace Ticketing.Media.Tests.Fakes;

/// <summary>Fake ICurrentUserContext.</summary>
public sealed class FakeCurrentUser : ICurrentUserContext
{
    public Guid? UserId { get; set; } = Guid.Parse("11111111-1111-1111-1111-111111111111");
    public string? UserEmail { get; set; } = "user@example.com";
    public string? AuthStrength { get; set; } = "oidc";
    public bool IsAuthenticated { get; set; } = true;
    public IReadOnlyList<string> Roles { get; set; } = Array.Empty<string>();
    public bool HasRole(string role) => Roles.Contains(role);
}

/// <summary>
/// Fake IOrgPermissionEvaluator: cấp quyền theo tổ chức, giống Identity thật (default-deny).
/// Dùng để kiểm các nhánh quyền trong <c>MediaService</c> — trước đây nhánh admin đọc được
/// mọi asset được viết bằng <c>HasPermission</c> nên không bao giờ chạy, và không test nào
/// bắt được.
/// </summary>
public sealed class FakeOrgPermissionEvaluator : IOrgPermissionEvaluator
{
    /// <summary>Quyền cấp cho mọi tổ chức (giữ hành vi cũ cho các test không quan tâm org).</summary>
    public HashSet<string> Granted { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Quyền chỉ cấp cho đúng các tổ chức liệt kê — mô phỏng membership của Identity.</summary>
    public Dictionary<string, HashSet<Guid>> GrantedPerOrg { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Mọi lần hỏi, để assert evaluator thực sự được gọi và hỏi đúng tổ chức nào.</summary>
    public List<(Guid UserId, string PermissionKey, Guid OrganizationId)> Asked { get; } = new();

    public Task<bool> HasPermissionAsync(
        Guid userId, string permissionKey, Guid organizationId,
        CancellationToken cancellationToken = default)
    {
        Asked.Add((userId, permissionKey, organizationId));
        var allowed = Granted.Contains(permissionKey)
            || (GrantedPerOrg.TryGetValue(permissionKey, out var orgs) && orgs.Contains(organizationId));
        return Task.FromResult(allowed);
    }
}

public sealed class FakeHttpContextAccessor : IHttpContextAccessor
{
    public HttpContext? HttpContext { get; set; }
}

public sealed class FakePublicCatalogEventReader : IPublicCatalogEventReader
{
    public HashSet<Guid> PublicEventIds { get; } = new();
    public HashSet<Guid> PublicMapVenueIds { get; } = new();
    public HashSet<(Guid VenueId, Guid MapVersionId, Guid MediaId)> PublicMapVersionIds { get; } = new();

    public Task<bool> IsPublicAsync(Guid eventId, CancellationToken cancellationToken = default)
        => Task.FromResult(PublicEventIds.Contains(eventId));

    public Task<bool> IsPublicVenueAsync(Guid venueId, CancellationToken cancellationToken = default)
        => Task.FromResult(PublicMapVenueIds.Contains(venueId));

    public Task<bool> IsPublicMapImageAsync(
        Guid mediaId, Guid venueId, CancellationToken cancellationToken = default)
        => Task.FromResult(PublicMapVersionIds.Any(entry => entry.VenueId == venueId && entry.MediaId == mediaId));
}

public sealed class FakeMediaReferenceReader : IMediaReferenceReader
{
    public HashSet<Guid> ReferencedMediaIds { get; } = new();

    public Task<bool> IsMapImageReferencedAsync(
        Guid mediaId, Guid? venueId = null, CancellationToken cancellationToken = default)
        => Task.FromResult(ReferencedMediaIds.Contains(mediaId));
}

/// <summary>Fake IOutboxRepository ghi event vào list để assert.</summary>
public sealed class FakeOutboxRepository : IOutboxRepository
{
    public List<(string AggregateType, string AggregateId, string EventType, object Payload)> Written { get; } = new();

    public Task WriteAsync(
        string aggregateType,
        string aggregateId,
        string eventType,
        object payload,
        CancellationToken ct = default)
    {
        Written.Add((aggregateType, aggregateId, eventType, payload));
        return Task.CompletedTask;
    }

    public Task WriteAsync(
        string aggregateType,
        string aggregateId,
        string eventType,
        object payload,
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        CancellationToken ct = default)
        => WriteAsync(aggregateType, aggregateId, eventType, payload, ct);

    public Task<IReadOnlyList<OutboxMessage>> ClaimPendingAsync(int batchSize, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<OutboxMessage>>(Array.Empty<OutboxMessage>());

    public Task MarkPublishedAsync(Guid id, CancellationToken ct = default)
        => Task.CompletedTask;

    public Task MarkFailedAsync(Guid id, string error, DateTimeOffset nextAttemptAt, CancellationToken ct = default)
        => Task.CompletedTask;

    public Task QuarantineAsync(Guid id, string reason, CancellationToken ct = default)
        => Task.CompletedTask;

    public Task<long> GetBacklogCountAsync(CancellationToken ct = default)
        => Task.FromResult(0L);
}

/// <summary>Fake IRabbitMqMessagePublisher ghi message vào list để assert.</summary>
public sealed class FakeRabbitMqPublisher : IRabbitMqMessagePublisher
{
    public List<(string Queue, object Message)> Published { get; } = new();
    public bool PublishResult { get; set; } = true;

    public Task<bool> PublishAsync<T>(string queueName, T message, CancellationToken cancellationToken = default)
    {
        Published.Add((queueName, message!));
        return Task.FromResult(PublishResult);
    }
}

/// <summary>Fake IMediaRepository dùng Dictionary trong memory.</summary>
public sealed class FakeMediaRepository : IMediaRepository
{
    public Dictionary<Guid, MediaAsset> Assets { get; } = new();
    public int UpdateCount { get; private set; }
    public int CommitWithOutboxCount { get; private set; }

    /// <summary>Tổ chức mà lần gọi GetAllAsync gần nhất nhận vào — để test khẳng định
    /// endpoint thật sự lọc theo tổ chức chứ không chỉ hỏi quyền rồi liệt kê tất cả.</summary>
    public Guid? LastGetAllOrganizationId { get; private set; }

    public Task AddAsync(MediaAsset asset, CancellationToken ct = default)
    {
        Assets[asset.Id] = asset;
        return Task.CompletedTask;
    }

    public Task<MediaAsset?> GetByIdAsync(Guid id, CancellationToken ct = default)
        => Task.FromResult(Assets.TryGetValue(id, out var a) ? a : null);

    public Task<MediaAsset?> GetByStorageKeyAsync(string key, CancellationToken ct = default)
        => Task.FromResult(Assets.Values.FirstOrDefault(a => a.StorageKey == key));

    public Task UpdateAsync(MediaAsset asset, CancellationToken ct = default)
    {
        UpdateCount++;
        Assets[asset.Id] = asset;
        return Task.CompletedTask;
    }

    public async Task CommitWithOutboxAsync(Func<NpgsqlConnection?, NpgsqlTransaction?, Task> writeOutbox, CancellationToken ct = default)
    {
        CommitWithOutboxCount++;
        await writeOutbox(null, null);
    }

    public Task<PagedResult<MediaAsset>> GetAllAsync(int page, int pageSize, string? module, string? status, Guid organizationId, CancellationToken ct = default)
    {
        LastGetAllOrganizationId = organizationId;
        // Lọc tổ chức y như repository thật — fake phải giữ đúng hợp đồng lọc, nếu không
        // test sẽ xanh trong khi endpoint thật đã lọc (và ngược lại).
        var query = Assets.Values.Where(a => a.CreatedOrganizationId == organizationId).AsEnumerable();
        if (!string.IsNullOrWhiteSpace(module))
        {
            query = query.Where(a => a.OwnerModule == module);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(a => a.Status.ToString() == status);
        }

        var all = query.OrderByDescending(a => a.CreatedAt).ToList();
        var items = all.Skip((page - 1) * pageSize).Take(pageSize).ToList();
        return Task.FromResult(new PagedResult<MediaAsset>(items, all.Count, page, pageSize));
    }
}

/// <summary>Fake IUploadSessionRepository dùng Dictionary trong memory.</summary>
public sealed class FakeUploadSessionRepository : IUploadSessionRepository
{
    public Dictionary<Guid, MediaUploadSession> Sessions { get; } = new();
    public Dictionary<Guid, List<MediaUploadPart>> Parts { get; } = new();

    public Task AddSessionAsync(MediaUploadSession session, CancellationToken ct = default)
    {
        Sessions[session.Id] = session;
        return Task.CompletedTask;
    }

    public Task<MediaUploadSession?> GetSessionByIdAsync(Guid sessionId, CancellationToken ct = default)
        => Task.FromResult(Sessions.TryGetValue(sessionId, out var s) ? s : null);

    public Task UpdateSessionAsync(MediaUploadSession session, CancellationToken ct = default)
    {
        Sessions[session.Id] = session;
        return Task.CompletedTask;
    }

    public Task AddPartAsync(MediaUploadPart part, CancellationToken ct = default)
    {
        if (!Parts.TryGetValue(part.UploadSessionId, out var list))
        {
            list = new List<MediaUploadPart>();
            Parts[part.UploadSessionId] = list;
        }

        list.RemoveAll(p => p.PartNumber == part.PartNumber);
        list.Add(part);
        return Task.CompletedTask;
    }

    public Task<List<MediaUploadPart>> GetPartsAsync(Guid sessionId, CancellationToken ct = default)
        => Task.FromResult(Parts.TryGetValue(sessionId, out var list)
            ? list.OrderBy(p => p.PartNumber).ToList()
            : new List<MediaUploadPart>());

    public Task<List<MediaUploadSession>> GetExpiredSessionsAsync(DateTime now, CancellationToken ct = default)
        => Task.FromResult(Sessions.Values
            .Where(s => s.Status == UploadSessionStatus.InProgress && s.ExpiresAt < now)
            .ToList());

    public Task<bool> TryClaimExpiredSessionAsync(Guid sessionId, DateTime now, CancellationToken ct = default)
    {
        if (!Sessions.TryGetValue(sessionId, out var session) || session.Status != UploadSessionStatus.InProgress || session.ExpiresAt >= now)
            return Task.FromResult(false);
        session.MarkExpired();
        return Task.FromResult(true);
    }
}

/// <summary>Fake IStorageProvider ghi object vào Dictionary.</summary>
public sealed class FakeStorageProvider : IStorageProvider, IChunkedStorageProvider
{
    public Dictionary<string, byte[]> Objects { get; } = new();
    public List<string> Deleted { get; } = new();

    /// <summary>Số lần API phải đọc bytes từ storage — bằng 0 nghĩa là đã redirect.</summary>
    public int GetCount { get; private set; }
    public string? PresignedUploadUrl { get; set; }
    public string? PresignedDownloadUrl { get; set; }
    public string? UploadId { get; set; } = "fake-upload-1";

    public bool SupportsPresignedUrl { get; set; } = true;

    public Task<string> SaveAsync(string key, Stream content, string contentType, CancellationToken ct = default)
    {
        using var ms = new MemoryStream();
        content.CopyTo(ms);
        Objects[key] = ms.ToArray();
        return Task.FromResult(key);
    }

    public Task<Stream> GetAsync(string key, CancellationToken ct = default)
    {
        GetCount++;
        if (!Objects.TryGetValue(key, out var bytes))
        {
            throw new FileNotFoundException($"Object not found: {key}");
        }

        return Task.FromResult<Stream>(new MemoryStream(bytes));
    }

    public Task DeleteAsync(string key, CancellationToken ct = default)
    {
        Deleted.Add(key);
        Objects.Remove(key);
        return Task.CompletedTask;
    }

    public Task<string?> GetPresignedUploadUrlAsync(string key, TimeSpan expiry, CancellationToken ct = default)
        => Task.FromResult(PresignedUploadUrl);

    public Task<string?> GetPresignedDownloadUrlAsync(string key, TimeSpan expiry, CancellationToken ct = default)
        => Task.FromResult(PresignedDownloadUrl);

    // ===== IChunkedStorageProvider (in-memory, đủ cho test luồng) =====

    public Task<string> InitiateMultipartUploadAsync(string key, string contentType, CancellationToken ct)
        => Task.FromResult(UploadId!);

    public Task<PartUploadInfo> GetPartUploadUrlAsync(string key, string uploadId, int partNumber, Guid sessionId, CancellationToken ct)
        => Task.FromResult(new PartUploadInfo { UploadId = uploadId, PartNumber = partNumber, UploadUrl = $"/api/media/large-upload/{sessionId}/parts/{partNumber}" });

    public Task<string> UploadPartAsync(string key, string uploadId, int partNumber, Stream content, long sizeBytes, CancellationToken ct)
    {
        // Test không assert nội dung từng part — chỉ cần trả ETag giả.
        return Task.FromResult($"etag-{partNumber}");
    }

    public Task<string> CompleteMultipartUploadAsync(string key, string uploadId, List<PartETag> parts, CancellationToken ct)
    {
        // Test không gửi part thật; đánh dấu object tồn tại với bytes rỗng.
        if (!Objects.ContainsKey(key))
        {
            Objects[key] = Array.Empty<byte>();
        }

        return Task.FromResult(key);
    }

    public Task AbortMultipartUploadAsync(string key, string uploadId, CancellationToken ct)
        => Task.CompletedTask;

    public Task<List<PartInfo>> ListUploadedPartsAsync(string key, string uploadId, CancellationToken ct)
        => Task.FromResult(new List<PartInfo>());
}
