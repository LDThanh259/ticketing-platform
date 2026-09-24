using Ticketing.MapDefinition.Api;
using Ticketing.MapDefinition.Domain;

namespace Ticketing.MapDefinition.Application.Abstractions;

/// <summary>
/// Layout tĩnh của một Section — dùng bởi các module cần đọc map live.
/// </summary>
public interface IMapDefinitionReader
{
    /// <summary>
    /// Layout của section. Trả null nếu section không tồn tại.
    /// Nếu Type = Seated → Seats có dữ liệu; nếu Type = Ga → GaCapacity có giá trị.
    /// </summary>
    Task<SectionLayout?> GetSectionLayoutAsync(Guid sectionId, CancellationToken ct = default);
}

/// <summary>Layout của một Section (chỉ đọc, dùng cho provisioning).</summary>
public sealed record SectionLayout(
    Guid SectionId,
    SectionType Type,
    int? GaCapacity,
    IReadOnlyList<SeatLayoutItem> Seats);

/// <summary>Một ghế trong layout — RowLabel/SeatNumber denormalize vào InventoryUnit.</summary>
public sealed record SeatLayoutItem(Guid SeatDefinitionId, string RowLabel, string SeatNumber);

public static class MapSnapshotExtensions
{
    /// <summary>
    /// Reserved seating owns every active seat; a GA section may allocate any
    /// positive sellable capacity up to its section capacity.
    /// </summary>
    public static bool IsTicketCapacityValid(this VenueMapDto? map, Guid sectionId, int capacity)
    {
        if (map is null || capacity <= 0) return false;
        var section = map.Sections.FirstOrDefault(candidate => candidate.Id == sectionId);
        if (section is null) return false;
        var sectionCapacity = map.GetSectionCapacity(sectionId);
        return sectionCapacity is { } limit
            && (section.Type == (int)SectionType.Seated
                ? capacity == limit
                : capacity <= limit);
    }

    public static int? GetSectionCapacity(this VenueMapDto? map, Guid sectionId)
    {
        var section = map?.Sections.FirstOrDefault(candidate => candidate.Id == sectionId);
        if (section is null || !IsKnownSectionType(section.Type)) return null;
        if (section.Type == (int)SectionType.Ga)
            return section.GaCapacity is >= 0 and <= 100_000 ? section.GaCapacity : null;

        return TryReadActiveSeats(section, out var seats) ? seats.Count : null;
    }

    public static SectionLayout? GetSectionLayout(this VenueMapDto? map, Guid sectionId)
    {
        var section = map?.Sections.FirstOrDefault(candidate => candidate.Id == sectionId);
        if (section is null || !IsKnownSectionType(section.Type)) return null;

        if (section.Type == (int)SectionType.Ga)
        {
            return section.GaCapacity is >= 0 and <= 100_000
                ? new SectionLayout(section.Id, SectionType.Ga, section.GaCapacity, [])
                : null;
        }

        return TryReadActiveSeats(section, out var seats)
            ? new SectionLayout(section.Id, SectionType.Seated, null, seats)
            : null;
    }

    private static bool IsKnownSectionType(int type)
        => type == (int)SectionType.Ga || type == (int)SectionType.Seated;

    private static bool TryReadActiveSeats(MapSectionDto section, out List<SeatLayoutItem> seats)
    {
        seats = [];
        if (section.Rows is null
            || section.Rows.Count > MapDefinitionLimits.MaxRowsPerSection
            || section.SeatCount < 0
            || section.SeatCount > MapDefinitionLimits.MaxTotalSeats)
            return false;

        var activeCount = 0;
        foreach (var row in section.Rows)
        {
            if (row is null
                || row.Seats is null
                || string.IsNullOrWhiteSpace(row.RowLabel)
                || row.SeatCount < 0
                || row.SeatCount > MapDefinitionLimits.MaxSeatsPerRow
                || row.Seats.Count > MapDefinitionLimits.MaxSeatsPerRow)
                return false;

            var rowActiveCount = 0;
            foreach (var seat in row.Seats)
            {
                if (seat is null
                    || seat.Id == Guid.Empty
                    || string.IsNullOrWhiteSpace(seat.SeatNumber))
                    return false;
                if (seat.IsActive)
                {
                    seats.Add(new SeatLayoutItem(seat.Id, row.RowLabel, seat.SeatNumber));
                    activeCount++;
                    rowActiveCount++;
                }
            }
            if (rowActiveCount != row.SeatCount)
                return false;
        }

        return activeCount == section.SeatCount;
    }
}
