using Microsoft.EntityFrameworkCore;
using Ticketing.MapDefinition.Api;
using Ticketing.MapDefinition.Application;
using Ticketing.MapDefinition.Application.Abstractions;
using Ticketing.MapDefinition.Infrastructure.Persistence;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Xunit;

namespace Ticketing.MapDefinition.Tests.Application;

/// <summary>
/// Test VenueMapService — luồng save/load sơ đồ của Map Editor:
///   1. Save mới → GET trả đủ sections/rows/seats, capacity đúng ngữ nghĩa.
///   2. Save lại giữ STABLE ID (section id, row id, seat id tái sử dụng).
///   3. Replace-all: section không có trong payload bị xóa.
///   4. Validation: trùng tên / GA thiếu capacity / polygon lỗi.
/// Dùng EF InMemory provider (không cần Postgres) — cùng provider với dev fallback.
/// </summary>
public sealed class VenueMapServiceTests : IDisposable
{
    private static readonly Guid TestOwner = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid TestOrganization = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
    private readonly MapDefinitionDbContext _db;
    private readonly VenueMapService _service;

    public VenueMapServiceTests()
    {
        _db = new MapDefinitionDbContext(
            new DbContextOptionsBuilder<MapDefinitionDbContext>()
                .UseInMemoryDatabase($"mapdef-tests-{Guid.NewGuid():N}")
                .Options);
        _service = new VenueMapService(_db);
    }

    public void Dispose() => _db.Dispose();

    private static SaveVenueMapRequest SampleRequest(Guid? seatedId = null) => new(
        MapImageUrl: "/api/media/00000000-0000-0000-0000-000000000001/download",
        MapImageRotation: null,
        Sections:
        [
            new SectionRequest(
                Id: seatedId,
                Name: "Khán đài A",
                Type: 1,
                Points: [10, 10, 210, 10, 210, 110, 10, 110],
                Color: "#3b82f6",
                GaCapacity: null,
                Rows:
                [
                    new RowRequest(Id: null, RowLabel: "A", DisplayOrder: 0, SeatCount: 5),
                    new RowRequest(Id: null, RowLabel: "B", DisplayOrder: 1, SeatCount: 3),
                ]),
            new SectionRequest(
                Id: null,
                Name: "Fanpit GA",
                Type: 0,
                Points: [220, 10, 320, 10, 320, 110, 220, 110],
                Color: "#10b981",
                GaCapacity: 150,
                Rows: null),
        ]);

    private static Task<SaveVenueMapResult> SaveMap(
        VenueMapService service, Guid venueId, SaveVenueMapRequest request)
        => service.SaveVenueMapAsync(venueId, request, TestOwner, TestOrganization);
    [Fact]
    public async Task Save_NewMap_PersistsSectionsRowsSeats()
    {
        var venueId = Guid.NewGuid();
        var result = await SaveMap(_service, venueId, SampleRequest());

        Assert.Equal(2, result.Sections.Count);

        var seated = result.Sections.Single(s => s.Type == 1);
        Assert.Equal("Khán đài A", seated.Name);
        Assert.Equal(8, seated.SeatCount); // 5 + 3
        Assert.Equal(2, seated.Rows.Count);
        Assert.Equal(5, seated.Rows[0].SeatCount);

        var ga = result.Sections.Single(s => s.Type == 0);
        Assert.Equal(150, ga.GaCapacity);
        Assert.Empty(ga.Rows);

        // GET đọc lại đúng trạng thái
        var map = await _service.GetVenueMapAsync(venueId);
        Assert.NotNull(map);
        Assert.Equal(2, map!.Sections.Count);
        Assert.Equal(seated.Id, map.Sections.Single(s => s.Type == 1).Id);
    }

