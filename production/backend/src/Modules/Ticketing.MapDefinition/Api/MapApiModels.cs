using System.Text.Json.Serialization;

namespace Ticketing.MapDefinition.Api;

/// <summary>
/// Payload lưu toàn bộ sơ đồ (map) của một venue — semantics "replace-all"
/// giống PoC MapEditor: client gửi đầy đủ danh sách section, section không
/// có trong payload sẽ bị xóa.
/// <para>
/// Type dùng số để khớp serialization của API (SectionType: 0 = Ga, 1 = Seated).
/// Points là mảng phẳng [x1,y1, x2,y2, ...] theo hệ tọa độ canvas của ảnh nền.
/// </para>
/// </summary>
public sealed record SaveVenueMapRequest(
    [property: JsonPropertyName("mapImageUrl")] string? MapImageUrl,
    /// <summary>Góc xoay ảnh nền (0|90|180|270) — client đã xoay sẵn tọa độ polygon.</summary>
    [property: JsonPropertyName("mapImageRotation")] int? MapImageRotation,
    [property: JsonPropertyName("sections")] IReadOnlyList<SectionRequest> Sections,
    [property: JsonPropertyName("removeMapImage")] bool RemoveMapImage = false,
    [property: JsonPropertyName("expectedVersion")]
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    long? ExpectedVersion = null);

public sealed record SectionRequest(
    [property: JsonPropertyName("id")] Guid? Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("type")] int Type,
    [property: JsonPropertyName("points")] double[]? Points,
    [property: JsonPropertyName("color")] string? Color,
    [property: JsonPropertyName("gaCapacity")] int? GaCapacity,
    [property: JsonPropertyName("rows")] IReadOnlyList<RowRequest>? Rows);

public sealed record RowRequest(
    [property: JsonPropertyName("id")] Guid? Id,
    [property: JsonPropertyName("rowLabel")] string RowLabel,
    [property: JsonPropertyName("displayOrder")] int DisplayOrder,
    /// <summary>Số ghế của hàng — backend sinh/tái sử dụng SeatDefinition theo số lượng này.</summary>
    [property: JsonPropertyName("seatCount")] int SeatCount,
    /// <summary>
    /// Layout ghế chi tiết (tuỳ chọn). Khi có mặt → server đồng bộ theo ĐÚNG danh sách
    /// này (cho phép tắt/bật ghế, thêm ghế ngoài lưới); <see cref="SeatCount"/> bị bỏ qua.
    /// </summary>
    [property: JsonPropertyName("seats")] IReadOnlyList<SeatRequest>? Seats = null);

public sealed record SeatRequest(
    [property: JsonPropertyName("seatNumber")] string SeatNumber,
    [property: JsonPropertyName("positionX")] decimal? PositionX,
    [property: JsonPropertyName("positionY")] decimal? PositionY,
    [property: JsonPropertyName("isActive")] bool IsActive = true);

// ============================================================
// Response DTOs
// ============================================================

public sealed record VenueMapDto(
    [property: JsonPropertyName("venueId")] Guid VenueId,
    [property: JsonPropertyName("mapImageUrl")] string? MapImageUrl,
    /// <summary>Góc xoay ảnh nền (0|90|180|270) — viewer vẽ ảnh với góc này.</summary>
    [property: JsonPropertyName("mapImageRotation")] int MapImageRotation,
    [property: JsonPropertyName("updatedAt")] DateTime? UpdatedAt,
    [property: JsonPropertyName("version")] long Version,
    [property: JsonPropertyName("sections")] IReadOnlyList<MapSectionDto> Sections);

public sealed record MapSectionDto(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("type")] int Type,
    [property: JsonPropertyName("points")] double[]? Points,
    [property: JsonPropertyName("color")] string? Color,
    [property: JsonPropertyName("gaCapacity")] int? GaCapacity,
    /// <summary>Tổng số ghế active (Seated) — tiện hiển thị capacity mà không cần duyệt rows.</summary>
    [property: JsonPropertyName("seatCount")] int SeatCount,
    [property: JsonPropertyName("rows")] IReadOnlyList<MapRowDto> Rows);

public sealed record MapRowDto(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("rowLabel")] string RowLabel,
    [property: JsonPropertyName("displayOrder")] int DisplayOrder,
    /// <summary>Tổng ghế ACTIVE của hàng (ghế bị tắt không tính).</summary>
    [property: JsonPropertyName("seatCount")] int SeatCount,
    /// <summary>Layout ghế chi tiết — editor dùng để khôi phục ghế tắt/thêm ngoài lưới.</summary>
    [property: JsonPropertyName("seats")] IReadOnlyList<MapSeatDto> Seats,
    /// <summary>True when seats are the backend-generated sequential grid.</summary>
    [property: JsonPropertyName("isGenerated")] bool IsGenerated = false);

public sealed record MapSeatDto(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("seatNumber")] string SeatNumber,
    [property: JsonPropertyName("positionX")] decimal? PositionX,
    [property: JsonPropertyName("positionY")] decimal? PositionY,
    [property: JsonPropertyName("isActive")] bool IsActive);

/// <summary>
/// Kết quả save — trả về DTO đầy đủ sau khi commit để client cập nhật
/// section/row id do server sinh (quan trọng: TicketType tham chiếu section id).
/// </summary>
public sealed record SaveVenueMapResult(
    [property: JsonPropertyName("venueId")] Guid VenueId,
    [property: JsonPropertyName("version")] long Version,
    [property: JsonPropertyName("sections")] IReadOnlyList<MapSectionDto> Sections);

public sealed record CreateMapVersionRequest(
    [property: JsonPropertyName("resourceId")] Guid ResourceId,
    [property: JsonPropertyName("expectedVersion")]
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    long? ExpectedVersion = null);
