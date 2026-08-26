using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Ticketing.MapDefinition.Api;
using Ticketing.MapDefinition.Domain;
using Ticketing.MapDefinition.Infrastructure.Persistence;
using Ticketing.MapDefinition.Application.Abstractions;
using System.Linq;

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
public sealed class VenueMapService(
    MapDefinitionDbContext db,
    IInventoryLookupPort inventoryLookupPort)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly IInventoryLookupPort _inventoryLookupPort = inventoryLookupPort;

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
            .Select(i => new { i.MapImageUrl, i.Rotation, i.Version })
            .FirstOrDefaultAsync(ct);

        var imageUrl = image?.MapImageUrl;
        var rotation = image?.Rotation ?? 0;
        var version = image?.Version;

        var sectionIds = await db.Sections
            .AsNoTracking()
            .Where(s => s.CatalogVenueId == venueId)
            .Select(s => s.Id)
            .ToListAsync(ct);

        if (sectionIds.Count == 0 && imageUrl is null)
            return null;

        var sections = await LoadSectionsAsync(sectionIds, ct);
        return new VenueMapDto(venueId, imageUrl, rotation, version, null, sections);
    }

    public async Task<SaveVenueMapResult> SaveVenueMapAsync(
        Guid venueId, SaveVenueMapRequest request, CancellationToken ct = default)
    {
        Validate(request);

        // ===== Concurrency Control =====
        var expectedVersion = request.MapImageVersion?.Trim();
        if (!string.IsNullOrWhiteSpace(expectedVersion))
        {
            var current = await db.VenueMapImages
                .Where(i => i.CatalogVenueId == venueId)
                .OrderByDescending(i => i.CreatedAt)
                .Select(i => i.Version)
                .FirstOrDefaultAsync(ct);
            
            if (current is not null && current != expectedVersion)
            {
                throw new VenueMapVersionConflictException(
                    "Phiên bản sơ đồ đã thay đổi. Vui lòng tải lại sơ đồ mới nhất trước khi lưu."
                );
            }
        }

        var requestSections = request.Sections ?? [];

        // ===== 1. Ảnh nền (VenueMapImage) — gồm cả góc xoay =====
        // MapImageRotation == null nghĩa là "không đổi" (client cũ/import JSON).
        // Luôn get-or-create row ảnh nền để version tồn tại cho mọi map (kể cả
        // map chỉ có sections, không có ảnh) — nền tảng cho optimistic concurrency.
        var hasRotation = request.MapImageRotation.HasValue;
        var rotation = NormalizeRotation(request.MapImageRotation);
        var imageVersion = Guid.NewGuid().ToString(); // New version for new or updated image

        var imageRow = await db.VenueMapImages
            .Where(i => i.CatalogVenueId == venueId)
            .OrderByDescending(i => i.CreatedAt)
            .FirstOrDefaultAsync(ct);

        if (imageRow is null)
        {
            imageRow = new VenueMapImage
            {
                Id = Guid.NewGuid(),
                CatalogVenueId = venueId,
                MapImageUrl = request.MapImageUrl?.Trim() ?? string.Empty,
                Rotation = rotation,
                Version = imageVersion,
                CreatedAt = DateTime.UtcNow,
            };
            db.VenueMapImages.Add(imageRow);
        }
        else
        {
            var urlChanged = !string.IsNullOrWhiteSpace(request.MapImageUrl)
                && !string.Equals(imageRow.MapImageUrl, request.MapImageUrl.Trim(), StringComparison.Ordinal);
            var rotationChanged = hasRotation && imageRow.Rotation != rotation;
            var anyChange = urlChanged || rotationChanged;

            if (anyChange)
            {
                if (urlChanged) imageRow.MapImageUrl = request.MapImageUrl!.Trim();
                if (rotationChanged) imageRow.Rotation = rotation;
                imageRow.Version = imageVersion;
                imageRow.CreatedAt = DateTime.UtcNow;
            }
            else if (requestSections.Count > 0)
            {
                // Sections thay đổi nhưng ảnh không đổi — vẫn bump version để
                // concurrency guard có hiệu lực trên mọi thay đổi cấu trúc map.
                imageRow.Version = imageVersion;
                imageRow.CreatedAt = DateTime.UtcNow;
            }
        }

        // ===== 2. Sections hiện có =====
        var existingSections = await db.Sections
            .Where(s => s.CatalogVenueId == venueId)
            .Include(s => s.Rows)
            .ThenInclude(r => r.Seats)
            .ToListAsync(ct);

        // Xóa section không còn trong payload
        var keepIds = requestSections.Where(s => s.Id.HasValue).Select(s => s.Id!.Value).ToHashSet();
        foreach (var stale in existingSections.Where(s => !keepIds.Contains(s.Id)).ToList())
        {
            await RemoveSectionAsync(stale, ct);
            // Phải gỡ khỏi danh sách đang track — nếu không, upsert theo tên (payload
            // không có id) sẽ match nhầm vào entity đã bị đánh dấu Deleted và không
            // tái tạo lại section (replace-all no-id sau lần lưu đầu mất hết section).
            existingSections.Remove(stale);
        }

        // ===== 3. Upsert từng section =====
        foreach (var req in requestSections)
        {
            // Client gửi id → chỉ match theo id (id lạ = tạo section mới, không
            // hijack section khác); không có id (vd import JSON) → match theo tên.
            var existing = req.Id.HasValue
                ? existingSections.FirstOrDefault(s => s.Id == req.Id!.Value)
                : existingSections.FirstOrDefault(s =>
                    string.Equals(s.Name, req.Name?.Trim() ?? string.Empty, StringComparison.OrdinalIgnoreCase));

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
                await ApplyRowsAsync(section, req.Rows, ct);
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
                await ApplyRowsAsync(existing, req.Rows, ct);
            }
        }

        await db.SaveChangesAsync(ct);

        // Trả về DTO với id mới nhất + version mới (client lưu lại cho lần save kế)
        var resultSections = await LoadSectionsAsync(
            existingSections.Select(s => s.Id).ToList(), ct);
        var savedVersion = await db.VenueMapImages
            .AsNoTracking()
            .Where(i => i.CatalogVenueId == venueId)
            .OrderByDescending(i => i.CreatedAt)
            .Select(i => i.Version)
            .FirstOrDefaultAsync(ct);
        return new SaveVenueMapResult(venueId, savedVersion, resultSections);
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

    // ===== GUARD BEFORE DELETING SECTIONS/ROWS =====
    /// <summary>
    /// Kiểm tra các ghế dự kiến bị xóa/tắt có đang bị Inventory (đơn hàng/giữ chỗ)
    /// tham chiếu hay không. Có → chặn toàn bộ save với danh sách seatNumber cụ thể.
    /// </summary>
    private async Task GuardReservedSeatsAsync(
        IReadOnlyCollection<SeatDefinition> seatsToCheck,
        CancellationToken ct)
    {
        if (seatsToCheck.Count == 0) return;

        var reserved = await _inventoryLookupPort
            .GetSeatIdsWithActiveHoldsOrOrdersAsync(seatsToCheck.Select(s => s.Id), ct);

        if (reserved.Count > 0)
        {
            var numbers = seatsToCheck
                .Where(s => reserved.Contains(s.Id))
                .Select(s => s.SeatNumber)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToList();
            throw new VenueMapValidationException(
                $"Không thể xóa/tắt {reserved.Count} ghế đang có đơn hàng/giữ chỗ hoạt động: " +
                string.Join(", ", numbers) +
                ". Vui lòng hủy giao dịch liên quan trước khi lưu sơ đồ.");
        }
    }

    /// <summary>Gom toàn bộ ghế dự kiến bị xóa của section (kể cả ghế trong rows sắp xóa).</summary>
    private async Task GuardSectionDeletionAsync(Section section, CancellationToken ct)
    {
        var seats = section.Rows.SelectMany(r => r.Seats).ToList();
        await GuardReservedSeatsAsync(seats, ct);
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
    private async Task ApplyRowsAsync(Section section, IReadOnlyList<RowRequest>? rowRequests, CancellationToken ct)
    {
        var requests = rowRequests ?? [];
        if (section.Type == SectionType.Ga || requests.Count == 0)
        {
            // GA không dùng rows/seats — dọn sạch để capacity chỉ đọc từ GaCapacity.
            foreach (var row in section.Rows.ToList())
            {
                await RemoveRowAsync(row, ct);
            }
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
                await SyncSeatsDetailedAsync(row, req.Seats, ct);
            }
            else
            {
                await SyncSeatsAsync(row, Math.Clamp(req.SeatCount, 0, MaxSeatsPerRow), ct);
            }
        }

        // Rows không còn trong payload → xóa
        var keepLabels = requests.Select(r => r.RowLabel!.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var stale in section.Rows.Where(r => !keepLabels.Contains(r.RowLabel)).ToList())
        {
            await RemoveRowAsync(stale, ct);
            section.Rows.Remove(stale);
        }
    }

    private async Task SyncSeatsAsync(Row row, int targetCount, CancellationToken ct)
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
            // Các ghế bị cắt giảm do giảm seatCount — cần guard trước khi xóa
            var extras = existing.Skip(targetCount).ToList();
            await GuardReservedSeatsAsync(extras, ct);
            foreach (var extra in extras)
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
    private async Task SyncSeatsDetailedAsync(Row row, IReadOnlyList<SeatRequest> requests, CancellationToken ct)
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

        // ===== GUARD BEFORE REMOVING SEATS =====
        // Ghế không còn trong payload (bị xóa hẳn) hoặc đang bật → tắt (IsActive
        // true → false) đều có thể ảnh hưởng Inventory — chặn nếu có giao dịch.
        var seatsToDelete = row.Seats
            .Where(s => !seenNumbers.Contains(s.SeatNumber))
            .ToList();
        await GuardReservedSeatsAsync(seatsToDelete, ct);

        // Ghế đang bật bị chuyển thành tắt cũng cần guard (đổi trạng thái bán được)
        var seatsBeingDisabled = row.Seats
            .Where(s => seenNumbers.Contains(s.SeatNumber) && s.IsActive)
            .Join(
                requests.Where(r => !r.IsActive),
                s => s.SeatNumber,
                r => r.SeatNumber.Trim(),
                (s, _) => s)
            .ToList();
        await GuardReservedSeatsAsync(seatsBeingDisabled, ct);

        foreach (var stale in seatsToDelete)
        {
            row.Seats.Remove(stale);
            db.SeatDefinitions.Remove(stale);
        }
    }

    private static decimal? ClampCoordinate(decimal? value)
        => value is null ? null : Math.Clamp(value.Value, -100_000, 100_000);

    private async Task RemoveSectionAsync(Section section, CancellationToken ct)
    {
        // Guard trước khi xóa cả section — nếu có ghế thuộc section đang bị giao dịch giữ, chặn.
        await GuardSectionDeletionAsync(section, ct);

        foreach (var row in section.Rows.ToList())
        {
            await RemoveRowAsync(row, ct);
        }
        db.Sections.Remove(section);
    }

    private async Task RemoveRowAsync(Row row, CancellationToken ct)
    {
        // Guard trước khi xóa row — các ghế trong row có thể đang bị giao dịch tham chiếu.
        await GuardReservedSeatsAsync(row.Seats.ToList(), ct);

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
        foreach (var s in request.Sections)
        {
            var name = s.Name?.Trim();
            if (string.IsNullOrWhiteSpace(name))
                throw new VenueMapValidationException("Mỗi khu vực cần có tên.");
            if (name.Length > 200)
                throw new VenueMapValidationException("Tên khu vực tối đa 200 ký tự.");
            if (!seenNames.Add(name))
                throw new VenueMapValidationException($"Tên khu vực bị trùng: \"{name}\".");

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
                foreach (var r in rows)
                {
                    if (string.IsNullOrWhiteSpace(r.RowLabel))
                        throw new VenueMapValidationException($"Khu vực \"{name}\" có hàng thiếu nhãn (row label).");
                    if (r.RowLabel!.Trim().Length > 50)
                        throw new VenueMapValidationException($"Nhãn hàng trong \"{name}\" tối đa 50 ký tự.");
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

/// <summary>Lỗi validate payload sơ đồ — controller map thành 422.</summary>
public sealed class VenueMapValidationException(string message) : Exception(message);

/// <summary>
/// Lỗi xung đột phiên bản (optimistic concurrency) — controller map thành 409,
/// frontend hiện hộp thoại "tải lại sơ đồ mới nhất".
/// </summary>
public sealed class VenueMapVersionConflictException(string message) : Exception(message);
