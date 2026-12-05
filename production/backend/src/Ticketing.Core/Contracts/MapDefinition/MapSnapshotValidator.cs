using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;

namespace Ticketing.Core.Contracts.MapDefinition;

/// <summary>
/// Xác thực toàn vẹn cho sơ đồ chỗ ngồi (VenueMapDto) trước khi lưu snapshot hoặc gắn vào suất diễn.
/// Đảm bảo tính nhất quán giữa frontend editor, snapshot creator và DbMapVersionReader.
/// </summary>
public static class MapSnapshotValidator
{
    public const int MaxTotalSections = 100;
    public const int MaxPolygonVertices = 2_000;
    public const int MaxRowsPerSection = 200;
    public const int MaxTotalRows = 2_000;
    public const int MaxSeatsPerRow = 200;
    public const int MaxTotalSeats = 50_000;

    public static void Validate(VenueMapDto map, Guid? expectedVenueId = null)
    {
        if (map is null)
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Sơ đồ chỗ ngồi không được để trống.");

        if (expectedVenueId.HasValue && expectedVenueId.Value != Guid.Empty && map.VenueId != expectedVenueId.Value)
        {
            throw new ValidationException(
                BusinessErrorCodes.ValidationError,
                $"Địa điểm của sơ đồ ({map.VenueId}) không khớp với địa điểm của sự kiện ({expectedVenueId.Value}).");
        }

        if (map.Sections is null || map.Sections.Count == 0)
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Sơ đồ phải có ít nhất một khu vực.");

        if (map.Sections.Count > MaxTotalSections)
            throw new ValidationException(BusinessErrorCodes.ValidationError, $"Số khu vực vượt giới hạn tối đa {MaxTotalSections}.");

        if (map.MapImageRotation is not (0 or 90 or 180 or 270)
            || map.MapImageUrl is { Length: > 1000 })
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Ảnh sơ đồ hoặc góc xoay không hợp lệ.");
        if (System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(map).Length > 10 * 1024 * 1024)
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Sơ đồ vượt giới hạn 10 MB.");

        var sectionIds = new HashSet<Guid>();
        var sectionNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rowIds = new HashSet<Guid>();
        var seatIds = new HashSet<Guid>();
        long totalRows = 0;
        long totalSeats = 0;

        foreach (var section in map.Sections)
        {
            if (section is null || section.Id == Guid.Empty || !sectionIds.Add(section.Id))
                throw new ValidationException(BusinessErrorCodes.ValidationError, "Khu vực sơ đồ có ID không hợp lệ hoặc bị trùng lặp.");

            var sectionName = section.Name?.Trim() ?? string.Empty;
            if (sectionName.Length == 0 || sectionName.Length > 200 || !sectionNames.Add(sectionName))
                throw new ValidationException(BusinessErrorCodes.ValidationError, $"Tên khu vực \"{section.Name}\" không hợp lệ hoặc bị trùng lặp.");

            if (section.Type != (int)MapSectionType.Ga && section.Type != (int)MapSectionType.Seated)
                throw new ValidationException(BusinessErrorCodes.ValidationError, $"Loại khu vực của \"{sectionName}\" không hợp lệ ({section.Type}).");

            if (section.Points is { } points)
            {
                if (points.Length % 2 != 0 || points.Length < 6 || points.Length / 2 > MaxPolygonVertices || points.Any(p => !double.IsFinite(p) || Math.Abs(p) > 100_000))
                    throw new ValidationException(BusinessErrorCodes.ValidationError, $"Tọa độ đa giác của khu vực \"{sectionName}\" không hợp lệ.");
            }

            if (section.Rows is null)
                throw new ValidationException(BusinessErrorCodes.ValidationError, $"Danh sách hàng ghế của khu vực \"{sectionName}\" không được null.");

            if (section.Type == (int)MapSectionType.Ga)
            {
                if (section.GaCapacity is not >= 0 and <= 100_000 || section.SeatCount != 0 || section.Rows.Count != 0)
                    throw new ValidationException(BusinessErrorCodes.ValidationError, $"Khu vực GA \"{sectionName}\" không được chứa hàng/ghế và phải có GaCapacity hợp lệ.");
                continue;
            }

            if (section.GaCapacity is not null || section.SeatCount < 0 || section.SeatCount > MaxTotalSeats || section.Rows.Count > MaxRowsPerSection)
                throw new ValidationException(BusinessErrorCodes.ValidationError, $"Khu vực ghế \"{sectionName}\" có số hàng hoặc số ghế không hợp lệ.");

            totalRows += section.Rows.Count;
            if (totalRows > MaxTotalRows)
                throw new ValidationException(BusinessErrorCodes.ValidationError, $"Tổng số hàng ghế trên toàn bộ sơ đồ vượt giới hạn {MaxTotalRows}.");

            var rowLabels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var activeSeats = 0;

            foreach (var row in section.Rows)
            {
                if (row is null || row.Id == Guid.Empty || !rowIds.Add(row.Id))
                    throw new ValidationException(BusinessErrorCodes.ValidationError, $"Hàng ghế trong khu \"{sectionName}\" có ID không hợp lệ hoặc bị trùng lặp.");

                var rowLabel = row.RowLabel?.Trim() ?? string.Empty;
                if (rowLabel.Length == 0 || rowLabel.Length > 50 || !rowLabels.Add(rowLabel) || row.SeatCount < 0 || row.SeatCount > MaxSeatsPerRow || row.Seats is null || row.Seats.Count > MaxSeatsPerRow)
                    throw new ValidationException(BusinessErrorCodes.ValidationError, $"Nhãn hàng ghế \"{row.RowLabel}\" trong khu \"{sectionName}\" không hợp lệ hoặc bị trùng.");

                var seatNumbers = new HashSet<string>(StringComparer.Ordinal);
                var activeRowSeats = 0;

                foreach (var seat in row.Seats)
                {
                    if (seat is null || seat.Id == Guid.Empty || !seatIds.Add(seat.Id))
                        throw new ValidationException(BusinessErrorCodes.ValidationError, $"Ghế trong hàng \"{rowLabel}\" có ID không hợp lệ hoặc bị trùng lặp.");

                    var seatNumber = seat.SeatNumber?.Trim() ?? string.Empty;
                    if (seatNumber.Length == 0 || seatNumber.Length > 50 || !seatNumbers.Add(seatNumber) ||
                        (seat.PositionX is { } x && Math.Abs(x) > 100_000m) ||
                        (seat.PositionY is { } y && Math.Abs(y) > 100_000m))
                        throw new ValidationException(BusinessErrorCodes.ValidationError, $"Mã số ghế \"{seat.SeatNumber}\" trong hàng \"{rowLabel}\" không hợp lệ hoặc bị trùng.");

                    if (seat.IsActive) activeRowSeats++;
                }

                if (activeRowSeats != row.SeatCount)
                    throw new ValidationException(BusinessErrorCodes.ValidationError, $"Số ghế hoạt động ({activeRowSeats}) không khớp SeatCount ({row.SeatCount}) trong hàng \"{rowLabel}\".");

                activeSeats += activeRowSeats;
                totalSeats += row.Seats.Count;
                if (totalSeats > MaxTotalSeats)
                    throw new ValidationException(BusinessErrorCodes.ValidationError, $"Tổng số ghế trên toàn bộ sơ đồ vượt giới hạn {MaxTotalSeats}.");
            }

            if (activeSeats != section.SeatCount)
                throw new ValidationException(BusinessErrorCodes.ValidationError, $"Tổng số ghế hoạt động ({activeSeats}) không khớp SeatCount ({section.SeatCount}) của khu \"{sectionName}\".");
        }
    }
}

