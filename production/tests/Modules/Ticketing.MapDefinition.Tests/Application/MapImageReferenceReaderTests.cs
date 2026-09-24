using Microsoft.EntityFrameworkCore;
using Ticketing.MapDefinition.Domain;
using Ticketing.MapDefinition.Infrastructure.Persistence;
using Ticketing.MapDefinition.Infrastructure.Services;
using Xunit;

namespace Ticketing.MapDefinition.Tests.Application;

public sealed class MapImageReferenceReaderTests
{
    [Fact]
    public async Task MalformedSnapshot_FailsClosed()
    {
        var options = new DbContextOptionsBuilder<MapDefinitionDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var db = new MapDefinitionDbContext(options);
        var venueId = Guid.NewGuid();
        db.MapVersions.Add(MapVersion.Create(
            Guid.NewGuid(), venueId, 1, 1, "{not-json", DateTime.UtcNow));
        await db.SaveChangesAsync();

        var reader = new MapImageReferenceReader(db);

        Assert.True(await reader.IsMapImageReferencedAsync(Guid.NewGuid(), venueId));
    }

    [Fact]
    public async Task LiveVenueImage_RetainsReferenceBeforeSnapshot()
    {
        var options = new DbContextOptionsBuilder<MapDefinitionDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var db = new MapDefinitionDbContext(options);
        var venueId = Guid.NewGuid();
        var mediaId = Guid.NewGuid();
        db.VenueMapImages.Add(new VenueMapImage
        {
            Id = Guid.NewGuid(),
            CatalogVenueId = venueId,
            MapImageUrl = $"/api/media/{mediaId}/download",
            CreatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();

        var reader = new MapImageReferenceReader(db);

        Assert.True(await reader.IsMapImageReferencedAsync(mediaId, venueId));
    }
}