    [Fact]
    public async Task Save_AgainWithSameIds_ReusesStableIds()
    {
        var venueId = Guid.NewGuid();
        var first = await SaveMap(_service, venueId, SampleRequest());
        var seatedBefore = first.Sections.Single(s => s.Type == 1);
        var rowABefore = seatedBefore.Rows.Single(r => r.RowLabel == "A");

        // Lưu lại: giảm row A xuống 3 ghế, tăng row B lên 4 ghế
        var ga = first.Sections.Single(s => s.Type == 0);
        var request = new SaveVenueMapRequest(
            SampleRequest(seatedId: seatedBefore.Id).MapImageUrl,
            null,
            [
                new SectionRequest(
                    Id: seatedBefore.Id,
                    Name: "Khán đài A",
                    Type: 1,
                    Points: [10, 10, 210, 10, 210, 110, 10, 110],
                    Color: "#3b82f6",
                    GaCapacity: null,
                    Rows:
                    [
                        new RowRequest(Id: rowABefore.Id, RowLabel: "A", DisplayOrder: 0, SeatCount: 3),
                        new RowRequest(Id: null, RowLabel: "B", DisplayOrder: 1, SeatCount: 4),
                    ]),
                // giữ nguyên GA để không bị replace-all xóa mất
                new SectionRequest(ga.Id, ga.Name, ga.Type, ga.Points, ga.Color, ga.GaCapacity, null),
            ]);
        var second = await SaveMap(_service, venueId, request);

        var seatedAfter = second.Sections.Single(s => s.Type == 1);
        Assert.Equal(seatedBefore.Id, seatedAfter.Id); // section id giữ nguyên
        var rowAAfter = seatedAfter.Rows.Single(r => r.RowLabel == "A");
        Assert.Equal(rowABefore.Id, rowAAfter.Id);     // row id giữ nguyên
        Assert.Equal(3, rowAAfter.SeatCount);
        Assert.Equal(7, seatedAfter.SeatCount);        // 3 + 4

        // Seat id của row B được tái sử dụng (row B trước đó 3 ghế → giờ 4,
        // 3 ghế đầu giữ id cũ)
        var seatsAfter = await _db.SeatDefinitions
            .Where(s => s.RowId == rowAAfter.Id)
            .OrderBy(s => s.SeatNumber)
            .ToListAsync();
        Assert.Equal(3, seatsAfter.Count); // row A chỉ còn 3 ghế active
    }

    [Fact]
    public async Task Save_MissingSectionInPayload_DeletesIt()
    {
        var venueId = Guid.NewGuid();
        var first = await SaveMap(_service, venueId, SampleRequest());

        // Payload chỉ còn GA → seated phải bị xóa
        var gaOnly = new SaveVenueMapRequest(
            MapImageUrl: "/api/media/00000000-0000-0000-0000-000000000001/download",
            MapImageRotation: null,
            Sections:
            [
                new SectionRequest(
                    Id: first.Sections.Single(s => s.Type == 0).Id,
                    Name: "Fanpit GA",
                    Type: 0,
                    Points: null,
                    Color: null,
                    GaCapacity: 100,
                    Rows: null),
            ]);
        await SaveMap(_service, venueId, gaOnly);

        var map = await _service.GetVenueMapAsync(venueId);
        Assert.NotNull(map);
        Assert.Single(map!.Sections);
        Assert.Equal("Fanpit GA", map.Sections[0].Name);

        var remaining = await _db.Sections.Where(s => s.CatalogVenueId == venueId).ToListAsync();
        Assert.Single(remaining);
    }

    [Fact]
    public async Task Save_DuplicateSectionName_ThrowsValidation()
    {
        var venueId = Guid.NewGuid();
        var request = new SaveVenueMapRequest(null, null,
        [
            new SectionRequest(null, "Zone A", 0, null, null, 100, null),
            new SectionRequest(null, "zone a", 1, [0, 0, 50, 0, 25, 40], "#fff", null,
                [new RowRequest(null, "A", 0, 10)]),
        ]);

        await Assert.ThrowsAsync<VenueMapValidationException>(
            () => SaveMap(_service, venueId, request));
    }

    [Theory]
    [InlineData(0)]      // GA thiếu capacity
    [InlineData(2)]      // type ngoài enum
    public async Task Save_InvalidGaOrType_ThrowsValidation(int type)
    {
        var venueId = Guid.NewGuid();
        var request = new SaveVenueMapRequest(null, null,
        [
            new SectionRequest(null, "Zone X", type, null, null, GaCapacity: null, Rows: null),
        ]);

        await Assert.ThrowsAsync<VenueMapValidationException>(
            () => SaveMap(_service, venueId, request));
    }

    [Fact]
    public async Task Save_BadPolygon_ThrowsValidation()
    {
        var venueId = Guid.NewGuid();
        var request = new SaveVenueMapRequest(null, null,
        [
            // 2 đỉnh = 4 giá trị → không đủ đa giác
            new SectionRequest(null, "Zone P", 0, new double[] { 1, 2, 3, 4 }, null, 10, null),
        ]);

        await Assert.ThrowsAsync<VenueMapValidationException>(
            () => SaveMap(_service, venueId, request));
    }

    [Fact]
    public async Task GetVenueMap_EmptyVenue_ReturnsNull()
    {
        var map = await _service.GetVenueMapAsync(Guid.NewGuid());
        Assert.Null(map);
    }

