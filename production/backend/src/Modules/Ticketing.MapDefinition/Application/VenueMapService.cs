using System.Data;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Ticketing.MapDefinition.Api;
using Ticketing.Core.Contracts.MapDefinition;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.MapDefinition.Domain;
using Ticketing.MapDefinition.Infrastructure.Persistence;
using Ticketing.Media.Application.Abstractions;

namespace Ticketing.MapDefinition.Application;

/// <summary>
/// Application service cho view cài đặt sơ đồ (Map Editor):
///   - <see cref="GetVenueMapAsync"/>: đọc live map của venue (ảnh nền + sections + rows)
///     cho Map Editor; public viewer dùng show snapshot bất biến của show.
///   - <see cref="SaveVenueMapAsync"/>: lưu replace-all kiểu PoC MapEditor, nhưng giữ
///     STABLE ID: section và row khớp theo ID trước, chỉ dùng tên/nhãn nếu thiếu ID. Seat tái sử
///     dụng theo vị trí trong row — vì Catalog TicketType và Inventory đã tham chiếu
///     các id này, không được phát sinh lại tùy tiện.
///
/// Ngữ nghĩa capacity sau khi save (khớp DbSeatMapReader):
///   - Ga     -> GaCapacity
///   - Seated -> số SeatDefinition IsActive thuộc section
/// </summary>
public sealed class VenueMapService(
    MapDefinitionDbContext db,
    IMapDefinitionVenueScope scope,
    IMapVersionReader versions,
    IMediaReader media)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<VenueMapDto?> GetVenueMapAsync(
        Guid venueId, Guid actorId, Guid organizationId, CancellationToken ct = default)
    {
        await EnsureVenueScopeAsync(venueId, actorId, organizationId, ct);
        return await GetVenueMapCoreAsync(venueId, ct);
    }

    /// <summary>
    /// Anonymous callers cannot read a mutable venue-wide live map. Public viewers
    /// must use a show-scoped immutable snapshot.
    /// </summary>
    public Task<VenueMapDto?> GetPublicVenueMapAsync(Guid venueId, CancellationToken ct = default)
        => Task.FromResult<VenueMapDto?>(null);

    private async Task<VenueMapDto?> GetVenueMapCoreAsync(Guid venueId, CancellationToken ct = default)
    {
        if (!db.Database.IsRelational() || db.Database.CurrentTransaction is not null)
            return await LoadVenueMapAsync(venueId, ct);

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            var map = await LoadVenueMapAsync(venueId, ct);
            await transaction.CommitAsync(ct);
            return map;
        }
        catch
        {
            await transaction.RollbackAsync(ct);
            throw;
        }
    }

    private async Task<VenueMapDto?> LoadVenueMapAsync(Guid venueId, CancellationToken ct)
    {
        var image = await db.VenueMapImages
            .AsNoTracking()
            .Where(i => i.CatalogVenueId == venueId)
            .OrderByDescending(i => i.CreatedAt)
            .ThenByDescending(i => i.Id)
            .Select(i => new { i.MapImageUrl, i.Rotation })
            .FirstOrDefaultAsync(ct);

        var imageUrl = image?.MapImageUrl;
        var rotation = image?.Rotation ?? 0;

        var sectionIds = await db.Sections
            .AsNoTracking()
            .Where(s => s.CatalogVenueId == venueId)
            .Select(s => s.Id)
            .ToListAsync(ct);

        if (sectionIds.Count == 0 && imageUrl is null)
            return null;

        var sections = await LoadSectionsAsync(sectionIds, ct);
        var revision = await db.VenueMapRevisions.AsNoTracking()
            .Where(r => r.CatalogVenueId == venueId)
            .Select(r => (long?)r.Version)
            .FirstOrDefaultAsync(ct) ?? 0;
        return new VenueMapDto(venueId, imageUrl, rotation, null, revision, sections);
    }

    public async Task<VenueMapDto?> GetMapVersionAsync(
        Guid versionId, Guid actorId, Guid organizationId, CancellationToken ct = default)
    {
        var map = await versions.GetMapAsync(versionId, ct);
        if (map is not null)
            await EnsureVenueScopeAsync(map.VenueId, actorId, organizationId, ct);
        return map;
    }

    /// <summary>Reads a snapshot for an anonymous viewer only when a public show is assigned.</summary>
    public async Task<VenueMapDto?> GetPublicMapVersionAsync(Guid versionId, CancellationToken ct = default)
    {
        if (!await scope.IsVersionAssignedToPublicShowAsync(versionId, ct))
            return null;
        return await versions.GetMapAsync(versionId, ct);
    }

    public Task<SaveVenueMapResult> SaveVenueMapAsync(
        Guid venueId, SaveVenueMapRequest request, Guid actorId, Guid organizationId = default, CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");
        return scope.ExecuteWithVenueWriteLockAsync(
            venueId,
            () => SaveVenueMapLockedAsync(venueId, request, actorId, organizationId, ct),
            ct);
    }

    private async Task<SaveVenueMapResult> SaveVenueMapLockedAsync(
        Guid venueId, SaveVenueMapRequest request, Guid actorId, Guid organizationId, CancellationToken ct)
    {
        await EnsureWriteScopeAsync(venueId, actorId, organizationId, ct);
        Validate(request);

        var requestSections = request.Sections ?? [];
        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct)
            : null;

        if (request.ExpectedVersion is < 0)
            throw new VenueMapValidationException("expectedVersion không hợp lệ.");

        // A venue created after the migration still has no revision row. Insert
        // it atomically before the read so two first saves cannot both own the
        // primary key; the backfill in the migration covers pre-existing maps.
        if (db.Database.IsRelational())
        {
            try
            {
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"""
                    INSERT INTO map_venue_revisions ("CatalogVenueId", "Version", "UpdatedAt")
                    VALUES ({venueId}, 0, {DateTime.UtcNow})
                    ON CONFLICT ("CatalogVenueId") DO NOTHING
                    """, ct);
            }
            catch (PostgresException ex) when (ex.SqlState is "40001" or "23505")
            {
                if (transaction is not null) await transaction.RollbackAsync(ct);
                throw new ConflictException(
                    BusinessErrorCodes.MapVersionConflict,
                    "Sơ đồ đã thay đổi trên server; hãy tải lại bản mới trước khi lưu.");
            }
        }

        // Resolve and track the aggregate revision before mutating sections.
        // Older clients may omit the token; a supplied token is always enforced.
        var revision = await db.VenueMapRevisions
            .FirstOrDefaultAsync(r => r.CatalogVenueId == venueId, ct);
        var currentVersion = revision?.Version ?? 0;
        if (request.ExpectedVersion is { } expectedVersion && expectedVersion != currentVersion)
        {
            throw new ConflictException(
                BusinessErrorCodes.MapVersionConflict,
                "Sơ đồ đã thay đổi trên server; hãy tải lại bản mới trước khi lưu.");
        }

        // ===== 1. Ảnh nền (VenueMapImage) — gồm cả góc xoay =====
        // MapImageRotation == null nghĩa là "không đổi" (client cũ/import JSON).
        var hasRotation = request.MapImageRotation.HasValue;
        var rotation = NormalizeRotation(request.MapImageRotation);
        var currentImage = await db.VenueMapImages
            .Where(i => i.CatalogVenueId == venueId)
            .OrderByDescending(i => i.CreatedAt)
            .ThenByDescending(i => i.Id)
            .FirstOrDefaultAsync(ct);

        // Only the internal Media download route is a valid map image. Validate
        // every effective URL (including an unchanged legacy row), then attach an
        // unowned asset to this venue so another venue cannot claim it later.
        if (request.MapImageUrl is { } requestedImageUrl
            && !TryParseMapImageUrl(requestedImageUrl, out _))
        {
            throw new VenueMapValidationException("Ảnh nền phải là URL media nội bộ đã sẵn sàng.");
        }

        var imageUrlToValidate = request.RemoveMapImage
            ? null
            : request.MapImageUrl?.Trim() ?? currentImage?.MapImageUrl;
        if (imageUrlToValidate is not null)
        {
            if (!TryParseMapImageUrl(imageUrlToValidate, out var mediaId)
                || !await media.ExistsImageAsync(
                    mediaId, "MapDefinition", actorId, organizationId, venueId, ct))
            {
                throw new VenueMapValidationException("Ảnh nền không tồn tại, chưa sẵn sàng hoặc không thuộc venue.");
            }

            await media.AttachOwnerAsync(
                mediaId, "MapDefinition", venueId, actorId, organizationId, ct);
        }

        if (request.RemoveMapImage)
        {
            var images = await db.VenueMapImages
                .Where(i => i.CatalogVenueId == venueId)
                .ToListAsync(ct);
            db.VenueMapImages.RemoveRange(images);
        }
        else if (!string.IsNullOrWhiteSpace(request.MapImageUrl))
        {
            var url = request.MapImageUrl.Trim();

            if (currentImage is null)
            {
                db.VenueMapImages.Add(new VenueMapImage
                {
                    Id = Guid.NewGuid(),
                    CatalogVenueId = venueId,
                    MapImageUrl = url,
                    Rotation = rotation,
                    CreatedAt = DateTime.UtcNow,
                });
            }
            else
            {
                var urlChanged = !string.Equals(currentImage.MapImageUrl, url, StringComparison.Ordinal);
                var rotationChanged = hasRotation && currentImage.Rotation != rotation;
                if (urlChanged || rotationChanged)
                {
                    currentImage.MapImageUrl = url;
                    if (hasRotation) currentImage.Rotation = rotation;
                    currentImage.CreatedAt = DateTime.UtcNow;
                }
            }
        }
        else if (request.MapImageRotation.HasValue && currentImage is not null)
        {
            if (currentImage.Rotation != rotation)
            {
                currentImage.Rotation = rotation;
                currentImage.CreatedAt = DateTime.UtcNow;
            }
        }

        // ===== 2. Sections hiện có =====
        var existingSections = await db.Sections
            .Where(s => s.CatalogVenueId == venueId)
            .Include(s => s.Rows)
            .ThenInclude(r => r.Seats)
            .ToListAsync(ct);

        // Reserve explicit IDs before matching by name, even if the new section comes first.
        var reservedSectionIds = requestSections.Where(s => s.Id.HasValue).Select(s => s.Id!.Value).ToHashSet();
        var resolvedSections = requestSections.Select(req => new
        {
            Request = req,
            Existing = req.Id.HasValue
                ? existingSections.FirstOrDefault(s => s.Id == req.Id.Value)
                : existingSections.FirstOrDefault(s => !reservedSectionIds.Contains(s.Id) &&
                    string.Equals(s.Name, req.Name?.Trim() ?? string.Empty, StringComparison.OrdinalIgnoreCase))
        }).ToList();

        foreach (var item in resolvedSections)
        {
            if (item.Request.Id is { } suppliedId && item.Existing is null)
                throw new VenueMapValidationException($"ID section không tồn tại trong venue: {suppliedId}.");
        }

        // Xóa section không còn trong payload, nhưng không để dangling Catalog references.
        var keepIds = resolvedSections.Where(x => x.Existing is not null).Select(x => x.Existing!.Id).ToHashSet();
        foreach (var stale in existingSections.Where(s => !keepIds.Contains(s.Id)).ToList())
        {
            if (await scope.HasTicketTypeReferenceAsync(stale.Id, ct))
                throw new ConflictException(BusinessErrorCodes.Conflict,
                    $"Không thể xóa section {stale.Id} vì đang được TicketType tham chiếu.");
            RemoveSection(stale);
        }

        // ===== 3. Upsert từng section =====
        var renamedRows = new List<(Row Row, string Label)>();
        foreach (var item in resolvedSections)
        {
            var req = item.Request;
            // Client gửi id → chỉ match theo id; id không thuộc venue bị reject ở
            // bước resolve trước để không tạo section thay thế ngoài ý muốn.
            // Không có id (vd import JSON) → match theo tên.
            var existing = item.Existing;

            if (existing is not null)
            {
                var referencedCapacity = await scope.GetMaxTicketTypeCapacityAsync(existing.Id, ct);
                if (referencedCapacity is { } requiredCapacity &&
                    RequestedCapacity(req) < requiredCapacity)
                {
                    throw new ConflictException(BusinessErrorCodes.Conflict,
                        $"Không thể giảm sức chứa section {existing.Id} xuống dưới capacity TicketType đang tham chiếu ({requiredCapacity}).");
                }
            }

            var type = (SectionType)req.Type;

            if (existing is null)
            {
                var section = new Section
                {
                    Id = Guid.NewGuid(),
                    CatalogVenueId = venueId,
                    Name = req.Name!.Trim(),
                    Type = type,
                    PolygonPointsJson = SerializePoints(req.Points),
                    Color = NormalizeColor(req.Color),
                    GaCapacity = type == SectionType.Ga ? req.GaCapacity : null,
                };
                ApplyRows(section, req.Rows, renamedRows);
                db.Sections.Add(section);
                existingSections.Add(section);
            }
            else
            {
                existing.Name = req.Name!.Trim();
                existing.Type = type;
                existing.PolygonPointsJson = SerializePoints(req.Points);
                existing.Color = NormalizeColor(req.Color);
                existing.GaCapacity = type == SectionType.Ga ? req.GaCapacity : null;
                ApplyRows(existing, req.Rows, renamedRows);
            }
        }

        var nextVersion = currentVersion + 1;
        if (revision is null)
        {
            revision = new VenueMapRevision
            {
                CatalogVenueId = venueId,
                Version = nextVersion,
                UpdatedAt = DateTime.UtcNow,
            };
            db.VenueMapRevisions.Add(revision);
        }
        else
        {
            revision.Version = nextVersion;
            revision.UpdatedAt = DateTime.UtcNow;
        }

        try
        {
            // Release the original labels before swapping them under the unique
            // (SectionId, RowLabel) index. Both writes share the venue transaction.
            if (transaction is not null && renamedRows.Count > 0)
            {
                foreach (var (row, _) in renamedRows) row.RowLabel = $"__edit_{Guid.NewGuid():N}";
                await db.SaveChangesAsync(ct);
                foreach (var (row, label) in renamedRows) row.RowLabel = label;
            }
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            if (transaction is not null) await transaction.RollbackAsync(ct);
            throw new ConflictException(
                BusinessErrorCodes.MapVersionConflict,
                "Sơ đồ đã thay đổi trên server; hãy tải lại bản mới trước khi lưu.");
        }
        catch (DbUpdateException ex) when (IsRevisionUniqueViolation(ex))
        {
            if (transaction is not null) await transaction.RollbackAsync(ct);
            // The other first-save transaction now owns the revision row. Clear
            // the failed insert before reloading so the winner's row is visible.
            db.ChangeTracker.Clear();
            var persistedRevision = await db.VenueMapRevisions.AsNoTracking()
                .Where(r => r.CatalogVenueId == venueId)
                .Select(r => (long?)r.Version)
                .FirstOrDefaultAsync(ct);
            if (persistedRevision is not null)
                throw new ConflictException(
                    BusinessErrorCodes.MapVersionConflict,
                    "Sơ đồ đã thay đổi trên server; hãy tải lại bản mới trước khi lưu.");
            throw;
        }

        // Trả về DTO với id mới nhất
        var resultSections = await LoadSectionsAsync(
            existingSections.Select(s => s.Id).ToList(), ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return new SaveVenueMapResult(venueId, nextVersion, resultSections);
    }

    private static bool IsRevisionUniqueViolation(DbUpdateException exception)
    {
        var postgres = exception.InnerException as PostgresException;
        return postgres?.SqlState == "23505"
            && (string.IsNullOrEmpty(postgres.ConstraintName)
                || postgres.ConstraintName.Contains("map_venue_revisions", StringComparison.OrdinalIgnoreCase));
    }

    // Kept for module/unit callers that do not have an identity boundary.
    public Task<SaveVenueMapResult> SaveVenueMapAsync(
        Guid venueId, SaveVenueMapRequest request, CancellationToken ct = default)
        => throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");

    private async Task EnsureVenueScopeAsync(Guid venueId, Guid actorId, Guid organizationId, CancellationToken ct)
    {
        if (organizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");
        var ownerId = await scope.GetVenueOwnerIdAsync(venueId, ct);
        if (ownerId is null)
            throw new NotFoundException(BusinessErrorCodes.VenueNotFound, "Venue not found.");
        var venueOrganizationId = await scope.GetVenueOrganizationIdAsync(venueId, ct);
        if (ownerId != actorId || venueOrganizationId != organizationId)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Venue is outside the actor scope.");
    }

    private async Task EnsureWriteScopeAsync(Guid venueId, Guid actorId, Guid organizationId, CancellationToken ct)
    {
        await EnsureVenueScopeAsync(venueId, actorId, organizationId, ct);
        if (await scope.HasLegacyPublicEventAsync(venueId, ct))
            throw new ConflictException(BusinessErrorCodes.MapImmutable,
                "Không thể sửa sơ đồ live khi còn event public chưa được gắn map version bất biến.");
    }

    // ============================================================
    // Helpers
    // ============================================================

    private async Task<List<MapSectionDto>> LoadSectionsAsync(List<Guid> sectionIds, CancellationToken ct)
    {
        if (sectionIds.Count == 0) return [];

        var sections = await db.Sections
            .AsNoTracking()
            .Where(s => sectionIds.Contains(s.Id))
            .Include(s => s.Rows)
            .ThenInclude(r => r.Seats)
            .ToListAsync(ct);

        return sections
            .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .Select(s => new MapSectionDto(
                s.Id,
                s.Name,
                (int)s.Type,
                DeserializePoints(s.PolygonPointsJson),
                s.Color,
                s.GaCapacity,
                s.Rows.SelectMany(r => r.Seats).Count(x => x.IsActive),
                s.Rows
                    .OrderBy(r => r.DisplayOrder)
                    .ThenBy(r => r.RowLabel, StringComparer.OrdinalIgnoreCase)
                    // Generated rows must still carry persisted SeatDefinition IDs;
                    // Inventory provisions from the immutable snapshot, not a count.
                    .Select(r => new MapRowDto(
                        r.Id,
                        r.RowLabel,
                        r.DisplayOrder,
                        r.Seats.Count(x => x.IsActive),
                        r.Seats
                            .OrderBy(s => NaturalKey(s.SeatNumber))
                            .ThenBy(s => s.SeatNumber, StringComparer.Ordinal)
                            .Select(s => new MapSeatDto(
                                s.Id,
                                s.SeatNumber,
                                s.PositionX,
                                s.PositionY,
                                s.IsActive))
                            .ToList(),
                        IsGeneratedRow(r)))
                    .ToList()))
            .ToList();
    }

    /// <summary>
    /// Đồng bộ rows/seats của section theo payload, tái sử dụng tối đa id cũ:
    /// ưu tiên ID hàng, sau đó khớp theo nhãn với các hàng chưa được chỉ định. Seat có 2 chế độ:
    /// <list type="bullet">
    /// <item><see cref="RowRequest.Seats"/> có mặt → đồng bộ CHI TIẾT theo danh sách:
    /// match số ghế để giữ id, cập nhật vị trí/active, thêm mới, xóa phần thừa —
    /// hỗ trợ tắt ghế và thêm ghế ngoài lưới.</item>
    /// <item>Không có Seats → sinh lưới theo <see cref="RowRequest.SeatCount"/> như cũ.</item>
    /// </list>
    /// </summary>
    private void ApplyRows(Section section, IReadOnlyList<RowRequest>? rowRequests,
        List<(Row Row, string Label)> renamedRows)
    {
        var requests = rowRequests ?? [];
        if (section.Type == SectionType.Ga || requests.Count == 0)
        {
            // GA không dùng rows/seats — dọn sạch để capacity chỉ đọc từ GaCapacity.
            foreach (var row in section.Rows.ToList()) RemoveRow(row);
            section.Rows.Clear();
            return;
        }

        var reservedRowIds = requests.Where(r => r.Id.HasValue).Select(r => r.Id!.Value).ToHashSet();
        var existingById = section.Rows.ToDictionary(r => r.Id);
        var usedRowIds = new HashSet<Guid>();
        foreach (var req in requests)
        {
            var label = req.RowLabel!.Trim();
            Row? row;
            if (req.Id is { } requestedRowId)
            {
                if (!existingById.TryGetValue(requestedRowId, out row))
                    throw new VenueMapValidationException($"ID hàng không tồn tại trong section: {requestedRowId}.");
            }
            else
            {
                row = existingById.Values.FirstOrDefault(r =>
                    !reservedRowIds.Contains(r.Id) && !usedRowIds.Contains(r.Id)
                    && string.Equals(r.RowLabel, label, StringComparison.OrdinalIgnoreCase));
            }

            if (row is null)
            {
                row = new Row { Id = Guid.NewGuid(), SectionId = section.Id };
                section.Rows.Add(row);
            }
            else if (row.RowLabel != label)
            {
                renamedRows.Add((row, label));
            }
            usedRowIds.Add(row.Id);

            row.RowLabel = label;
            row.DisplayOrder = req.DisplayOrder;

            if (req.Seats is not null)
            {
                // Chế độ layout chi tiết (kể cả danh sách rỗng = xóa hết ghế của hàng)
                SyncSeatsDetailed(row, req.Seats);
            }
            else
            {
                SyncSeats(row, Math.Clamp(req.SeatCount, 0, MapDefinitionLimits.MaxSeatsPerRow));
            }
        }

        // Rows không còn trong payload → xóa
        foreach (var stale in section.Rows.Where(r => !usedRowIds.Contains(r.Id)).ToList())
        {
            RemoveRow(stale);
            section.Rows.Remove(stale);
        }
    }

    private void SyncSeats(Row row, int targetCount)
    {
        var existing = row.Seats
            .OrderBy(s => NaturalKey(s.SeatNumber))
            .ThenBy(s => s.SeatNumber, StringComparer.Ordinal)
            .ToList();

        // Giữ ID theo thứ tự, bỏ tọa độ thủ công để IsGeneratedRow nhận đúng lưới mới.
        for (var i = 0; i < Math.Min(existing.Count, targetCount); i++)
        {
            existing[i].IsActive = true;
            existing[i].SeatNumber = FormatSeatNumber(i + 1);
            existing[i].PositionX = null;
            existing[i].PositionY = null;
        }

        if (existing.Count > targetCount)
        {
            foreach (var extra in existing.Skip(targetCount))
            {
                row.Seats.Remove(extra);
                db.SeatDefinitions.Remove(extra);
            }
        }
        else if (existing.Count < targetCount)
        {
            for (var i = existing.Count; i < targetCount; i++)
            {
                row.Seats.Add(new SeatDefinition
                {
                    Id = Guid.NewGuid(),
                    RowId = row.Id,
                    SeatNumber = FormatSeatNumber(i + 1),
                    PositionX = null,
                    PositionY = null,
                    IsActive = true,
                });
            }
        }
    }

    /// <summary>
    /// Đồng bộ ghế CHI TIẾT theo danh sách client gửi (chế độ layout tay):
    /// match theo SeatNumber để giữ id, cập nhật vị trí/IsActive; thiếu thì tạo,
    /// thừa (không còn trong payload) thì xóa — cho phép tắt ghế và thêm ghế
    /// ngoài lưới chuẩn hàng×số lượng.
    /// </summary>
    private void SyncSeatsDetailed(Row row, IReadOnlyList<SeatRequest> requests)
    {
        var existingByNumber = row.Seats.ToDictionary(s => s.SeatNumber, StringComparer.Ordinal);
        var seenNumbers = new HashSet<string>(StringComparer.Ordinal);

        foreach (var req in requests)
        {
            var number = req.SeatNumber.Trim();
            if (number.Length == 0 || number.Length > 50)
                throw new VenueMapValidationException($"Số ghế không hợp lệ ở hàng \"{row.RowLabel}\".");
            if (!seenNumbers.Add(number))
                throw new VenueMapValidationException($"Số ghế \"{number}\" bị trùng ở hàng \"{row.RowLabel}\".");

            if (existingByNumber.TryGetValue(number, out var seat))
            {
                seat.PositionX = ClampCoordinate(req.PositionX);
                seat.PositionY = ClampCoordinate(req.PositionY);
                seat.IsActive = req.IsActive;
            }
            else
            {
                var created = new SeatDefinition
                {
                    Id = Guid.NewGuid(),
                    RowId = row.Id,
                    SeatNumber = number,
                    PositionX = ClampCoordinate(req.PositionX),
                    PositionY = ClampCoordinate(req.PositionY),
                    IsActive = req.IsActive,
                };
                row.Seats.Add(created);
                existingByNumber[number] = created;
            }
        }

        foreach (var stale in row.Seats.Where(s => !seenNumbers.Contains(s.SeatNumber)).ToList())
        {
            row.Seats.Remove(stale);
            db.SeatDefinitions.Remove(stale);
        }
    }

    private static decimal? ClampCoordinate(decimal? value)
        => value is null ? null : Math.Clamp(value.Value, -100_000, 100_000);

    private static bool IsGeneratedRow(Row row)
    {
        var ordered = row.Seats
            .OrderBy(s => NaturalKey(s.SeatNumber))
            .ThenBy(s => s.SeatNumber, StringComparer.Ordinal)
            .ToList();
        return ordered.Count == 0 || ordered.Select((seat, index) =>
            seat.IsActive
            && seat.PositionX is null
            && seat.PositionY is null
            && string.Equals(seat.SeatNumber, FormatSeatNumber(index + 1), StringComparison.Ordinal)).All(ok => ok);
    }

    private void RemoveSection(Section section)
    {
        foreach (var row in section.Rows.ToList()) RemoveRow(row);
        db.Sections.Remove(section);
    }

    private void RemoveRow(Row row)
    {
        foreach (var seat in row.Seats.ToList()) db.SeatDefinitions.Remove(seat);
        db.Rows.Remove(row);
    }

    private static void Validate(SaveVenueMapRequest request)
    {
        if (request?.Sections is null || request.Sections.Count == 0)
            throw new VenueMapValidationException("Sơ đồ phải có ít nhất một khu vực (section).");

        if (request.Sections.Count > MapDefinitionLimits.MaxTotalSections)
            throw new VenueMapValidationException($"Số section vượt giới hạn {MapDefinitionLimits.MaxTotalSections}.");

        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenSectionIds = new HashSet<Guid>();
        var seenRowIds = new HashSet<Guid>();
        long totalRows = 0;
        long totalSeats = 0;
        foreach (var s in request.Sections)
        {
            var name = s.Name?.Trim();
            if (string.IsNullOrWhiteSpace(name))
                throw new VenueMapValidationException("Mỗi khu vực cần có tên.");
            if (name.Length > 200)
                throw new VenueMapValidationException("Tên khu vực tối đa 200 ký tự.");
            if (!seenNames.Add(name))
                throw new VenueMapValidationException($"Tên khu vực bị trùng: \"{name}\".");
            if (s.Id == Guid.Empty)
                throw new VenueMapValidationException("ID khu vực không được rỗng.");
            if (s.Id is { } sectionId && !seenSectionIds.Add(sectionId))
                throw new VenueMapValidationException($"ID khu vực bị trùng: \"{sectionId}\".");

            if (s.Type is not ((int)SectionType.Ga) and not ((int)SectionType.Seated))
                throw new VenueMapValidationException($"Loại khu vực không hợp lệ cho \"{name}\".");

            ValidatePoints(name, s.Points);

            var rows = s.Rows ?? [];
            totalRows += rows.Count;
            if (totalRows > MapDefinitionLimits.MaxTotalRows)
                throw new VenueMapValidationException($"Tổng số hàng vượt giới hạn {MapDefinitionLimits.MaxTotalRows}.");
            foreach (var row in rows)
            {
                totalSeats += row.Seats?.Count ?? Math.Max(0, row.SeatCount);
                if (totalSeats > MapDefinitionLimits.MaxTotalSeats)
                    throw new VenueMapValidationException($"Tổng số ghế vượt giới hạn {MapDefinitionLimits.MaxTotalSeats}.");
            }

            if (s.Type == (int)SectionType.Ga)
            {
                if (s.GaCapacity is null || s.GaCapacity < 0 || s.GaCapacity > 100_000)
                    throw new VenueMapValidationException(
                        $"Khu vực \"{name}\" loại GA cần sức chứa hợp lệ (0..100000).");
            }
            else
            {
                if (rows.Count > MapDefinitionLimits.MaxRowsPerSection)
                    throw new VenueMapValidationException(
                        $"Khu vực \"{name}\" có quá nhiều hàng (tối đa {MapDefinitionLimits.MaxRowsPerSection}).");
                var seenRowLabels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var r in rows)
                {
                    if (string.IsNullOrWhiteSpace(r.RowLabel))
                        throw new VenueMapValidationException($"Khu vực \"{name}\" có hàng thiếu nhãn (row label).");
                    if (r.RowLabel!.Trim().Length > 50)
                        throw new VenueMapValidationException($"Nhãn hàng trong \"{name}\" tối đa 50 ký tự.");
                    if (!seenRowLabels.Add(r.RowLabel.Trim()))
                        throw new VenueMapValidationException($"Nhãn hàng bị trùng trong \"{name}\".");
                    if (r.Id == Guid.Empty)
                        throw new VenueMapValidationException($"ID hàng trong \"{name}\" không được rỗng.");
                    if (r.Id is { } rowId && !seenRowIds.Add(rowId))
                        throw new VenueMapValidationException($"ID hàng bị trùng: \"{rowId}\".");
                    if (r.SeatCount < 0 || r.SeatCount > MapDefinitionLimits.MaxSeatsPerRow)
                        throw new VenueMapValidationException(
                            $"Hàng \"{r.RowLabel}\" trong \"{name}\" cần số ghế hợp lệ (0..{MapDefinitionLimits.MaxSeatsPerRow}).");

                    // Layout chi tiết: giới hạn số lượng + trùng số ghế + tọa độ hợp lệ
                    if (r.Seats is { } seats)
                    {
                        if (seats.Count > MapDefinitionLimits.MaxSeatsPerRow)
                            throw new VenueMapValidationException(
                                $"Hàng \"{r.RowLabel}\" trong \"{name}\" có quá nhiều ghế chi tiết (tối đa {MapDefinitionLimits.MaxSeatsPerRow}).");
                        var seenNumbers = new HashSet<string>(StringComparer.Ordinal);
                        foreach (var seatReq in seats)
                        {
                            var number = seatReq.SeatNumber?.Trim() ?? string.Empty;
                            if (number.Length == 0 || number.Length > 50)
                                throw new VenueMapValidationException(
                                    $"Hàng \"{r.RowLabel}\" trong \"{name}\" có số ghế không hợp lệ.");
                            if (!seenNumbers.Add(number))
                                throw new VenueMapValidationException(
                                    $"Hàng \"{r.RowLabel}\" trong \"{name}\" bị trùng số ghế \"{number}\".");
                            if (seatReq.IsActive && (seatReq.PositionX is null || seatReq.PositionY is null))
                                throw new VenueMapValidationException(
                                    $"Ghế \"{number}\" ở hàng \"{r.RowLabel}\" ({name}) đang bật nhưng chưa có tọa độ.");
                            if (seatReq.PositionX is { } x && Math.Abs(x) > 100_000m ||
                                seatReq.PositionY is { } y && Math.Abs(y) > 100_000m)
                                throw new VenueMapValidationException(
                                    $"Ghế \"{number}\" ở hàng \"{r.RowLabel}\" ({name}) có tọa độ không hợp lệ.");
                        }
                    }
                }
            }
        }
    }

    public async Task<MapVersionView> CreateMapVersionAsync(
        Guid venueId,
        Guid actorId,
        Guid resourceId,
        Guid organizationId = default,
        long? expectedVersion = null,
        CancellationToken ct = default,
        SaveVenueMapRequest? snapshot = null,
        Guid? sourceEventId = null)
    {
        if (organizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");
        if (resourceId == Guid.Empty)
            throw new VenueMapValidationException("resourceId là bắt buộc để đảm bảo idempotency.");
        if (expectedVersion is < 0)
            throw new VenueMapValidationException("expectedVersion không hợp lệ.");
        await EnsureVenueScopeAsync(venueId, actorId, organizationId, ct);
        // Snapshot creation is read-only: a new draft event may publish
        // against an already-used venue. Map edits remain blocked by
        // EnsureWriteScopeAsync; existing versions stay immutable.

        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct)
            : null;

        // Resolve a replay before reading the current map. A successful first
        // request must remain idempotent even if the live map changed later.
        var existingVersion = await db.MapVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == resourceId, ct);
        if (existingVersion is not null)
        {
            if (existingVersion.CatalogVenueId != venueId)
                throw new ConflictException(BusinessErrorCodes.Conflict, "resourceId đã được dùng cho venue khác.");
            EnsureSnapshotRevision(existingVersion, expectedVersion);
            if (transaction is not null) await transaction.CommitAsync(ct);
            await MarkMapImagePublicAsync(existingVersion.Id, existingVersion.SnapshotJson, venueId, actorId, organizationId, ct);
            return new MapVersionView(existingVersion.Id, venueId, existingVersion.VersionNumber,
                existingVersion.SchemaVersion, existingVersion.CreatedAt);
        }

        var liveMap = await GetVenueMapCoreAsync(venueId, ct);
        VenueMapDto map;
        if (snapshot is null)
        {
            map = liveMap
                ?? throw new NotFoundException(BusinessErrorCodes.NotFound, "Venue map not found.");
            if (expectedVersion is { } expected && map.Version != expected)
            {
                throw new ConflictException(
                    BusinessErrorCodes.MapVersionConflict,
                    "Bản đồ đã thay đổi trên server; hãy tải lại bản nháp trước khi tạo map version.");
            }
        }
        else
        {
            Validate(snapshot);
            var currentVersion = liveMap?.Version ?? 0;
            if (sourceEventId is null && expectedVersion is { } expected && currentVersion != expected)
            {
                throw new ConflictException(
                    BusinessErrorCodes.MapVersionConflict,
                    "Bản đồ đã thay đổi trên server; hãy tải lại bản nháp trước khi tạo map version.");
            }
            var sourceVersion = currentVersion;
            await ValidateAndAttachSnapshotImageAsync(snapshot, venueId, actorId, organizationId, ct);
            map = BuildSnapshotMap(venueId, snapshot, sourceVersion, liveMap);
        }

        var number = (await db.MapVersions.Where(v => v.CatalogVenueId == venueId)
            .Select(v => (int?)v.VersionNumber).MaxAsync(ct) ?? 0) + 1;
        var snapshotJson = JsonSerializer.Serialize(map, JsonOptions);
        ValidateSnapshotSize(snapshotJson);
        var version = MapVersion.Create(resourceId, venueId, number, 1, snapshotJson, DateTime.UtcNow, sourceEventId);
        db.MapVersions.Add(version);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            if (transaction is not null) await transaction.RollbackAsync(ct);
            var raced = await db.MapVersions.AsNoTracking()
                .SingleOrDefaultAsync(v => v.Id == resourceId && v.CatalogVenueId == venueId, ct);
            if (raced is not null)
            {
                EnsureSnapshotRevision(raced, expectedVersion);
                await MarkMapImagePublicAsync(raced.Id, raced.SnapshotJson, venueId, actorId, organizationId, ct);
                return new MapVersionView(raced.Id, venueId, raced.VersionNumber, raced.SchemaVersion, raced.CreatedAt);
            }
            throw new ConflictException(BusinessErrorCodes.Conflict,
                "Không thể tạo map version đồng thời; vui lòng thử lại.");
        }
        if (transaction is not null) await transaction.CommitAsync(ct);
        await MarkMapImagePublicAsync(version.Id, snapshotJson, venueId, actorId, organizationId, ct);
        return new MapVersionView(version.Id, venueId, number, version.SchemaVersion, version.CreatedAt);
    }

    private async Task ValidateAndAttachSnapshotImageAsync(
        SaveVenueMapRequest request,
        Guid venueId,
        Guid actorId,
        Guid organizationId,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.MapImageUrl)) return;
        if (!TryParseMapImageUrl(request.MapImageUrl, out var mediaId)
            || !await media.ExistsImageAsync(mediaId, "MapDefinition", actorId, organizationId, venueId, ct))
        {
            throw new VenueMapValidationException("Ảnh nền không tồn tại, chưa sẵn sàng hoặc không thuộc venue.");
        }
        await media.AttachOwnerAsync(mediaId, "MapDefinition", venueId, actorId, organizationId, ct);
    }

    private static VenueMapDto BuildSnapshotMap(
        Guid venueId,
        SaveVenueMapRequest request,
        long sourceVersion,
        VenueMapDto? liveMap)
    {
        var sections = request.Sections.Select(section =>
        {
            var sectionId = section.Id ?? Guid.NewGuid();
            var sourceSection = liveMap?.Sections.FirstOrDefault(candidate => candidate.Id == sectionId)
                ?? liveMap?.Sections.FirstOrDefault(candidate =>
                    string.Equals(candidate.Name, section.Name.Trim(), StringComparison.OrdinalIgnoreCase));
            IReadOnlyList<MapRowDto> rows = section.Type == (int)SectionType.Ga
                ? Array.Empty<MapRowDto>()
                : (section.Rows ?? []).Select((row, rowIndex) =>
                {
                    var rowId = row.Id ?? Guid.NewGuid();
                    var sourceRow = sourceSection?.Rows.FirstOrDefault(candidate => candidate.Id == rowId)
                        ?? sourceSection?.Rows.FirstOrDefault(candidate =>
                            string.Equals(candidate.RowLabel, row.RowLabel.Trim(), StringComparison.OrdinalIgnoreCase));
                    IReadOnlyList<MapSeatDto> seats;
                    var generated = row.Seats is null;
                    if (row.Seats is { } detailed)
                    {
                        seats = detailed.Select(seat =>
                        {
                            var sourceSeat = sourceRow?.Seats.FirstOrDefault(candidate =>
                                string.Equals(candidate.SeatNumber, seat.SeatNumber.Trim(), StringComparison.Ordinal));
                            return new MapSeatDto(
                                seat.Id ?? sourceSeat?.Id ?? Guid.NewGuid(),
                                seat.SeatNumber.Trim(),
                                ClampCoordinate(seat.PositionX),
                                ClampCoordinate(seat.PositionY),
                                seat.IsActive);
                        }).ToList();
                    }
                    else
                    {
                        var count = Math.Clamp(row.SeatCount, 0, MapDefinitionLimits.MaxSeatsPerRow);
                        var sourceByNumber = sourceRow?.Seats.ToDictionary(seat => seat.SeatNumber, StringComparer.Ordinal)
                            ?? new Dictionary<string, MapSeatDto>(StringComparer.Ordinal);
                        seats = Enumerable.Range(1, count).Select(index =>
                        {
                            var seatNumber = FormatSeatNumber(index);
                            var id = row.SeatIds is { } requestedIds && index <= requestedIds.Count
                                ? requestedIds[index - 1]
                                : sourceByNumber.TryGetValue(seatNumber, out var sourceSeat)
                                    ? sourceSeat.Id
                                    : Guid.NewGuid();
                            sourceByNumber.TryGetValue(seatNumber, out var existingSeat);
                            return new MapSeatDto(id, seatNumber,
                                existingSeat?.PositionX, existingSeat?.PositionY, true);
                        }).ToList();
                    }
                    var activeCount = seats.Count(seat => seat.IsActive);
                    return new MapRowDto(rowId, row.RowLabel.Trim(), row.DisplayOrder, activeCount, seats, generated);
                }).ToList();

            var sectionSeatCount = rows.Sum(row => row.SeatCount);
            return new MapSectionDto(
                sectionId,
                section.Name.Trim(),
                section.Type,
                section.Points,
                NormalizeColor(section.Color),
                section.Type == (int)SectionType.Ga ? section.GaCapacity : null,
                sectionSeatCount,
                rows);
        }).ToList();

        var map = new VenueMapDto(
            venueId,
            string.IsNullOrWhiteSpace(request.MapImageUrl) ? null : request.MapImageUrl.Trim(),
            NormalizeRotation(request.MapImageRotation),
            null,
            sourceVersion,
            sections);
        if (sections.SelectMany(section => section.Rows)
            .Select(row => row.Id).Distinct().Count() != sections.SelectMany(section => section.Rows).Count())
        {
            throw new VenueMapValidationException("Một mã hàng đang được dùng nhiều lần trong snapshot.");
        }
        if (sections.SelectMany(section => section.Rows).SelectMany(row => row.Seats)
            .Select(seat => seat.Id).Distinct().Count() != sections.SelectMany(section => section.Rows)
            .SelectMany(row => row.Seats).Count())
        {
            throw new VenueMapValidationException("Một mã ghế đang được dùng nhiều lần trong snapshot.");
        }
        if (sections.Any(section => map.GetSectionLayout(section.Id) is null))
            throw new VenueMapValidationException("Snapshot có sức chứa hoặc danh sách ghế không hợp lệ.");
        return map;
    }

    public static void ValidateSnapshotSize(string snapshotJson)
    {
        if (Encoding.UTF8.GetByteCount(snapshotJson) > MapDefinitionLimits.MaxSnapshotBytes)
            throw new VenueMapValidationException(
                $"Map snapshot vượt giới hạn {MapDefinitionLimits.MaxSnapshotBytes / (1024 * 1024)} MB.");
    }

    // Called after the snapshot is durable; replaying the same resourceId repairs a transient Media failure.
    // ponytail: cross-DB repair relies on that replay; add an outbox repair only if this becomes an operational failure.
    private async Task MarkMapImagePublicAsync(
        Guid versionId,
        string snapshotJson,
        Guid venueId,
        Guid actorId,
        Guid organizationId,
        CancellationToken ct)
    {
        VenueMapDto? map;
        try
        {
            map = JsonSerializer.Deserialize<VenueMapDto>(snapshotJson, JsonOptions);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or FormatException or OverflowException)
        {
            return;
        }
        if (map is not null && TryParseMapImageUrl(map.MapImageUrl, out var mediaId))
        {
            await media.MarkPublicMapImageAsync(
                mediaId, versionId, venueId, actorId, organizationId, ct);
        }
    }

    private static void EnsureSnapshotRevision(MapVersion version, long? expectedVersion)
    {
        if (expectedVersion is { } expected
            && ReadSnapshotLiveVersion(version.SnapshotJson) != expected)
        {
            throw new ConflictException(
                BusinessErrorCodes.MapVersionConflict,
                "Bản snapshot đã tạo từ revision khác; hãy tải lại bản nháp trước khi thử lại.");
        }
    }

    private static long? ReadSnapshotLiveVersion(string snapshotJson)
    {
        if (Encoding.UTF8.GetByteCount(snapshotJson) > MapDefinitionLimits.MaxSnapshotBytes)
            return null;
        try
        {
            return JsonSerializer.Deserialize<VenueMapDto>(snapshotJson, JsonOptions)?.Version;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or FormatException or OverflowException)
        {
            return null;
        }
    }

    private static int RequestedCapacity(SectionRequest section)
        => section.Type == (int)SectionType.Ga
            ? section.GaCapacity ?? 0
            : (section.Rows ?? []).Sum(row => row.Seats is { } seats
                ? seats.Count(seat => seat.IsActive)
                : row.SeatCount);

    private static void ValidatePoints(string name, double[]? points)
    {
        if (points is null || points.Length == 0)
            return; // polygon optional (GA zone có thể chỉ là metadata)

        if (points.Length % 2 != 0 || points.Length < 6)
            throw new VenueMapValidationException(
                $"Polygon của \"{name}\" phải có ít nhất 3 đỉnh (mảng [x1,y1,x2,y2,...]).");
        if (points.Length / 2 > MapDefinitionLimits.MaxPolygonVertices)
            throw new VenueMapValidationException(
                $"Polygon của \"{name}\" vượt giới hạn {MapDefinitionLimits.MaxPolygonVertices} đỉnh.");

        for (var i = 0; i < points.Length; i++)
        {
            if (!double.IsFinite(points[i]) || Math.Abs(points[i]) > 100_000)
                throw new VenueMapValidationException($"Tọa độ polygon của \"{name}\" không hợp lệ.");
        }
    }

    private static string? SerializePoints(double[]? points)
        => points is null || points.Length == 0 ? null : JsonSerializer.Serialize(points, JsonOptions);

    private static double[]? DeserializePoints(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<double[]>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? NormalizeColor(string? color)
    {
        var trimmed = color?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed)) return null;
        return trimmed.Length <= 32 ? trimmed : trimmed[..32];
    }

    /// <summary>Chuẩn hoá góc xoay về {0, 90, 180, 270}: đưa về [0;360) rồi làm tròn bội số 90.</summary>
    private static int NormalizeRotation(int? degrees)
    {
        if (degrees is null) return 0;
        var normalized = ((degrees.Value % 360) + 360) % 360;
        var steps = (int)Math.Round(normalized / 90.0, MidpointRounding.AwayFromZero);
        return (steps % 4) * 90;
    }

    private static bool TryParseMapImageUrl(string? value, out Guid mediaId)
    {
        mediaId = Guid.Empty;
        var path = value?.Trim();
        const string prefix = "/api/media/";
        const string suffix = "/download";
        if (string.IsNullOrEmpty(path)
            || !path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            || !path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var idText = path[prefix.Length..^suffix.Length];
        return idText.Length > 0
            && !idText.Contains('/')
            && Guid.TryParse(idText, out mediaId)
            && mediaId != Guid.Empty;
    }

    private static string FormatSeatNumber(int oneBased) => oneBased.ToString();

    /// <summary>"A12" → (12, "A") để sort ghế đúng thứ tự tự nhiên.</summary>
    private static (int Number, string Prefix) NaturalKey(string seatNumber)
    {
        var digits = new string(seatNumber.TakeWhile(char.IsDigit).ToArray());
        return int.TryParse(digits, out var n) ? (n, seatNumber[digits.Length..]) : (int.MaxValue, seatNumber);
    }
}

public sealed record MapVersionView(Guid VersionId, Guid VenueId, int VersionNumber, int SchemaVersion, DateTime CreatedAt);

/// <summary>Lỗi validate payload sơ đồ — controller map thành 422.</summary>
public sealed class VenueMapValidationException(string message) : Exception(message);
