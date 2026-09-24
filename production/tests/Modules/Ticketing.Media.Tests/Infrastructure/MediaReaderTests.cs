using Microsoft.EntityFrameworkCore;
using Ticketing.Core.Exceptions;
using Ticketing.Media.Domain.Entities;
using Ticketing.Media.Domain.Enums;
using Ticketing.Media.Infrastructure.Persistence;
using Ticketing.Media.Infrastructure.Persistence.Repositories;
using Ticketing.Media.Infrastructure.Services;
using Xunit;

namespace Ticketing.Media.Tests.Infrastructure;

public sealed class MediaReaderTests
{
    [Fact]
    public async Task Allows_only_the_creating_actor_and_organization_to_use_an_unowned_asset()
    {
        var actorId = Guid.NewGuid();
        var organizationId = Guid.NewGuid();
        await using var db = CreateDb();
        var repository = new MediaRepository(db);
        var asset = ReadyAsset(actorId, organizationId);
        await repository.AddAsync(asset);

        var reader = new MediaReader(repository);
        Assert.True(await reader.ExistsImageAsync(asset.Id, "Catalog", actorId, organizationId, null));
        Assert.False(await reader.ExistsImageAsync(asset.Id, "Catalog", Guid.NewGuid(), organizationId, null));
        Assert.False(await reader.ExistsImageAsync(asset.Id, "Catalog", actorId, Guid.NewGuid(), null));
    }

    [Fact]
    public async Task Does_not_overwrite_an_owner_already_attached_to_another_entity()
    {
        var actorId = Guid.NewGuid();
        var organizationId = Guid.NewGuid();
        var firstOwner = Guid.NewGuid();
        var secondOwner = Guid.NewGuid();
        await using var db = CreateDb();
        var repository = new MediaRepository(db);
        var asset = ReadyAsset(actorId, organizationId);
        await repository.AddAsync(asset);

        var reader = new MediaReader(repository);
        await reader.AttachOwnerAsync(asset.Id, "Catalog", firstOwner, actorId, organizationId);

        Assert.False(await reader.ExistsImageAsync(asset.Id, "Catalog", actorId, organizationId, secondOwner));
        await Assert.ThrowsAsync<ConflictException>(() =>
            reader.AttachOwnerAsync(asset.Id, "Catalog", secondOwner, actorId, organizationId));
    }

    [Fact]
    public async Task Legacy_asset_cannot_be_claimed_by_a_new_owner()
    {
        var actorId = Guid.NewGuid();
        var organizationId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        await using var db = CreateDb();
        var repository = new MediaRepository(db);
        var asset = MediaAsset.New("Catalog", null, "legacy.png", "image/png", 1, MediaKind.Image, "Local", "catalog/legacy");
        asset.MarkReady();
        await repository.AddAsync(asset);

        var reader = new MediaReader(repository);
        Assert.False(await reader.ExistsImageAsync(asset.Id, "Catalog", actorId, organizationId, null));
        Assert.False(await reader.ExistsImageAsync(asset.Id, "Catalog", actorId, organizationId, ownerId));
    }

    private static MediaDbContext CreateDb()
        => new(new DbContextOptionsBuilder<MediaDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private static MediaAsset ReadyAsset(Guid actorId, Guid organizationId)
    {
        var asset = MediaAsset.New(
            "Catalog",
            null,
            "banner.png",
            "image/png",
            1,
            MediaKind.Image,
            "Local",
            $"catalog/{Guid.NewGuid():N}.png",
            actorId,
            organizationId);
        asset.MarkReady();
        return asset;
    }
}
