using Microsoft.EntityFrameworkCore;
using Ticketing.Core.Contracts.MapDefinition;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.MapDefinition.Domain;
using Ticketing.MapDefinition.Infrastructure.Persistence;
using Ticketing.MapDefinition.Infrastructure.Services;
using Xunit;

namespace Ticketing.MapDefinition.Tests.Application;

public sealed class MapSnapshotCreatorTests : IDisposable
{
    private static readonly Guid ActorId = Guid.NewGuid();
    private static readonly Guid OrganizationId = Guid.NewGuid();
    private readonly MapDefinitionDbContext _db;
    private readonly MapSnapshotCreator _creator;
    private readonly DbMapVersionReader _reader;

    public MapSnapshotCreatorTests()
    {
        var options = new DbContextOptionsBuilder<MapDefinitionDbContext>()
            .UseInMemoryDatabase($"map-snapshot-creator-tests-{Guid.NewGuid():N}")
            .Options;
        _db = new MapDefinitionDbContext(options);
        _creator = new MapSnapshotCreator(_db);
        _reader = new DbMapVersionReader(_db);
    }

    public void Dispose() => _db.Dispose();

    private static VenueMapDto CreateValidMap(Guid venueId, Guid sectionId)
    {
        return new VenueMapDto(
            VenueId: venueId,
            MapImageUrl: null,
            MapImageRotation: 0,
            UpdatedAt: DateTime.UtcNow,
            Version: 1,
            Sections:
            [
                new MapSectionDto(
                    Id: sectionId,
                    Name: "Zone A",
                    Type: (int)SectionType.Seated,
                    Points: [0, 0, 100, 0, 100, 100, 0, 100],
                    Color: "#3b82f6",
                    GaCapacity: null,
                    SeatCount: 2,
                    Rows:
                    [
                        new MapRowDto(
                            Id: Guid.NewGuid(),
                            RowLabel: "Row 1",
                            DisplayOrder: 1,
                            SeatCount: 2,
                            Seats:
                            [
                                new MapSeatDto(Guid.NewGuid(), "1", 0, 0, true),
                                new MapSeatDto(Guid.NewGuid(), "2", 10, 0, true)
                            ],
                            IsGenerated: true)
                    ])
            ]);
    }

    [Fact]
    public async Task CreateSnapshotAsync_ValidMap_PersistsAndCanBeReadByDbMapVersionReader()
    {
        var venueId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        var secId = Guid.NewGuid();
        var map = CreateValidMap(venueId, secId);
        var resourceId = Guid.NewGuid();

        var snapshotId = await _creator.CreateSnapshotAsync(venueId, ActorId, OrganizationId, resourceId, map, eventId);

        Assert.Equal(resourceId, snapshotId);
        var readBack = await _reader.GetMapAsync(snapshotId);
        Assert.NotNull(readBack);
        Assert.Equal(venueId, readBack.VenueId);
        Assert.Single(readBack.Sections);
        Assert.Equal("Zone A", readBack.Sections[0].Name);
        Assert.Equal(2, readBack.Sections[0].SeatCount);

        var versionEntity = await _db.MapVersions.FindAsync(snapshotId);
        Assert.NotNull(versionEntity);
        Assert.Equal(eventId, versionEntity.SourceEventId);
        Assert.Equal(venueId, versionEntity.CatalogVenueId);
        Assert.Equal(1, versionEntity.VersionNumber);
    }

    [Fact]
    public async Task CreateSnapshotAsync_Idempotent_ReturnsExistingIdOnMatchingReplay()
    {
        var venueId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        var secId = Guid.NewGuid();
        var map = CreateValidMap(venueId, secId);
        var forcedId = Guid.NewGuid();

        var id1 = await _creator.CreateSnapshotAsync(venueId, ActorId, OrganizationId, forcedId, map, eventId);
        Assert.Equal(forcedId, id1);

        // Call again with same resourceId, same venue, same event, same map payload
        var id2 = await _creator.CreateSnapshotAsync(venueId, ActorId, OrganizationId, forcedId, map, eventId);
        Assert.Equal(forcedId, id2);
    }

