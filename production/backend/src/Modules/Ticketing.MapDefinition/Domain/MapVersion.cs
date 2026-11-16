using System.Text;

namespace Ticketing.MapDefinition.Domain;

/// <summary>Immutable snapshot of a venue map that can be attached to a show.</summary>
public sealed class MapVersion
{
    private MapVersion() { }

    public Guid Id { get; private set; }
    public Guid CatalogVenueId { get; private set; }
    public Guid? SourceEventId { get; private set; }
    public int VersionNumber { get; private set; }
    public int SchemaVersion { get; private set; }
    public string SnapshotJson { get; private set; } = null!;
    public DateTime CreatedAt { get; private set; }

    public static MapVersion Create(
        Guid id,
        Guid catalogVenueId,
        int versionNumber,
        int schemaVersion,
        string snapshotJson,
        DateTime createdAt,
        Guid? sourceEventId = null)
    {
        if (Encoding.UTF8.GetByteCount(snapshotJson) > MapDefinitionLimits.MaxSnapshotBytes)
            throw new ArgumentOutOfRangeException(nameof(snapshotJson),
                $"Map snapshot vượt giới hạn {MapDefinitionLimits.MaxSnapshotBytes / (1024 * 1024)} MB.");

        return new()
        {
            Id = id,
            CatalogVenueId = catalogVenueId,
            SourceEventId = sourceEventId,
            VersionNumber = versionNumber,
            SchemaVersion = schemaVersion,
            SnapshotJson = snapshotJson,
            CreatedAt = createdAt,
        };
    }
}
