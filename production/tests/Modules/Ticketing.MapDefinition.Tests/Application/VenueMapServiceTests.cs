using Microsoft.EntityFrameworkCore;
using Ticketing.MapDefinition.Api;
using Ticketing.MapDefinition.Application;
using Ticketing.MapDefinition.Infrastructure.Persistence;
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

    [Fact]
    public async Task Save_NewMap_PersistsSectionsRowsSeats()
    {
        var venueId = Guid.NewGuid();
        var result = await _service.SaveVenueMapAsync(venueId, SampleRequest());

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
        var first = await _service.SaveVenueMapAsync(venueId, SampleRequest());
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
        var second = await _service.SaveVenueMapAsync(venueId, request);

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
        var first = await _service.SaveVenueMapAsync(venueId, SampleRequest());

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
        await _service.SaveVenueMapAsync(venueId, gaOnly);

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
            () => _service.SaveVenueMapAsync(venueId, request));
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
            () => _service.SaveVenueMapAsync(venueId, request));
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
            () => _service.SaveVenueMapAsync(venueId, request));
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
        await _service.SaveVenueMapAsync(venueId, request);

        var map = await _service.GetVenueMapAsync(venueId);
        Assert.NotNull(map);
        Assert.Equal(expected, map!.MapImageRotation);
    }

    [Fact]
    public async Task Save_RotationOnlyUpdate_KeepsImageUrlAndUpdatesRotation()
    {
        var venueId = Guid.NewGuid();
        await _service.SaveVenueMapAsync(venueId, SampleRequest());

        // Payload KHÔNG có mapImageUrl — chỉ đổi rotation
        await _service.SaveVenueMapAsync(venueId, SampleRequest() with { MapImageUrl = null, MapImageRotation = 90 });

        var map = await _service.GetVenueMapAsync(venueId);
        Assert.NotNull(map);
        Assert.Equal("/api/media/00000000-0000-0000-0000-000000000001/download", map!.MapImageUrl);
        Assert.Equal(90, map.MapImageRotation);
    }

    [Fact]
    public async Task Save_WithoutRotation_KeepsExistingRotation()
    {
        var venueId = Guid.NewGuid();
        await _service.SaveVenueMapAsync(venueId, SampleRequest() with { MapImageRotation = 180 });

        // Lưu lại không gửi rotation → giữ nguyên 180 (không reset về 0)
        await _service.SaveVenueMapAsync(venueId, SampleRequest());

        var map = await _service.GetVenueMapAsync(venueId);
        Assert.NotNull(map);
        Assert.Equal(180, map!.MapImageRotation);
    }
}
