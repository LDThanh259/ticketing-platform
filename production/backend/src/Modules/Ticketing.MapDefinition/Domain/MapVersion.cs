namespace Ticketing.MapDefinition.Domain;

/// <summary>Immutable snapshot of a venue map that can be attached to a show.</summary>
public sealed class MapVersion
{
    public Guid Id { get; set; }
    public Guid CatalogVenueId { get; set; }
    public int VersionNumber { get; set; }
    public int SchemaVersion { get; set; }
    public string SnapshotJson { get; set; } = null!;
    public DateTime CreatedAt { get; set; }
}
