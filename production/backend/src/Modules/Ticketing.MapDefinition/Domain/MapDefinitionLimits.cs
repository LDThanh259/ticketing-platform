namespace Ticketing.MapDefinition.Domain;

/// <summary>
/// Resource ceilings shared by map writes, immutable snapshots, and HTTP hosting.
/// Expanded seat DTOs are counted, so a row's seat count consumes the aggregate budget too.
/// The aggregate seat cap keeps the serialized snapshot comfortably below the byte cap.
/// </summary>
public static class MapDefinitionLimits
{
    public const int MaxTotalSections = 100;
    public const int MaxPolygonVertices = 2_000;
    public const int MaxRowsPerSection = 200;
    public const int MaxTotalRows = 2_000;
    public const int MaxSeatsPerRow = 200;
    public const int MaxTotalSeats = 50_000;
    public const int MaxSnapshotBytes = 8 * 1024 * 1024;
    public const long MaxRequestBodyBytes = 10L * 1024 * 1024;
}