    // ============================================================
    // Rotation (xoay ảnh nền)
    // ============================================================

    [Theory]
    [InlineData(90, 90)]
    [InlineData(270, 270)]
    [InlineData(200, 180)]   // làm tròn bội số 90
    [InlineData(-90, 270)]   // normalize về dương
    [InlineData(360, 0)]
    public async Task Save_WithRotation_PersistsNormalizedValue(int input, int expected)
    {
        var venueId = Guid.NewGuid();
        var request = SampleRequest() with { MapImageRotation = input };
        await SaveMap(_service, venueId, request);

        var map = await _service.GetVenueMapAsync(venueId);
        Assert.NotNull(map);
        Assert.Equal(expected, map!.MapImageRotation);
    }

    [Fact]
    public async Task Save_RotationOnlyUpdate_KeepsImageUrlAndUpdatesRotation()
    {
        var venueId = Guid.NewGuid();
        await SaveMap(_service, venueId, SampleRequest());

        // Payload KHÔNG có mapImageUrl — chỉ đổi rotation
        await SaveMap(_service, venueId, SampleRequest() with { MapImageUrl = null, MapImageRotation = 90 });

        var map = await _service.GetVenueMapAsync(venueId);
        Assert.NotNull(map);
        Assert.Equal("/api/media/00000000-0000-0000-0000-000000000001/download", map!.MapImageUrl);
        Assert.Equal(90, map.MapImageRotation);
    }

    [Fact]
    public async Task Save_WithoutRotation_KeepsExistingRotation()
    {
        var venueId = Guid.NewGuid();
        await SaveMap(_service, venueId, SampleRequest() with { MapImageRotation = 180 });

        // Lưu lại không gửi rotation → giữ nguyên 180 (không reset về 0)
        await SaveMap(_service, venueId, SampleRequest());

        var map = await _service.GetVenueMapAsync(venueId);
        Assert.NotNull(map);
        Assert.Equal(180, map!.MapImageRotation);
    }

    // ============================================================
    // Layout ghế chi tiết (tắt ghế / thêm ghế ngoài lưới)
    // ============================================================

    /// <summary>Row A gửi 5 ghế chi tiết: ghế 3 bị TẮT, thêm ghế "5A" ngoài lưới.</summary>
    private static SaveVenueMapRequest DetailedSeatsRequest(Guid? seatedId = null) => new(
        MapImageUrl: null,
        MapImageRotation: null,
        Sections:
        [
            new SectionRequest(
                Id: seatedId,
                Name: "Khán đài A",
                Type: 1,
                Points: [10, 10, 210, 10, 210, 110, 10, 110],
                Color: "#3b82f6",
                GaCapacity: null,
                Rows:
                [
                    new RowRequest(
                        Id: null,
                        RowLabel: "A",
                        DisplayOrder: 0,
                        SeatCount: 0,
                        Seats:
                        [
                            new SeatRequest("1", 100, 100),
                            new SeatRequest("2", 120, 100),
                            new SeatRequest("3", 140, 100, IsActive: false), // tắt ghế
                            new SeatRequest("4", 160, 100),
                            new SeatRequest("5A", 250, 130),                 // ngoài lưới
                        ]),
                ]),
        ]);

    [Fact]
    public async Task Save_DetailedSeats_PersistsActiveToggleAndExtraSeat()
    {
        var venueId = Guid.NewGuid();
        await SaveMap(_service, venueId, DetailedSeatsRequest());

        var map = await _service.GetVenueMapAsync(venueId);
        Assert.NotNull(map);
        var row = map!.Sections.Single().Rows.Single(r => r.RowLabel == "A");

        Assert.Equal(5, row.Seats.Count);          // tổng definition
        Assert.Equal(4, row.SeatCount);            // chỉ đếm ghế ACTIVE (ghế 3 bị tắt)

        var offSeat = row.Seats.Single(s => s.SeatNumber == "3");
        Assert.False(offSeat.IsActive);

        var extra = row.Seats.Single(s => s.SeatNumber == "5A");
        Assert.True(extra.IsActive);
        Assert.Equal(250m, extra.PositionX);
        Assert.Equal(130m, extra.PositionY);
    }

