namespace Ticketing.MapDefinition.Domain;

/// <summary>Concurrency token for the replace-all venue map aggregate.</summary>
public sealed class VenueMapRevision
{
    public Guid CatalogVenueId { get; set; }
    public long Version { get; set; }
    public DateTime UpdatedAt { get; set; }
}
