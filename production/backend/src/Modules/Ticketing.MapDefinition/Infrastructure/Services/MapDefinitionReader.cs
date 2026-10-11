using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Ticketing.MapDefinition.Api;
using Ticketing.MapDefinition.Application.Abstractions;
using Ticketing.MapDefinition.Domain;
using Ticketing.MapDefinition.Infrastructure.Persistence;

namespace Ticketing.MapDefinition.Infrastructure.Services;

/// <summary>
/// Read-only adapter for live map data. Immutable snapshots are read through
/// <see cref="IMapVersionReader"/> and never through the live tables.
/// </summary>
public sealed class MapDefinitionReader(MapDefinitionDbContext db) : IMapDefinitionReader
{
    public async Task<SectionLayout?> GetSectionLayoutAsync(
        Guid sectionId, CancellationToken ct = default)
    {
        var section = await db.Sections
            .AsNoTracking()
            .Where(s => s.Id == sectionId)
            .Select(s => new { s.Id, s.Type, s.GaCapacity })
            .FirstOrDefaultAsync(ct);

        if (section is null)
            return null;

        if (section.Type != SectionType.Seated)
            return new SectionLayout(section.Id, section.Type, section.GaCapacity, []);

        var seats = await db.Rows
            .AsNoTracking()
            .Where(r => r.SectionId == sectionId)
            .OrderBy(r => r.DisplayOrder)
            .ThenBy(r => r.RowLabel)
            .SelectMany(r => r.Seats
                .Where(s => s.IsActive)
                .Select(s => new SeatLayoutItem(s.Id, r.RowLabel, s.SeatNumber)))
            .ToListAsync(ct);

        return new SectionLayout(section.Id, section.Type, section.GaCapacity, seats);
    }

}

public sealed class DbMapVersionReader(MapDefinitionDbContext db) : IMapVersionReader
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<VenueMapDto?> GetMapAsync(Guid versionId, CancellationToken ct = default)
    {
        var version = await db.MapVersions.AsNoTracking()
            .Where(v => v.Id == versionId)
            .Select(v => new { v.CatalogVenueId, v.SnapshotJson, v.SchemaVersion })
            .FirstOrDefaultAsync(ct);
        if (version is null || version.SchemaVersion != 1 || string.IsNullOrWhiteSpace(version.SnapshotJson))
            return null;
        if (Encoding.UTF8.GetByteCount(version.SnapshotJson) > MapDefinitionLimits.MaxSnapshotBytes)
            return null;

        try
        {
            var map = JsonSerializer.Deserialize<VenueMapDto>(version.SnapshotJson, JsonOptions);
            if (map is null || map.VenueId != version.CatalogVenueId || map.Sections is null)
                return null;

            if (map.Sections.Count > MapDefinitionLimits.MaxTotalSections)
                return null;

            var sectionIds = new HashSet<Guid>();
            var sectionNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var rowIds = new HashSet<Guid>();
            var seatIds = new HashSet<Guid>();
            long totalRows = 0;
            long totalSeats = 0;
            foreach (var section in map.Sections)
            {
                if (section is null || section.Id == Guid.Empty || !sectionIds.Add(section.Id))
                    return null;
                var sectionName = section.Name?.Trim() ?? string.Empty;
                if (sectionName.Length == 0 || sectionName.Length > 200
                    || !sectionNames.Add(sectionName)
                    || section.Type is not ((int)SectionType.Ga) and not ((int)SectionType.Seated))
                    return null;
                if (section.Points is { } points
                    && (points.Length % 2 != 0 || points.Length < 6
                        || points.Length / 2 > MapDefinitionLimits.MaxPolygonVertices
                        || points.Any(point => !double.IsFinite(point) || Math.Abs(point) > 100_000)))
                    return null;
                if (section.Rows is null)
                    return null;

                if (section.Type == (int)SectionType.Ga)
                {
                    if (section.GaCapacity is not >= 0 and <= 100_000
                        || section.SeatCount != 0 || section.Rows.Count != 0)
                        return null;
                    continue;
                }

                if (section.GaCapacity is not null
                    || section.SeatCount < 0 || section.SeatCount > MapDefinitionLimits.MaxTotalSeats
                    || section.Rows.Count > MapDefinitionLimits.MaxRowsPerSection)
                    return null;
                totalRows += section.Rows.Count;
                if (totalRows > MapDefinitionLimits.MaxTotalRows)
                    return null;

                var rowLabels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var activeSeats = 0;
                foreach (var row in section.Rows)
                {
                    if (row is null || row.Id == Guid.Empty || !rowIds.Add(row.Id))
                        return null;
                    var rowLabel = row.RowLabel?.Trim() ?? string.Empty;
                    if (rowLabel.Length == 0 || rowLabel.Length > 50
                        || !rowLabels.Add(rowLabel)
                        || row.SeatCount < 0 || row.SeatCount > MapDefinitionLimits.MaxSeatsPerRow
                        || row.Seats is null || row.Seats.Count > MapDefinitionLimits.MaxSeatsPerRow)
                        return null;

                    var seatNumbers = new HashSet<string>(StringComparer.Ordinal);
                    var activeRowSeats = 0;
                    foreach (var seat in row.Seats)
                    {
                        if (seat is null || seat.Id == Guid.Empty || !seatIds.Add(seat.Id))
                            return null;
                        var seatNumber = seat.SeatNumber?.Trim() ?? string.Empty;
                        if (seatNumber.Length == 0 || seatNumber.Length > 50
                            || !seatNumbers.Add(seatNumber)
                            || seat.PositionX is { } x && Math.Abs(x) > 100_000m
                            || seat.PositionY is { } y && Math.Abs(y) > 100_000m)
                            return null;
                        if (seat.IsActive) activeRowSeats++;
                    }
                    if (activeRowSeats != row.SeatCount)
                        return null;
                    activeSeats += activeRowSeats;
                    totalSeats += row.Seats.Count;
                    if (totalSeats > MapDefinitionLimits.MaxTotalSeats)
                        return null;
                }

                if (activeSeats != section.SeatCount
                    || map.GetSectionCapacity(section.Id) is null
                    || map.GetSectionLayout(section.Id) is null)
                    return null;
            }

            return map;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or FormatException or OverflowException)
        {
            return null;
        }
    }

    public async Task<long> GetLiveRevisionAsync(Guid venueId, CancellationToken ct = default)
        => await db.VenueMapRevisions.AsNoTracking()
            .Where(r => r.CatalogVenueId == venueId)
            .Select(r => (long?)r.Version)
            .FirstOrDefaultAsync(ct) ?? 0;
}