    [Fact]
    public async Task CreateSnapshotAsync_ReusedId_DifferentVenue_ThrowsConflictException()
    {
        var venueA = Guid.NewGuid();
        var venueB = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        var secId = Guid.NewGuid();
        var mapA = CreateValidMap(venueA, secId);
        var mapB = CreateValidMap(venueB, secId);
        var sharedKey = Guid.NewGuid();

        await _creator.CreateSnapshotAsync(venueA, ActorId, OrganizationId, sharedKey, mapA, eventId);

        var ex = await Assert.ThrowsAsync<ConflictException>(() =>
            _creator.CreateSnapshotAsync(venueB, ActorId, OrganizationId, sharedKey, mapB, eventId));

        Assert.Equal(BusinessErrorCodes.Conflict, ex.ErrorCode);
        Assert.Contains("địa điểm khác", ex.Message);
    }

    [Fact]
    public async Task CreateSnapshotAsync_ReusedId_DifferentSourceEvent_ThrowsConflictException()
    {
        var venueId = Guid.NewGuid();
        var eventA = Guid.NewGuid();
        var eventB = Guid.NewGuid();
        var secId = Guid.NewGuid();
        var map = CreateValidMap(venueId, secId);
        var sharedKey = Guid.NewGuid();

        await _creator.CreateSnapshotAsync(venueId, ActorId, OrganizationId, sharedKey, map, eventA);

        var ex = await Assert.ThrowsAsync<ConflictException>(() =>
            _creator.CreateSnapshotAsync(venueId, ActorId, OrganizationId, sharedKey, map, eventB));

        Assert.Equal(BusinessErrorCodes.Conflict, ex.ErrorCode);
        Assert.Contains("sự kiện khác", ex.Message);
    }

    [Fact]
    public async Task CreateSnapshotAsync_ReusedId_DifferentContent_ThrowsConflictException()
    {
        var venueId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        var secId = Guid.NewGuid();
        var map1 = CreateValidMap(venueId, secId);
        var map2 = map1 with
        {
            Sections =
            [
                map1.Sections[0] with { Name = "Different Zone Name" }
            ]
        };
        var sharedKey = Guid.NewGuid();

        await _creator.CreateSnapshotAsync(venueId, ActorId, OrganizationId, sharedKey, map1, eventId);

        var ex = await Assert.ThrowsAsync<ConflictException>(() =>
            _creator.CreateSnapshotAsync(venueId, ActorId, OrganizationId, sharedKey, map2, eventId));

        Assert.Equal(BusinessErrorCodes.Conflict, ex.ErrorCode);
        Assert.Contains("nội dung sơ đồ khác", ex.Message);
    }

