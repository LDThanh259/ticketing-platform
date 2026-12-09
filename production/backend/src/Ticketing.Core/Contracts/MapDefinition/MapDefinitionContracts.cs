using System.Text.Json.Serialization;

namespace Ticketing.Core.Contracts.MapDefinition;

/// <summary>Stable cross-module contract for immutable venue map snapshots.</summary>
public sealed record VenueMapDto(
    [property: JsonPropertyName("venueId")] Guid VenueId,
    [property: JsonPropertyName("mapImageUrl")] string? MapImageUrl,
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
    // GA sales quantity belongs to TicketType.Capacity. Zero means no declared
    // physical upper bound; positive values remain a safety limit.
    [property: JsonPropertyName("gaCapacity")] int? GaCapacity,
    [property: JsonPropertyName("seatCount")] int SeatCount,
    [property: JsonPropertyName("rows")] IReadOnlyList<MapRowDto> Rows);

public sealed record MapRowDto(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("rowLabel")] string RowLabel,
    [property: JsonPropertyName("displayOrder")] int DisplayOrder,
    [property: JsonPropertyName("seatCount")] int SeatCount,
    [property: JsonPropertyName("seats")] IReadOnlyList<MapSeatDto> Seats,
    [property: JsonPropertyName("isGenerated")] bool IsGenerated = false);

public sealed record MapSeatDto(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("seatNumber")] string SeatNumber,
    [property: JsonPropertyName("positionX")] decimal? PositionX,
    [property: JsonPropertyName("positionY")] decimal? PositionY,
    [property: JsonPropertyName("isActive")] bool IsActive);

/// <summary>Wire values for section types in a map snapshot.</summary>
public enum MapSectionType
{
    Ga = 0,
    Seated = 1
}

/// <summary>Provisioning layout read from a validated immutable map snapshot.</summary>
public sealed record MapSectionLayout(
    Guid SectionId,
    MapSectionType Type,
    int? GaCapacity,
    IReadOnlyList<MapSeatLayout> Seats);

public sealed record ShowTicketAllocation(
    Guid? SeatMapSectionId,
    int Capacity,
    IReadOnlyCollection<Guid>? SeatDefinitionIds = null);

/// <summary>Seat fields Inventory stores on a provisioned unit.</summary>
public sealed record MapSeatLayout(Guid SeatDefinitionId, string RowLabel, string SeatNumber);

public interface IMapVersionReader
{
    /// <summary>Read a validated immutable map snapshot; missing or invalid versions return null.</summary>
    Task<VenueMapDto?> GetMapAsync(Guid versionId, CancellationToken ct = default);

    /// <summary>Read the current live-map revision used as a publish consistency token.</summary>
    Task<long> GetLiveRevisionAsync(Guid venueId, CancellationToken ct = default);

    /// <summary>Read the venue template map if available.</summary>
    Task<VenueMapDto?> GetVenueTemplateMapAsync(Guid venueId, CancellationToken ct = default) => Task.FromResult<VenueMapDto?>(null);
}

/// <summary>Creates an immutable snapshot of a venue map for an event show.</summary>
public interface IMapSnapshotCreator
{
    Task<Guid> CreateSnapshotAsync(
        Guid venueId,
        Guid actorId,
        Guid organizationId,
        Guid resourceId,
        VenueMapDto snapshotMap,
        Guid? sourceEventId = null,
        CancellationToken ct = default);
}

/// <summary>Catalog data MapDefinition consults for ownership and lifecycle checks.</summary>
public interface IMapDefinitionVenueScope
{
    Task<Guid?> GetVenueOwnerIdAsync(Guid venueId, CancellationToken ct = default);
    Task<Guid?> GetVenueOrganizationIdAsync(Guid venueId, CancellationToken ct = default);
    Task<bool> HasLegacyPublicEventAsync(Guid venueId, CancellationToken ct = default);
    Task<bool> HasTicketTypeReferenceAsync(Guid sectionId, CancellationToken ct = default);
    Task<bool> IsVenuePublicAsync(Guid venueId, CancellationToken ct = default);
    Task<bool> IsVersionAssignedToPublicShowAsync(Guid versionId, CancellationToken ct = default);
    Task<bool> IsLegacyPublicShowAsync(Guid showId, Guid venueId, CancellationToken ct = default);
    Task<int?> GetMaxTicketTypeCapacityAsync(Guid sectionId, CancellationToken ct = default);
    Task<T> ExecuteWithVenueWriteLockAsync<T>(
        Guid venueId, Func<Task<T>> action, CancellationToken ct = default);
}

/// <summary>MapDefinition-owned read path for explicitly supported legacy show maps.</summary>
public interface ILegacyShowMapReader
{
    Task<VenueMapDto?> GetPublicLegacyShowMapAsync(
        Guid showId, Guid venueId, CancellationToken ct = default);
}