    [Fact]
    public async Task Save_DetailedSeatsAgain_ReusesIdsAndAppliesChanges()
    {
        var venueId = Guid.NewGuid();
        await SaveMap(_service, venueId, DetailedSeatsRequest());
        var firstSection = (await _service.GetVenueMapAsync(venueId))!.Sections.Single();
        var firstRow = firstSection.Rows.Single();

        // Lần 2: bật lại ghế 3, xóa ghế "5A"
        var second = DetailedSeatsRequest() with
        {
            Sections =
            [
                new SectionRequest(
                    Id: firstSection.Id,
                    Name: "Khán đài A",
                    Type: 1,
                    Points: [10, 10, 210, 10, 210, 110, 10, 110],
                    Color: "#3b82f6",
                    GaCapacity: null,
                    Rows:
                    [
                        new RowRequest(
                            Id: firstRow.Id,
                            RowLabel: "A",
                            DisplayOrder: 0,
                            SeatCount: 0,
                            Seats:
                            [
                                new SeatRequest("1", 100, 100),
                                new SeatRequest("2", 120, 100),
                                new SeatRequest("3", 140, 100),   // bật lại
                                new SeatRequest("4", 160, 100),
                            ]),
                    ]),
            ],
        };
        await SaveMap(_service, venueId, second);

        var map = await _service.GetVenueMapAsync(venueId);
        Assert.NotNull(map);
        var row = map!.Sections.Single().Rows.Single();
        Assert.Equal(4, row.Seats.Count);   // "5A" đã bị xóa
        Assert.All(row.Seats, s => Assert.True(s.IsActive));
    }

    [Fact]
    public async Task Save_DuplicateDetailedSeatNumbers_ThrowsValidation()
    {
        var venueId = Guid.NewGuid();
        var request = new SaveVenueMapRequest(null, null,
        [
            new SectionRequest(null, "Z", 1, [0, 0, 50, 0, 25, 40], "#fff", null,
            [
                new RowRequest(null, "A", 0, 0,
                [
                    new SeatRequest("1", null, null),
                    new SeatRequest("1", null, null), // trùng số
                ]),
            ]),
        ]);

        await Assert.ThrowsAsync<VenueMapValidationException>(
            () => SaveMap(_service, venueId, request));
    }

    [Fact]
    public async Task Save_DuplicateSectionIdOrRowLabel_ThrowsValidation()
    {
        var request = new SaveVenueMapRequest(null, null,
        [
            new SectionRequest(Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"), "A", 0, null, null, 1, null),
            new SectionRequest(Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"), "B", 1, null, null, null,
                [new RowRequest(null, "R", 0, 1), new RowRequest(null, "r", 1, 1)])
        ]);

        await Assert.ThrowsAsync<VenueMapValidationException>(() =>
            SaveMap(_service, Guid.NewGuid(), request));
    }

    [Fact]
    public async Task Save_ScopeRejectsForeignOwnerAndPublishedVenue()
    {
        var venueId = Guid.NewGuid();
        var owner = Guid.NewGuid();
        var scope = new FakeVenueScope(owner);
        var service = new VenueMapService(_db, scope);

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            service.SaveVenueMapAsync(venueId, SampleRequest(), Guid.NewGuid(), TestOrganization));

        scope.Published = true;
        await Assert.ThrowsAsync<ConflictException>(() =>
            service.SaveVenueMapAsync(venueId, SampleRequest(), owner, TestOrganization));
    }

    [Fact]
    public async Task Save_ImportWithoutSectionId_RetainsStableId()
    {
        var venueId = Guid.NewGuid();
        var first = await SaveMap(_service, venueId, SampleRequest());
        var seated = first.Sections.Single(s => s.Type == 1);
        var imported = SampleRequest() with
        {
            Sections = SampleRequest().Sections.Select(s => s with { Id = null }).ToList()
        };

        var second = await SaveMap(_service, venueId, imported);

        Assert.Equal(seated.Id, second.Sections.Single(s => s.Type == 1).Id);
    }

    [Fact]
    public async Task Save_CannotDeleteSectionReferencedByTicketType()
    {
        var venueId = Guid.NewGuid();
        var owner = Guid.NewGuid();
        var scope = new FakeVenueScope(owner);
        var service = new VenueMapService(_db, scope);
        var first = await service.SaveVenueMapAsync(venueId, SampleRequest(), owner, TestOrganization);
        var sectionId = first.Sections.Single(s => s.Type == 1).Id;
        scope.ReferencedSections.Add(sectionId);
        var ga = first.Sections.Single(s => s.Type == 0);

        var request = new SaveVenueMapRequest(null, null,
            [new SectionRequest(ga.Id, ga.Name, ga.Type, ga.Points, ga.Color, ga.GaCapacity, null)]);

        await Assert.ThrowsAsync<ConflictException>(() =>
            service.SaveVenueMapAsync(venueId, request, owner, TestOrganization));
    }