    [Fact]
    public async Task CreateSnapshotAsync_InvalidMap_ThrowsValidationException()
    {
        var venueId = Guid.NewGuid();
        var differentVenueId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        var secId = Guid.NewGuid();

        // 1. Venue ID mismatch
        var mismatchedMap = CreateValidMap(differentVenueId, secId);
        await Assert.ThrowsAsync<ValidationException>(() =>
            _creator.CreateSnapshotAsync(venueId, ActorId, OrganizationId, Guid.NewGuid(), mismatchedMap, eventId));

        // 2. Seat count mismatch
        var badSeatCountMap = new VenueMapDto(
            VenueId: venueId,
            MapImageUrl: null,
            MapImageRotation: 0,
            UpdatedAt: DateTime.UtcNow,
            Version: 1,
            Sections:
            [
                new MapSectionDto(
                    Id: secId,
                    Name: "Invalid Seats Zone",
                    Type: (int)SectionType.Seated,
                    Points: [0, 0, 10, 0, 10, 10, 0, 10],
                    Color: "#ff0000",
                    GaCapacity: null,
                    SeatCount: 5, // Active seats is only 1!
                    Rows:
                    [
                        new MapRowDto(
                            Id: Guid.NewGuid(),
                            RowLabel: "R1",
                            DisplayOrder: 1,
                            SeatCount: 5,
                            Seats: [new MapSeatDto(Guid.NewGuid(), "S1", 0, 0, true)],
                            IsGenerated: true)
                    ])
            ]);

        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            _creator.CreateSnapshotAsync(venueId, ActorId, OrganizationId, Guid.NewGuid(), badSeatCountMap, eventId));
        Assert.Equal(BusinessErrorCodes.ValidationError, ex.ErrorCode);
    }

    [Fact]
    public async Task CreateSnapshotAsync_VersionNumber_IncrementsPerVenue()
    {
        var venueId = Guid.NewGuid();
        var eventId = Guid.NewGuid();

        var map1 = CreateValidMap(venueId, Guid.NewGuid());
        var id1 = await _creator.CreateSnapshotAsync(venueId, ActorId, OrganizationId, Guid.NewGuid(), map1, eventId);

        var map2 = CreateValidMap(venueId, Guid.NewGuid());
        var id2 = await _creator.CreateSnapshotAsync(venueId, ActorId, OrganizationId, Guid.NewGuid(), map2, eventId);

        var v1 = await _db.MapVersions.FindAsync(id1);
        var v2 = await _db.MapVersions.FindAsync(id2);

        Assert.NotNull(v1);
        Assert.NotNull(v2);
        Assert.Equal(1, v1.VersionNumber);
        Assert.Equal(2, v2.VersionNumber);
    }

    [Fact]
    public async Task CreateSnapshotAsync_ReusedId_DifferentSeatIdsSameCount_ThrowsConflictException()
    {
        var venueId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        var secId = Guid.NewGuid();
        var map1 = CreateValidMap(venueId, secId);

        // Map 2 has same seat count (2) but different seat IDs
        var map2 = map1 with
        {
            Sections =
            [
                map1.Sections[0] with
                {
                    Rows =
                    [
                        map1.Sections[0].Rows[0] with
                        {
                            Seats =
                            [
                                new MapSeatDto(Guid.NewGuid(), "1", 0, 0, true),
                                new MapSeatDto(Guid.NewGuid(), "2", 10, 0, true)
                            ]
                        }
                    ]
                }
            ]
        };

        var sharedKey = Guid.NewGuid();
        await _creator.CreateSnapshotAsync(venueId, ActorId, OrganizationId, sharedKey, map1, eventId);

        var ex = await Assert.ThrowsAsync<ConflictException>(() =>
            _creator.CreateSnapshotAsync(venueId, ActorId, OrganizationId, sharedKey, map2, eventId));

        Assert.Equal(BusinessErrorCodes.Conflict, ex.ErrorCode);
        Assert.Contains("nội dung sơ đồ khác", ex.Message);
    }

    [Fact]
    public async Task CreateSnapshotAsync_ReusedId_DifferentPolygonPoints_ThrowsConflictException()
    {
        var venueId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        var secId = Guid.NewGuid();
        var map1 = CreateValidMap(venueId, secId);

        var map2 = map1 with
        {
            Sections =
            [
                map1.Sections[0] with
                {
                    Points = [0, 0, 200, 0, 200, 200, 0, 200]
                }
            ]
        };

        var sharedKey = Guid.NewGuid();
        await _creator.CreateSnapshotAsync(venueId, ActorId, OrganizationId, sharedKey, map1, eventId);

        var ex = await Assert.ThrowsAsync<ConflictException>(() =>
            _creator.CreateSnapshotAsync(venueId, ActorId, OrganizationId, sharedKey, map2, eventId));

        Assert.Equal(BusinessErrorCodes.Conflict, ex.ErrorCode);
        Assert.Contains("nội dung sơ đồ khác", ex.Message);
    }

    [Fact]
    public async Task CreateSnapshotAsync_ReusedId_DifferentImageOrRotation_ThrowsConflictException()
    {
        var venueId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        var secId = Guid.NewGuid();
        var map1 = CreateValidMap(venueId, secId);
        var map2 = map1 with { MapImageRotation = 90 };

        var sharedKey = Guid.NewGuid();
        await _creator.CreateSnapshotAsync(venueId, ActorId, OrganizationId, sharedKey, map1, eventId);

        var ex = await Assert.ThrowsAsync<ConflictException>(() =>
            _creator.CreateSnapshotAsync(venueId, ActorId, OrganizationId, sharedKey, map2, eventId));

        Assert.Equal(BusinessErrorCodes.Conflict, ex.ErrorCode);
        Assert.Contains("nội dung sơ đồ khác", ex.Message);
    }
}