/// <summary>
/// So sánh tương đương toàn vẹn giữa hai bản đồ sơ đồ chỗ ngồi (VenueMapDto).
/// Kiểm tra từ ảnh nền, xoay, thuộc tính khu vực, tọa độ đa giác, hàng ghế, đến từng ghế (ID, tọa độ, trạng thái hoạt động).
/// </summary>
public static class MapSnapshotEquivalence
{
    public static bool AreEquivalent(VenueMapDto? a, VenueMapDto? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null || b is null) return false;

        if (a.VenueId != b.VenueId) return false;
        if (!string.Equals(a.MapImageUrl, b.MapImageUrl, StringComparison.Ordinal)) return false;
        if (a.MapImageRotation != b.MapImageRotation) return false;

        var aSections = a.Sections ?? [];
        var bSections = b.Sections ?? [];
        if (aSections.Count != bSections.Count) return false;

        var bSectionMap = bSections.ToDictionary(s => s.Id);
        foreach (var aSec in aSections)
        {
            if (!bSectionMap.TryGetValue(aSec.Id, out var bSec)) return false;
            if (!string.Equals(aSec.Name, bSec.Name, StringComparison.Ordinal)) return false;
            if (aSec.Type != bSec.Type) return false;
            if (!string.Equals(aSec.Color, bSec.Color, StringComparison.OrdinalIgnoreCase)) return false;
            if (aSec.GaCapacity != bSec.GaCapacity) return false;
            if (aSec.SeatCount != bSec.SeatCount) return false;

            // Kiểm tra đa giác (Points)
            if ((aSec.Points is null) != (bSec.Points is null)) return false;
            if (aSec.Points is not null && bSec.Points is not null)
            {
                if (aSec.Points.Length != bSec.Points.Length) return false;
                for (var i = 0; i < aSec.Points.Length; i++)
                {
                    if (Math.Abs(aSec.Points[i] - bSec.Points[i]) > 0.0001) return false;
                }
            }

            // Kiểm tra hàng ghế (Rows)
            var aRows = aSec.Rows ?? [];
            var bRows = bSec.Rows ?? [];
            if (aRows.Count != bRows.Count) return false;

            var bRowMap = bRows.ToDictionary(r => r.Id);
            foreach (var aRow in aRows)
            {
                if (!bRowMap.TryGetValue(aRow.Id, out var bRow)) return false;
                if (!string.Equals(aRow.RowLabel, bRow.RowLabel, StringComparison.Ordinal)) return false;
                if (aRow.DisplayOrder != bRow.DisplayOrder) return false;
                if (aRow.SeatCount != bRow.SeatCount) return false;

                // Kiểm tra ghế chi tiết (Seats)
                var aSeats = aRow.Seats ?? [];
                var bSeats = bRow.Seats ?? [];
                if (aSeats.Count != bSeats.Count) return false;

                var bSeatMap = bSeats.ToDictionary(s => s.Id);
                foreach (var aSeat in aSeats)
                {
                    if (!bSeatMap.TryGetValue(aSeat.Id, out var bSeat)) return false;
                    if (!string.Equals(aSeat.SeatNumber, bSeat.SeatNumber, StringComparison.Ordinal)) return false;
                    if (aSeat.PositionX != bSeat.PositionX) return false;
                    if (aSeat.PositionY != bSeat.PositionY) return false;
                    if (aSeat.IsActive != bSeat.IsActive) return false;
                }
            }
        }

        return true;
    }
}
