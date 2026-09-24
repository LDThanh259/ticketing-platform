using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Ticketing.MapDefinition.Api;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.MapDefinition.Application.Abstractions;
using Ticketing.MapDefinition.Domain;
using Ticketing.MapDefinition.Infrastructure.Persistence;

namespace Ticketing.MapDefinition.Application;

/// <summary>
/// Application service cho view cài đặt sơ đồ (Map Editor):
///   - <see cref="GetVenueMapAsync"/>: đọc map config của venue (ảnh nền + sections + rows)
///     dùng bởi cả organizer editor lẫn customer viewer.
///   - <see cref="SaveVenueMapAsync"/>: lưu replace-all kiểu PoC MapEditor, nhưng giữ
///     STABLE ID: section khớp theo Id (hoặc tên), row khớp theo RowLabel, seat tái sử
///     dụng theo vị trí trong row — vì Catalog TicketType và Inventory đã tham chiếu
///     các id này, không được phát sinh lại tùy tiện.
///
/// Ngữ nghĩa capacity sau khi save (khớp DbSeatMapReader):
///   - Ga     -> GaCapacity
///   - Seated -> số SeatDefinition IsActive thuộc section
/// </summary>
public sealed class VenueMapService(MapDefinitionDbContext db, IMapDefinitionVenueScope? scope = null)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    // Giới hạn hợp lý cho MVP — chống payload lỗi/khổng lồ.
    private const int MaxSections = 100;
    private const int MaxRowsPerSection = 200;
    private const int MaxSeatsPerRow = 200;

    public async Task<VenueMapDto?> GetVenueMapAsync(Guid venueId, CancellationToken ct = default)
    {
        var image = await db.VenueMapImages
            .AsNoTracking()
            .Where(i => i.CatalogVenueId == venueId)
            .OrderByDescending(i => i.CreatedAt)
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
        return new VenueMapDto(venueId, imageUrl, rotation, null, sections);
    }

    public async Task<SaveVenueMapResult> SaveVenueMapAsync(
        Guid venueId, SaveVenueMapRequest request, Guid actorId, Guid organizationId = default, CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");
        await EnsureWriteScopeAsync(venueId, actorId, organizationId, ct);
        Validate(request);

        var requestSections = request.Sections ?? [];

        // ===== 1. Ảnh nền (VenueMapImage) — gồm cả góc xoay =====
        // MapImageRotation == null nghĩa là "không đổi" (client cũ/import JSON).
        var hasRotation = request.MapImageRotation.HasValue;
        var rotation = NormalizeRotation(request.MapImageRotation);
        if (!string.IsNullOrWhiteSpace(request.MapImageUrl))
        {
            var current = await db.VenueMapImages
                .Where(i => i.CatalogVenueId == venueId)
                .OrderByDescending(i => i.CreatedAt)
                .FirstOrDefaultAsync(ct);
            var url = request.MapImageUrl.Trim();

            if (current is null)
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
                var urlChanged = !string.Equals(current.MapImageUrl, url, StringComparison.Ordinal);
                var rotationChanged = hasRotation && current.Rotation != rotation;
                if (urlChanged || rotationChanged)
                {
                    current.MapImageUrl = url;
                    if (hasRotation) current.Rotation = rotation;
                    current.CreatedAt = DateTime.UtcNow;
                }
            }
        }
        else if (request.MapImageRotation.HasValue)
        {
            // Chỉ đổi góc xoay, giữ nguyên ảnh hiện có.
            var current = await db.VenueMapImages
                .Where(i => i.CatalogVenueId == venueId)
                .OrderByDescending(i => i.CreatedAt)
                .FirstOrDefaultAsync(ct);
            if (current is not null && current.Rotation != rotation)
            {
                current.Rotation = rotation;
                current.CreatedAt = DateTime.UtcNow;
            }
        }

        // ===== 2. Sections hiện có =====
        var existingSections = await db.Sections
            .Where(s => s.CatalogVenueId == venueId)
            .Include(s => s.Rows)
            .ThenInclude(r => r.Seats)
            .ToListAsync(ct);

        // Resolve first so import payloads without IDs can retain stable IDs by name.
        var resolvedSections = requestSections.Select(req => new
        {
            Request = req,
            Existing = req.Id.HasValue
                ? existingSections.FirstOrDefault(s => s.Id == req.Id.Value)
                : existingSections.FirstOrDefault(s =>
                    string.Equals(s.Name, req.Name?.Trim() ?? string.Empty, StringComparison.OrdinalIgnoreCase))
        }).ToList();

        // Xóa section không còn trong payload, nhưng không để dangling Catalog references.
        var keepIds = resolvedSections.Where(x => x.Existing is not null).Select(x => x.Existing!.Id).ToHashSet();
        foreach (var stale in existingSections.Where(s => !keepIds.Contains(s.Id)).ToList())
        {
            if (scope is not null && await scope.HasTicketTypeReferenceAsync(stale.Id, ct))
                throw new ConflictException(BusinessErrorCodes.Conflict,
                    $"Không thể xóa section {stale.Id} vì đang được TicketType tham chiếu.");
            RemoveSection(stale);
        }

        // ===== 3. Upsert từng section =====
        foreach (var item in resolvedSections)
        {
            var req = item.Request;
            // Client gửi id → chỉ match theo id (id lạ = tạo section mới, không
            // hijack section khác); không có id (vd import JSON) → match theo tên.
            var existing = item.Existing;

            if (existing is not null && scope is not null)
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
                ApplyRows(section, req.Rows);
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
                ApplyRows(existing, req.Rows);
            }
        }

        await db.SaveChangesAsync(ct);

        // Trả về DTO với id mới nhất
        var resultSections = await LoadSectionsAsync(
            existingSections.Select(s => s.Id).ToList(), ct);
        return new SaveVenueMapResult(venueId, resultSections);
    }

    // Kept for module/unit callers that do not have an identity boundary.
    public Task<SaveVenueMapResult> SaveVenueMapAsync(
        Guid venueId, SaveVenueMapRequest request, CancellationToken ct = default)
        => throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");

    private async Task EnsureWriteScopeAsync(Guid venueId, Guid actorId, Guid organizationId, CancellationToken ct)
    {
        if (scope is null) return;
        var ownerId = await scope.GetVenueOwnerIdAsync(venueId, ct);
        if (ownerId is null)
            throw new NotFoundException(BusinessErrorCodes.VenueNotFound, "Venue not found.");
        var venueOrganizationId = await scope.GetVenueOrganizationIdAsync(venueId, ct);
        if (ownerId != actorId || (organizationId != default && venueOrganizationId != organizationId))
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Venue is outside the actor scope.");
        if (await scope.HasPublishedEventAsync(venueId, ct))
            throw new ConflictException(BusinessErrorCodes.Conflict,
                "Không thể sửa sơ đồ của venue đã có event published; tạo map/version mới theo quy trình versioning.");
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
                            .ToList()))
                    .ToList()))
            .ToList();
    }

    /// <summary>
    /// Đồng bộ rows/seats của section theo payload, tái sử dụng tối đa id cũ:
    /// row match theo RowLabel. Seat có 2 chế độ:
    /// <list type="bullet">
    /// <item><see cref="RowRequest.Seats"/> có mặt → đồng bộ CHI TIẾT theo danh sách:
    /// match số ghế để giữ id, cập nhật vị trí/active, thêm mới, xóa phần thừa —
    /// hỗ trợ tắt ghế và thêm ghế ngoài lưới.</item>
    /// <item>Không có Seats → sinh lưới theo <see cref="RowRequest.SeatCount"/> như cũ.</item>
    /// </list>
    /// </summary>
    private void ApplyRows(Section section, IReadOnlyList<RowRequest>? rowRequests)
    {
        var requests = rowRequests ?? [];
        if (section.Type == SectionType.Ga || requests.Count == 0)
        {
            // GA không dùng rows/seats — dọn sạch để capacity chỉ đọc từ GaCapacity.
            foreach (var row in section.Rows.ToList()) RemoveRow(row);
            section.Rows.Clear();
            return;
        }

        var usedRowIds = new HashSet<Guid>();

        for (var i = 0; i < requests.Count; i++)
        {
            var req = requests[i];
            var label = req.RowLabel!.Trim();

            var row = section.Rows.FirstOrDefault(r =>
                    string.Equals(r.RowLabel, label, StringComparison.OrdinalIgnoreCase)
                    && usedRowIds.Add(r.Id))
                ?? (req.Id.HasValue
                    ? section.Rows.FirstOrDefault(r => r.Id == req.Id!.Value && usedRowIds.Add(r.Id))
                    : null);

            if (row is null)
            {
                row = new Row { Id = Guid.NewGuid(), SectionId = section.Id };
                section.Rows.Add(row);
            }
            _ = usedRowIds.Add(row.Id);

            row.RowLabel = label;
            row.DisplayOrder = req.DisplayOrder;

            if (req.Seats is not null)
            {
                // Chế độ layout chi tiết (kể cả danh sách rỗng = xóa hết ghế của hàng)
                SyncSeatsDetailed(row, req.Seats);
            }
            else
            {
                SyncSeats(row, Math.Clamp(req.SeatCount, 0, MaxSeatsPerRow));
            }
        }

        // Rows không còn trong payload → xóa
        var keepLabels = requests.Select(r => r.RowLabel!.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var stale in section.Rows.Where(r => !keepLabels.Contains(r.RowLabel)).ToList())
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

        // Reuse id theo index
        for (var i = 0; i < Math.Min(existing.Count, targetCount); i++)
        {
            existing[i].IsActive = true;
            existing[i].SeatNumber = FormatSeatNumber(i + 1);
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

        if (request.Sections.Count > MaxSections)
            throw new VenueMapValidationException($"Số section vượt giới hạn {MaxSections}.");

        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenSectionIds = new HashSet<Guid>();
        foreach (var s in request.Sections)
        {
            var name = s.Name?.Trim();
            if (string.IsNullOrWhiteSpace(name))
                throw new VenueMapValidationException("Mỗi khu vực cần có tên.");
            if (name.Length > 200)
                throw new VenueMapValidationException("Tên khu vực tối đa 200 ký tự.");
            if (!seenNames.Add(name))
                throw new VenueMapValidationException($"Tên khu vực bị trùng: \"{name}\".");
            if (s.Id is { } sectionId && !seenSectionIds.Add(sectionId))
                throw new VenueMapValidationException($"ID khu vực bị trùng: \"{sectionId}\".");

            if (s.Type is not ((int)SectionType.Ga) and not ((int)SectionType.Seated))
                throw new VenueMapValidationException($"Loại khu vực không hợp lệ cho \"{name}\".");

            ValidatePoints(name, s.Points);

            if (s.Type == (int)SectionType.Ga)
            {
                if (s.GaCapacity is null || s.GaCapacity < 0 || s.GaCapacity > 100_000)
                    throw new VenueMapValidationException(
                        $"Khu vực \"{name}\" loại GA cần sức chứa hợp lệ (0..100000).");
            }
            else
            {
                var rows = s.Rows ?? [];
                if (rows.Count > MaxRowsPerSection)
                    throw new VenueMapValidationException(
                        $"Khu vực \"{name}\" có quá nhiều hàng (tối đa {MaxRowsPerSection}).");
                var seenRowLabels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var seenRowIds = new HashSet<Guid>();
                foreach (var r in rows)
                {
                    if (string.IsNullOrWhiteSpace(r.RowLabel))
                        throw new VenueMapValidationException($"Khu vực \"{name}\" có hàng thiếu nhãn (row label).");
                    if (r.RowLabel!.Trim().Length > 50)
                        throw new VenueMapValidationException($"Nhãn hàng trong \"{name}\" tối đa 50 ký tự.");
                    if (!seenRowLabels.Add(r.RowLabel.Trim()))
                        throw new VenueMapValidationException($"Nhãn hàng bị trùng trong \"{name}\".");
                    if (r.Id is { } rowId && !seenRowIds.Add(rowId))
                        throw new VenueMapValidationException($"ID hàng bị trùng trong \"{name}\".");
                    if (r.SeatCount < 0 || r.SeatCount > MaxSeatsPerRow)
                        throw new VenueMapValidationException(
                            $"Hàng \"{r.RowLabel}\" trong \"{name}\" cần số ghế hợp lệ (0..{MaxSeatsPerRow}).");

                    // Layout chi tiết: giới hạn số lượng + trùng số ghế + tọa độ hợp lệ
                    if (r.Seats is { } seats)
                    {
                        if (seats.Count > MaxSeatsPerRow)
                            throw new VenueMapValidationException(
                                $"Hàng \"{r.RowLabel}\" trong \"{name}\" có quá nhiều ghế chi tiết (tối đa {MaxSeatsPerRow}).");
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

    public async Task<MapVersionView> CreateMapVersionAsync(Guid venueId, Guid actorId, Guid resourceId, Guid organizationId = default, CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");
        if (resourceId == Guid.Empty)
            throw new VenueMapValidationException("resourceId là bắt buộc để đảm bảo idempotency.");
        if (scope is not null)
        {
            var ownerId = await scope.GetVenueOwnerIdAsync(venueId, ct);
            if (ownerId is null) throw new NotFoundException(BusinessErrorCodes.VenueNotFound, "Venue not found.");
            var venueOrganizationId = await scope.GetVenueOrganizationIdAsync(venueId, ct);
            if (ownerId != actorId || (organizationId != default && venueOrganizationId != organizationId)) throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Venue is outside the actor scope.");
            // Snapshot creation is read-only: a new draft event may publish
            // against an already-used venue. Map edits remain blocked by
            // EnsureWriteScopeAsync; existing versions stay immutable.
        }

        // Resolve a replay before reading the current map. A successful first
        // request must remain idempotent even if the live map changed later.
        var existingVersion = await db.MapVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == resourceId, ct);
        if (existingVersion is not null)
        {
            if (existingVersion.CatalogVenueId != venueId)
                throw new ConflictException(BusinessErrorCodes.Conflict, "resourceId đã được dùng cho venue khác.");
            return new MapVersionView(existingVersion.Id, venueId, existingVersion.VersionNumber,
                existingVersion.SchemaVersion, existingVersion.CreatedAt);
        }

        var map = await GetVenueMapAsync(venueId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.NotFound, "Venue map not found.");
        var number = (await db.MapVersions.Where(v => v.CatalogVenueId == venueId)
            .Select(v => (int?)v.VersionNumber).MaxAsync(ct) ?? 0) + 1;
        var version = new MapVersion
        {
            Id = resourceId, CatalogVenueId = venueId, VersionNumber = number,
            SchemaVersion = 1, SnapshotJson = JsonSerializer.Serialize(map, JsonOptions), CreatedAt = DateTime.UtcNow
        };
        db.MapVersions.Add(version);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            var raced = await db.MapVersions.AsNoTracking()
                .SingleOrDefaultAsync(v => v.Id == resourceId && v.CatalogVenueId == venueId, ct);
            if (raced is not null)
                return new MapVersionView(raced.Id, venueId, raced.VersionNumber, raced.SchemaVersion, raced.CreatedAt);
            throw new ConflictException(BusinessErrorCodes.Conflict,
                "Không thể tạo map version đồng thời; vui lòng thử lại.");
        }
        return new MapVersionView(version.Id, venueId, number, version.SchemaVersion, version.CreatedAt);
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
