using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Ticketing.Core.Contracts.MapDefinition;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.MapDefinition.Domain;
using Ticketing.MapDefinition.Infrastructure.Persistence;

namespace Ticketing.MapDefinition.Infrastructure.Services;

/// <summary>
/// Triển khai tạo snapshot bất biến độc lập cho suất diễn sự kiện.
/// Đảm bảo xác thực nội dung, khóa đồng bộ số phiên bản theo venue, và kiểm tra tính toàn vẹn khi tái sử dụng key.
/// </summary>
public sealed class MapSnapshotCreator(
    MapDefinitionDbContext db) : IMapSnapshotCreator
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<Guid> CreateSnapshotAsync(
        Guid venueId,
        Guid actorId,
        Guid organizationId,
        Guid resourceId,
        VenueMapDto snapshotMap,
        Guid? sourceEventId = null,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");
        if (resourceId == Guid.Empty)
            resourceId = Guid.NewGuid();

        // 1. Kiểm tra tính hợp lệ toàn vẹn của snapshot theo hợp đồng chuẩn
        MapSnapshotValidator.Validate(snapshotMap, venueId);

        var snapshotJson = JsonSerializer.Serialize(snapshotMap, JsonOptions);
        if (System.Text.Encoding.UTF8.GetByteCount(snapshotJson) > MapDefinitionLimits.MaxSnapshotBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(snapshotMap), "Snapshot size exceeds limit.");
        }

        // 2. Đối chiếu khi resourceId đã tồn tại (Finding 5)
        var existing = await db.MapVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == resourceId, ct);
        if (existing is not null)
        {
            if (existing.CatalogVenueId != venueId)
            {
                throw new ConflictException(
                    BusinessErrorCodes.Conflict,
                    $"ResourceId {resourceId} đã được sử dụng cho địa điểm khác.");
            }

            if (existing.SourceEventId != sourceEventId)
            {
                throw new ConflictException(
                    BusinessErrorCodes.Conflict,
                    $"ResourceId {resourceId} đã được sử dụng cho sự kiện khác.");
            }

            if (!IsSnapshotJsonEquivalent(existing.SnapshotJson, snapshotMap))
            {
                throw new ConflictException(
                    BusinessErrorCodes.Conflict,
                    $"ResourceId {resourceId} đã tồn tại với nội dung sơ đồ khác.");
            }

            return existing.Id;
        }

        // 3. Cấp số phiên bản map theo venue có khóa hàng và retry (Finding 8)
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await using var tx = db.Database.IsRelational()
                    ? await db.Database.BeginTransactionAsync(ct)
                    : null;

                if (db.Database.IsRelational())
                {
                    await db.Database.ExecuteSqlInterpolatedAsync(
                        $"""
                        INSERT INTO map_venue_revisions ("CatalogVenueId", "Version", "UpdatedAt")
                        VALUES ({venueId}, 0, {DateTime.UtcNow})
                        ON CONFLICT ("CatalogVenueId") DO NOTHING
                        """, ct);

                    await db.Database.ExecuteSqlInterpolatedAsync(
                        $"""
                        SELECT "CatalogVenueId" FROM map_venue_revisions WHERE "CatalogVenueId" = {venueId} FOR UPDATE
                        """, ct);
                }

                var number = (await db.MapVersions.Where(v => v.CatalogVenueId == venueId)
                    .Select(v => (int?)v.VersionNumber).MaxAsync(ct) ?? 0) + 1;

                var version = MapVersion.Create(
                    resourceId,
                    venueId,
                    number,
                    1,
                    snapshotJson,
                    DateTime.UtcNow,
                    sourceEventId);

                db.MapVersions.Add(version);
                await db.SaveChangesAsync(ct);

                if (tx is not null)
                {
                    await tx.CommitAsync(ct);
                }

                return version.Id;
            }
            catch (DbUpdateException ex) when (attempt < 3 && IsVersionCollision(ex))
            {
                db.ChangeTracker.Clear();
                await Task.Delay(TimeSpan.FromMilliseconds(25 * (attempt + 1)), ct);
            }
        }
    }

    private static bool IsVersionCollision(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: "23505" or "40001" or "40P01" };

    private static bool IsSnapshotJsonEquivalent(string existingJson, VenueMapDto candidate)
    {
        try
        {
            var existingMap = JsonSerializer.Deserialize<VenueMapDto>(existingJson, JsonOptions);
            return MapSnapshotEquivalence.AreEquivalent(existingMap, candidate);
        }
        catch
        {
            return false;
        }
    }
}