    private sealed class FakeVenueScope(Guid owner) : IMapDefinitionVenueScope
    {
        public bool Published { get; set; }
        public HashSet<Guid> ReferencedSections { get; } = [];
        public Dictionary<Guid, int> MaxCapacities { get; } = [];
        public Task<Guid?> GetVenueOwnerIdAsync(Guid venueId, CancellationToken ct = default)
            => Task.FromResult<Guid?>(owner);
        public Task<Guid?> GetVenueOrganizationIdAsync(Guid venueId, CancellationToken ct = default)
            => Task.FromResult<Guid?>(Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc"));
        public Task<bool> HasPublishedEventAsync(Guid venueId, CancellationToken ct = default)
            => Task.FromResult(Published);
        public Task<bool> HasTicketTypeReferenceAsync(Guid sectionId, CancellationToken ct = default)
            => Task.FromResult(ReferencedSections.Contains(sectionId));
        public Task<int?> GetMaxTicketTypeCapacityAsync(Guid sectionId, CancellationToken ct = default)
            => Task.FromResult(MaxCapacities.TryGetValue(sectionId, out var capacity) ? capacity : (int?)null);
    }

    [Fact]
    public async Task Save_CannotReduceCapacityBelowReferencedTicketType()
    {
        var venueId = Guid.NewGuid();
        var owner = Guid.NewGuid();
        var scope = new FakeVenueScope(owner);
        var service = new VenueMapService(_db, scope);
        var first = await service.SaveVenueMapAsync(venueId, SampleRequest(), owner, TestOrganization);
        var seated = first.Sections.Single(s => s.Type == 1);
        scope.MaxCapacities[seated.Id] = seated.SeatCount;

        var reduced = SampleRequest(seated.Id) with
        {
            Sections = [SampleRequest(seated.Id).Sections[0] with
            {
                Rows = [new RowRequest(null, "A", 0, 1)]
            }]
        };

        await Assert.ThrowsAsync<ConflictException>(() =>
            service.SaveVenueMapAsync(venueId, reduced, owner, TestOrganization));
    }

    [Fact]
    public async Task CreateMapVersion_SnapshotsCurrentMap()
    {
        var venueId = Guid.NewGuid();
        await SaveMap(_service, venueId, SampleRequest());

        var version = await _service.CreateMapVersionAsync(venueId, Guid.NewGuid(), Guid.NewGuid(), TestOrganization);

        Assert.Equal(venueId, version.VenueId);
        Assert.Equal(1, version.VersionNumber);
        Assert.Equal(1, version.SchemaVersion);
        Assert.Contains(venueId.ToString(),
            (await _db.MapVersions.SingleAsync(v => v.Id == version.VersionId)).SnapshotJson,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CreateMapVersion_ForPublishedVenue_CreatesImmutableSnapshot()
    {
        var venueId = Guid.NewGuid();
        var owner = Guid.NewGuid();
        var organizationId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
        var scope = new FakeVenueScope(owner);
        var service = new VenueMapService(_db, scope);
        await service.SaveVenueMapAsync(venueId, SampleRequest(), owner, organizationId);
        scope.Published = true;

        var version = await service.CreateMapVersionAsync(
            venueId, owner, Guid.NewGuid(), organizationId);

        Assert.Equal(venueId, version.VenueId);
        Assert.Equal(1, version.VersionNumber);
    }
    [Fact]
    public async Task CreateMapVersion_SameResourceId_IsIdempotent()
    {
        var venueId = Guid.NewGuid();
        var resourceId = Guid.NewGuid();
        await SaveMap(_service, venueId, SampleRequest());

        var first = await _service.CreateMapVersionAsync(venueId, Guid.NewGuid(), resourceId, TestOrganization);
        _db.Sections.RemoveRange(_db.Sections.Where(s => s.CatalogVenueId == venueId));
        _db.VenueMapImages.RemoveRange(_db.VenueMapImages.Where(i => i.CatalogVenueId == venueId));
        await _db.SaveChangesAsync();

        // A retry is a replay of the first request, not a request to read the
        // current (now missing) live map.
        var second = await _service.CreateMapVersionAsync(venueId, Guid.NewGuid(), resourceId, TestOrganization);

        Assert.Equal(first.VersionId, second.VersionId);
        Assert.Single(await _db.MapVersions.Where(v => v.CatalogVenueId == venueId).ToListAsync());
    }

    [Fact]
    public async Task CreateMapVersion_EmptyResourceId_IsValidationError()
    {
        await Assert.ThrowsAsync<VenueMapValidationException>(() =>
            _service.CreateMapVersionAsync(Guid.NewGuid(), Guid.NewGuid(), Guid.Empty, TestOrganization));
    }
}