public static class MapSnapshotExtensions
{
    public static bool AreShowTicketAllocationsValid(
        this VenueMapDto? map,
        IEnumerable<ShowTicketAllocation> ticketAllocations)
    {
        if (map is null) return false;

        var allocations = ticketAllocations.ToArray();
        if (allocations.Any(ticket => ticket.Capacity <= 0
            || (ticket.SeatMapSectionId is null && ticket.SeatDefinitionIds is { Count: > 0 })))
            return false;

        foreach (var sectionGroup in allocations
            .Where(ticket => ticket.SeatMapSectionId is not null)
            .GroupBy(ticket => ticket.SeatMapSectionId!.Value))
        {
            var layout = map.GetSectionLayout(sectionGroup.Key);
            if (layout is null) return false;

            if (layout.Type == MapSectionType.Seated)
            {
                var allocatedSeatIds = new HashSet<Guid>();
                foreach (var ticket in sectionGroup)
                {
                    var seatIds = ticket.SeatDefinitionIds ?? layout.Seats
                        .Select(seat => seat.SeatDefinitionId).ToArray();
                    if (!map.IsTicketCapacityValid(sectionGroup.Key, ticket.Capacity, seatIds)
                        || seatIds.Any(id => !allocatedSeatIds.Add(id)))
                        return false;
                }
            }
            else if (sectionGroup.Any(ticket => ticket.SeatDefinitionIds is { Count: > 0 })
                || layout.GaCapacity is int gaCapacity
                    && gaCapacity > 0
                    && sectionGroup.Sum(ticket => (long)ticket.Capacity) > gaCapacity)
            {
                return false;
            }
        }

        return true;
    }

    public static bool IsTicketCapacityValid(
        this VenueMapDto? map,
        Guid sectionId,
        int capacity,
        IReadOnlyCollection<Guid>? seatDefinitionIds = null)
    {
        if (map is null || capacity <= 0) return false;
        var section = map.Sections.FirstOrDefault(candidate => candidate.Id == sectionId);
        var layout = map.GetSectionLayout(sectionId);
        if (section is null || layout is null) return false;

        if (layout.Type == MapSectionType.Seated)
        {
            if (seatDefinitionIds is null)
                return capacity == layout.Seats.Count;

            if (seatDefinitionIds.Count != capacity
                || seatDefinitionIds.Count == 0
                || seatDefinitionIds.Distinct().Count() != seatDefinitionIds.Count)
                return false;

            var activeSeatIds = layout.Seats.Select(seat => seat.SeatDefinitionId).ToHashSet();
            return seatDefinitionIds.All(activeSeatIds.Contains);
        }

        return seatDefinitionIds is not { Count: > 0 }
            && (layout.GaCapacity is not { } limit || limit <= 0 || capacity <= limit);
    }

    public static int? GetSectionCapacity(this VenueMapDto? map, Guid sectionId)
    {
        var section = map?.Sections.FirstOrDefault(candidate => candidate.Id == sectionId);
        if (section is null || !IsKnownSectionType(section.Type)) return null;
        if (section.Type == (int)MapSectionType.Ga)
            return section.GaCapacity is >= 0 and <= 100_000 ? section.GaCapacity : null;

        return TryReadActiveSeats(section, out var seats) ? seats.Count : null;
    }

    public static MapSectionLayout? GetSectionLayout(this VenueMapDto? map, Guid sectionId)
    {
        var section = map?.Sections.FirstOrDefault(candidate => candidate.Id == sectionId);
        if (section is null || !IsKnownSectionType(section.Type)) return null;

        if (section.Type == (int)MapSectionType.Ga)
        {
            return section.GaCapacity is >= 0 and <= 100_000
                ? new MapSectionLayout(section.Id, MapSectionType.Ga, section.GaCapacity, [])
                : null;
        }

        return TryReadActiveSeats(section, out var seats)
            ? new MapSectionLayout(section.Id, MapSectionType.Seated, null, seats)
            : null;
    }

    private static bool IsKnownSectionType(int type)
        => type == (int)MapSectionType.Ga || type == (int)MapSectionType.Seated;

    private static bool TryReadActiveSeats(MapSectionDto section, out List<MapSeatLayout> seats)
    {
        seats = [];
        if (section.Rows is null || section.SeatCount < 0)
            return false;

        var activeCount = 0;
        foreach (var row in section.Rows)
        {
            if (row is null || row.Seats is null || string.IsNullOrWhiteSpace(row.RowLabel) || row.SeatCount < 0)
                return false;

            var rowActiveCount = 0;
            foreach (var seat in row.Seats)
            {
                if (seat is null || seat.Id == Guid.Empty || string.IsNullOrWhiteSpace(seat.SeatNumber))
                    return false;
                if (!seat.IsActive) continue;

                seats.Add(new MapSeatLayout(seat.Id, row.RowLabel, seat.SeatNumber));
                activeCount++;
                rowActiveCount++;
            }
            if (rowActiveCount != row.SeatCount)
                return false;
        }

        return activeCount == section.SeatCount;
    }
}
