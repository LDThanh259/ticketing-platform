using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Contracts;
using Ticketing.Infrastructure.Auth;
using Ticketing.MapDefinition.Api;
using Ticketing.MapDefinition.Api.Controllers;
using Ticketing.Core.Contracts.MapDefinition;
using Ticketing.MapDefinition.Application;
using Ticketing.MapDefinition.Domain;
using Ticketing.MapDefinition.Infrastructure.Persistence;
using Ticketing.MapDefinition.Infrastructure.Services;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.Media.Application.Abstractions;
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
        _service = new VenueMapService(_db, new FakeVenueScope(TestOwner), new DbMapVersionReader(_db), new FakeMediaReader());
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

    private Task<VenueMapDto?> ReadMap(Guid venueId)
        => _service.GetVenueMapAsync(venueId, TestOwner, TestOrganization);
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
        var map = await ReadMap(venueId);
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
        var rowBBefore = seatedBefore.Rows.Single(r => r.RowLabel == "B");
        var seatBIdsBefore = await _db.SeatDefinitions
            .Where(s => s.RowId == rowBBefore.Id)
            .OrderBy(s => s.SeatNumber)
            .Select(s => s.Id)
            .ToListAsync();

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

        var rowBAfter = seatedAfter.Rows.Single(r => r.RowLabel == "B");
        Assert.Equal(rowBBefore.Id, rowBAfter.Id);     // match theo RowLabel, không tạo row mới
        var seatBIdsAfter = await _db.SeatDefinitions
            .Where(s => s.RowId == rowBAfter.Id)
            .OrderBy(s => s.SeatNumber)
            .Select(s => s.Id)
            .ToListAsync();
        Assert.Equal(4, seatBIdsAfter.Count);
        Assert.Equal(seatBIdsBefore, seatBIdsAfter.Take(seatBIdsBefore.Count));
        Assert.DoesNotContain(seatBIdsAfter[^1], seatBIdsBefore);

        var rowASeatsAfter = await _db.SeatDefinitions
            .Where(s => s.RowId == rowAAfter.Id)
            .OrderBy(s => s.SeatNumber)
            .ToListAsync();
        Assert.Equal(3, rowASeatsAfter.Count); // row A chỉ còn 3 ghế active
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

        var map = await ReadMap(venueId);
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

    [Fact]
    public async Task Save_RejectsEmptyOrUnknownSuppliedSectionAndRowIds()
    {
        var section = SampleRequest().Sections[0];
        var row = section.Rows![0];
        var requests = new[]
        {
            SampleRequest() with { Sections = [section with { Id = Guid.Empty }] },
            SampleRequest() with { Sections = [section with { Rows = [row with { Id = Guid.Empty }] }] },
            SampleRequest() with { Sections = [section with { Rows = [row with { Id = Guid.NewGuid() }] }] }
        };

        foreach (var request in requests)
        {
            await Assert.ThrowsAsync<VenueMapValidationException>(() =>
                SaveMap(_service, Guid.NewGuid(), request));
        }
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
    public async Task Save_TooManyPolygonVertices_ThrowsValidation()
    {
        var request = new SaveVenueMapRequest(null, null,
        [
            new SectionRequest(null, "Zone Too Large", 0, new double[4_002], null, 10, null),
        ]);

        await Assert.ThrowsAsync<VenueMapValidationException>(() => SaveMap(_service, Guid.NewGuid(), request));
    }

    [Fact]
    public async Task Save_AggregateRowLimit_ThrowsValidation()
    {
        var sections = new List<SectionRequest>();
        var remaining = MapDefinitionLimits.MaxTotalRows + 1;
        for (var sectionIndex = 0; remaining > 0; sectionIndex++)
        {
            var rowCount = Math.Min(MapDefinitionLimits.MaxRowsPerSection, remaining);
            sections.Add(new SectionRequest(
                null,
                $"Zone {sectionIndex}",
                1,
                null,
                "#fff",
                null,
                Enumerable.Range(0, rowCount)
                    .Select(rowIndex => new RowRequest(null, $"R{sectionIndex}-{rowIndex}", rowIndex, 0))
                    .ToList()));
            remaining -= rowCount;
        }

        await Assert.ThrowsAsync<VenueMapValidationException>(() => SaveMap(
            _service, Guid.NewGuid(), new SaveVenueMapRequest(null, null, sections)));
    }

    [Fact]
    public async Task Save_AggregateSeatLimit_ThrowsValidation()
    {
        var rows = new List<RowRequest>();
        var remaining = MapDefinitionLimits.MaxTotalSeats + 1;
        for (var rowIndex = 0; remaining > 0; rowIndex++)
        {
            var seatCount = Math.Min(MapDefinitionLimits.MaxSeatsPerRow, remaining);
            rows.Add(new RowRequest(null, $"R{rowIndex}", rowIndex, seatCount));
            remaining -= seatCount;
        }

        var sections = rows
            .Chunk(MapDefinitionLimits.MaxRowsPerSection)
            .Select((sectionRows, sectionIndex) => new SectionRequest(
                null,
                $"Zone {sectionIndex}",
                1,
                null,
                "#fff",
                null,
                sectionRows.ToList()))
            .ToList();

        await Assert.ThrowsAsync<VenueMapValidationException>(() => SaveMap(
            _service, Guid.NewGuid(), new SaveVenueMapRequest(null, null, sections)));
    }

    [Fact]
    public async Task GetVenueMap_EmptyVenue_ReturnsNull()
    {
        var map = await ReadMap(Guid.NewGuid());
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

        var map = await ReadMap(venueId);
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

        var map = await ReadMap(venueId);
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

        var map = await ReadMap(venueId);
        Assert.NotNull(map);
        Assert.Equal(180, map!.MapImageRotation);
    }

    [Fact]
    public async Task GetAndSave_ResolveSameImageWhenCreatedAtTies()
    {
        var venueId = Guid.NewGuid();
        var lowId = Guid.Parse("00000000-0000-0000-0000-000000000002");
        var highId = Guid.Parse("00000000-0000-0000-0000-000000000003");
        var createdAt = DateTime.UtcNow.AddMinutes(-1);
        _db.VenueMapImages.AddRange(
            new VenueMapImage
            {
                Id = lowId,
                CatalogVenueId = venueId,
                MapImageUrl = "/api/media/00000000-0000-0000-0000-000000000002/download",
                Rotation = 270,
                CreatedAt = createdAt,
            },
            new VenueMapImage
            {
                Id = highId,
                CatalogVenueId = venueId,
                MapImageUrl = "/api/media/00000000-0000-0000-0000-000000000001/download",
                Rotation = 270,
                CreatedAt = createdAt,
            });
        await _db.SaveChangesAsync();

        var map = await ReadMap(venueId);
        Assert.NotNull(map);
        Assert.Equal("/api/media/00000000-0000-0000-0000-000000000001/download", map!.MapImageUrl);

        await SaveMap(_service, venueId, SampleRequest() with { MapImageUrl = null, MapImageRotation = 90 });

        var updated = await ReadMap(venueId);
        Assert.Equal("/api/media/00000000-0000-0000-0000-000000000001/download", updated!.MapImageUrl);
        Assert.Equal(90, updated.MapImageRotation);
        Assert.Equal(270, (await _db.VenueMapImages.SingleAsync(i => i.Id == lowId)).Rotation);
        Assert.Equal(90, (await _db.VenueMapImages.SingleAsync(i => i.Id == highId)).Rotation);
    }

    [Theory]
    [InlineData("https://cdn.example/map.png")]
    [InlineData("data:image/png;base64,AAAA")]
    [InlineData("/api/media/not-a-guid/download")]
    [InlineData("/api/media/00000000-0000-0000-0000-000000000001/download?token=foreign")]
    public async Task Save_RejectsUnapprovedMapImageUrl(string imageUrl)
    {
        var venueId = Guid.NewGuid();

        await Assert.ThrowsAsync<VenueMapValidationException>(() => SaveMap(
            _service, venueId, SampleRequest() with { MapImageUrl = imageUrl }));

        Assert.Empty(await _db.VenueMapImages.Where(i => i.CatalogVenueId == venueId).ToListAsync());
    }

    [Fact]
    public async Task Save_RequiresReadyMediaForVenueAndAttachesOwner()
    {
        var media = new FakeMediaReader();
        var service = new VenueMapService(
            _db, new FakeVenueScope(TestOwner), new DbMapVersionReader(_db), media);
        var venueId = Guid.NewGuid();
        media.Ready = false;
        await Assert.ThrowsAsync<VenueMapValidationException>(() => service.SaveVenueMapAsync(
            venueId, SampleRequest(), TestOwner, TestOrganization));

        media.Ready = true;
        media.AllowedMediaId = Guid.NewGuid();
        await Assert.ThrowsAsync<VenueMapValidationException>(() => service.SaveVenueMapAsync(
            venueId, SampleRequest(), TestOwner, TestOrganization));

        media.AllowedMediaId = Guid.Parse("00000000-0000-0000-0000-000000000001");
        await service.SaveVenueMapAsync(venueId, SampleRequest(), TestOwner, TestOrganization);
        Assert.Equal(venueId, media.AttachedOwnerEntityId);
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

        var map = await ReadMap(venueId);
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
    public async Task Save_RebuildDetailedRowAsGrid_ClearsCoordinatesAndKeepsSeatIds()
    {
        var venueId = Guid.NewGuid();
        var request = DetailedSeatsRequest();
        var first = await SaveMap(_service, venueId, request);
        var section = first.Sections.Single();
        var detailed = section.Rows.Single();
        Assert.False(detailed.IsGenerated);

        var grid = new RowRequest(detailed.Id, detailed.RowLabel, detailed.DisplayOrder, SeatCount: 5);
        var saved = await SaveMap(_service, venueId, request with
        {
            ExpectedVersion = first.Version,
            Sections = [request.Sections.Single() with { Id = section.Id, Rows = [grid] }],
        });
        Assert.True(saved.Sections.Single().Rows.Single().IsGenerated);

        _db.ChangeTracker.Clear();
        var row = (await ReadMap(venueId))!.Sections.Single().Rows.Single();
        Assert.Equal(detailed.Id, row.Id);
        Assert.True(row.IsGenerated);
        Assert.Equal(5, row.SeatCount);
        Assert.Equal(detailed.Seats.Select(s => s.Id), row.Seats.Select(s => s.Id));
        Assert.Equal(new[] { "1", "2", "3", "4", "5" }, row.Seats.Select(s => s.SeatNumber));
        Assert.All(row.Seats, seat =>
        {
            Assert.True(seat.IsActive);
            Assert.Null(seat.PositionX);
            Assert.Null(seat.PositionY);
        });
    }

    [Fact]
    public async Task Save_DetailedSeatsAgain_ReusesIdsAndAppliesChanges()
    {
        var venueId = Guid.NewGuid();
        await SaveMap(_service, venueId, DetailedSeatsRequest());
        var firstSection = (await ReadMap(venueId))!.Sections.Single();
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

        var map = await ReadMap(venueId);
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
    public async Task Save_ActiveDetailedSeatWithoutCoordinates_ThrowsValidation()
    {
        var request = new SaveVenueMapRequest(null, null,
        [
            new SectionRequest(null, "Z", 1, [0, 0, 50, 0, 25, 40], "#fff", null,
            [
                new RowRequest(null, "A", 0, 1,
                [
                    new SeatRequest("1", null, null, IsActive: true),
                ]),
            ]),
        ]);

        var error = await Assert.ThrowsAsync<VenueMapValidationException>(
            () => SaveMap(_service, Guid.NewGuid(), request));
        Assert.Contains("tọa độ", error.Message, StringComparison.OrdinalIgnoreCase);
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
    public async Task Save_UnknownSectionId_RejectsWithoutReplacingExistingMap()
    {
        var venueId = Guid.NewGuid();
        await SaveMap(_service, venueId, SampleRequest());
        var request = SampleRequest(Guid.NewGuid());

        await Assert.ThrowsAsync<VenueMapValidationException>(() => SaveMap(_service, venueId, request));
        Assert.Equal(2, (await ReadMap(venueId))!.Sections.Count);
    }

    [Fact]
    public async Task Save_ScopeRejectsForeignOwnerAndPublishedVenue()
    {
        var venueId = Guid.NewGuid();
        var owner = Guid.NewGuid();
        var scope = new FakeVenueScope(owner);
        var service = new VenueMapService(_db, scope, new DbMapVersionReader(_db), new FakeMediaReader());

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            service.SaveVenueMapAsync(venueId, SampleRequest(), Guid.NewGuid(), TestOrganization));

        scope.Published = true;
        await Assert.ThrowsAsync<ConflictException>(() =>
            service.SaveVenueMapAsync(venueId, SampleRequest(), owner, TestOrganization));
    }

    [Fact]
    public async Task Save_RechecksPublishedStatusInsideVenueWriteLock()
    {
        var venueId = Guid.NewGuid();
        var owner = Guid.NewGuid();
        var scope = new FakeVenueScope(owner);
        scope.BeforeExecute = () =>
        {
            scope.Published = true;
            return Task.CompletedTask;
        };
        var service = new VenueMapService(_db, scope, new DbMapVersionReader(_db), new FakeMediaReader());

        var ex = await Assert.ThrowsAsync<ConflictException>(() =>
            service.SaveVenueMapAsync(venueId, SampleRequest(), owner, TestOrganization));

        Assert.Equal(BusinessErrorCodes.MapImmutable, ex.ErrorCode);
        Assert.Empty(await _db.Sections.Where(s => s.CatalogVenueId == venueId).ToListAsync());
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Save_ReusingRenamedSectionName_CreatesDistinctSection(bool newFirst)
    {
        var venueId = Guid.NewGuid();
        var original = new SectionRequest(null, "A", 0, null, null, 40, null);
        var first = await SaveMap(_service, venueId, new SaveVenueMapRequest(null, null, [original]));
        var originalId = first.Sections.Single().Id;
        var renamed = original with { Id = originalId, Name = "B" };
        var added = original with { GaCapacity = 60 };

        var saved = await SaveMap(_service, venueId, new SaveVenueMapRequest(null, null,
            newFirst ? [added, renamed] : [renamed, added], ExpectedVersion: first.Version));

        _db.ChangeTracker.Clear();
        var loaded = (await ReadMap(venueId))!;
        foreach (var sections in new[] { saved.Sections, loaded.Sections })
        {
            Assert.Equal(2, sections.Count);
            var a = sections.Single(s => s.Name == "A");
            var b = sections.Single(s => s.Name == "B");
            Assert.NotEqual(originalId, a.Id);
            Assert.Equal(60, a.GaCapacity);
            Assert.Equal(originalId, b.Id);
            Assert.Equal(40, b.GaCapacity);
        }
    }

    [Theory]
    [InlineData("B", "C")]
    [InlineData("B", "A")]
    public async Task Save_RenameRows_KeepsRowsAndSeatsById(string firstLabel, string secondLabel)
    {
        var venueId = Guid.NewGuid();
        var first = await SaveMap(_service, venueId, SampleRequest());
        var section = first.Sections.Single(s => s.Type == 1);
        var rows = section.Rows;
        var edited = SampleRequest(section.Id).Sections[0] with
        {
            Rows =
            [
                new RowRequest(rows[0].Id, firstLabel, 0, rows[0].SeatCount),
                new RowRequest(rows[1].Id, secondLabel, 1, rows[1].SeatCount),
            ],
        };
        await SaveMap(_service, venueId, new SaveVenueMapRequest(null, null, [edited], ExpectedVersion: first.Version));

        _db.ChangeTracker.Clear();
        var loaded = (await ReadMap(venueId))!.Sections.Single().Rows;
        Assert.Equal(new[] { firstLabel, secondLabel }, loaded.Select(r => r.RowLabel));
        Assert.Equal(rows.Select(r => r.Id), loaded.Select(r => r.Id));
        Assert.Equal(rows[0].Seats, loaded[0].Seats);
        Assert.Equal(rows[1].Seats, loaded[1].Seats);
    }

    [Fact]
    public async Task Save_RenameRowToDeletedLabel_RemovesTheUnrequestedRow()
    {
        var venueId = Guid.NewGuid();
        var first = await SaveMap(_service, venueId, SampleRequest());
        var section = first.Sections.Single(s => s.Type == 1);
        var a = section.Rows[0];
        var edited = SampleRequest(section.Id).Sections[0] with
        {
            Rows = [new RowRequest(a.Id, "B", 0, a.SeatCount)],
        };
        await SaveMap(_service, venueId, new SaveVenueMapRequest(null, null, [edited], ExpectedVersion: first.Version));

        _db.ChangeTracker.Clear();
        var row = Assert.Single((await ReadMap(venueId))!.Sections.Single().Rows);
        Assert.Equal("B", row.RowLabel);
        Assert.Equal(a.Id, row.Id);
        Assert.Equal(a.Seats, row.Seats);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Save_MixedRowIds_ReservesRenamedRowAndMatchesUnclaimedLabel(bool newFirst)
    {
        var venueId = Guid.NewGuid();
        var first = await SaveMap(_service, venueId, SampleRequest());
        var section = first.Sections.Single(s => s.Type == 1);
        var a = section.Rows[0];
        var b = section.Rows[1];
        var renamed = new RowRequest(a.Id, "C", 2, a.SeatCount);
        var added = new RowRequest(null, "A", 0, 2);
        var retained = new RowRequest(null, "B", 1, b.SeatCount);
        var edited = SampleRequest(section.Id).Sections[0] with
        {
            Rows = newFirst ? [added, retained, renamed] : [renamed, retained, added],
        };
        await SaveMap(_service, venueId, new SaveVenueMapRequest(null, null, [edited], ExpectedVersion: first.Version));

        _db.ChangeTracker.Clear();
        var loaded = (await ReadMap(venueId))!.Sections.Single().Rows;
        Assert.Equal(new[] { "A", "B", "C" }, loaded.Select(r => r.RowLabel));
        Assert.NotEqual(a.Id, loaded[0].Id);
        Assert.Equal(2, loaded[0].SeatCount);
        Assert.Equal(b.Id, loaded[1].Id);
        Assert.Equal(b.Seats, loaded[1].Seats);
        Assert.Equal(a.Id, loaded[2].Id);
        Assert.Equal(a.Seats, loaded[2].Seats);
    }

    [Fact]
    public async Task Save_CannotDeleteSectionReferencedByTicketType()
    {
        var venueId = Guid.NewGuid();
        var owner = Guid.NewGuid();
        var scope = new FakeVenueScope(owner);
        var service = new VenueMapService(_db, scope, new DbMapVersionReader(_db), new FakeMediaReader());
        var first = await service.SaveVenueMapAsync(venueId, SampleRequest(), owner, TestOrganization);
        var sectionId = first.Sections.Single(s => s.Type == 1).Id;
        scope.ReferencedSections.Add(sectionId);
        var ga = first.Sections.Single(s => s.Type == 0);

        var request = new SaveVenueMapRequest(null, null,
            [new SectionRequest(ga.Id, ga.Name, ga.Type, ga.Points, ga.Color, ga.GaCapacity, null)]);

        await Assert.ThrowsAsync<ConflictException>(() =>
            service.SaveVenueMapAsync(venueId, request, owner, TestOrganization));
    }

    [Fact]
    public async Task Save_FirstRevision_ConcurrentContexts_OnlyOneWinner()
    {
        var databaseName = $"mapdef-first-save-race-{Guid.NewGuid():N}";
        var options = new DbContextOptionsBuilder<MapDefinitionDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;
        await using var firstDb = new MapDefinitionDbContext(options);
        await using var secondDb = new MapDefinitionDbContext(options);
        var scope = new FakeVenueScope(TestOwner)
        {
            WriteLock = new SemaphoreSlim(1, 1)
        };
        var firstService = new VenueMapService(firstDb, scope, new DbMapVersionReader(firstDb), new FakeMediaReader());
        var secondService = new VenueMapService(secondDb, scope, new DbMapVersionReader(secondDb), new FakeMediaReader());
        var venueId = Guid.NewGuid();
        var request = SampleRequest() with { ExpectedVersion = 0 };

        var results = await Task.WhenAll(
            CaptureAsync(() => firstService.SaveVenueMapAsync(venueId, request, TestOwner, TestOrganization)),
            CaptureAsync(() => secondService.SaveVenueMapAsync(venueId, request, TestOwner, TestOrganization)));

        Assert.Equal(1, results.Count(result => result is null));
        var conflict = Assert.Single(results.OfType<ConflictException>());
        Assert.Equal(BusinessErrorCodes.MapVersionConflict, conflict.ErrorCode);
    }

    private static async Task<Exception?> CaptureAsync(Func<Task<SaveVenueMapResult>> action)
    {
        try
        {
            await action();
            return null;
        }
        catch (Exception ex)
        {
            return ex;
        }
    }

    [Fact]
    public async Task GetVenueMap_KeepsOrganizerPath_AndGatesAnonymousReads()
    {
        var venueId = Guid.NewGuid();
        var scope = new FakeVenueScope(TestOwner);
        var service = new VenueMapService(_db, scope, new DbMapVersionReader(_db), new FakeMediaReader());
        await service.SaveVenueMapAsync(venueId, SampleRequest(), TestOwner, TestOrganization);
        var version = await service.CreateMapVersionAsync(
            venueId, TestOwner, Guid.NewGuid(), TestOrganization);

        var organizerContext = new DefaultHttpContext();
        organizerContext.Request.Headers[OrganizationContext.HeaderName] = TestOrganization.ToString();
        var organizer = new VenueMapsController(
            new FakeControllerUser(), NullLogger<VenueMapsController>.Instance, new FakeAuthorization())
        {
            ControllerContext = new ControllerContext { HttpContext = organizerContext }
        };
        var organizerResult = await organizer.GetVenueMap(venueId, service, CancellationToken.None);
        Assert.IsType<OkObjectResult>(organizerResult.Result);

        var anonymous = new VenueMapsController(
            new FakeControllerUser { UserId = null, IsAuthenticated = false, Permissions = [] },
            NullLogger<VenueMapsController>.Instance, new FakeAuthorization())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        var hidden = await anonymous.GetVenueMap(venueId, service, CancellationToken.None);
        Assert.IsType<NotFoundObjectResult>(hidden.Result);
        var hiddenVersion = await anonymous.GetMapVersion(version.VersionId, service, CancellationToken.None);
        Assert.IsType<NotFoundObjectResult>(hiddenVersion.Result);

        scope.PublicVenue = true;
        scope.PublicVersionIds.Add(version.VersionId);
        var visible = await anonymous.GetVenueMap(venueId, service, CancellationToken.None);
        Assert.IsType<NotFoundObjectResult>(visible.Result);
        var visibleVersion = await anonymous.GetMapVersion(version.VersionId, service, CancellationToken.None);
        Assert.IsType<OkObjectResult>(visibleVersion.Result);
    }

    [Fact]
    public async Task SaveVenueMapController_RequiresIfMatch_AndReconcilesBody()
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Headers[OrganizationContext.HeaderName] = TestOrganization.ToString();
        var controller = new VenueMapsController(
            new FakeControllerUser(),
            NullLogger<VenueMapsController>.Instance, new FakeAuthorization())
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext }
        };
        var venueId = Guid.NewGuid();

        var missing = await controller.SaveVenueMap(
            venueId, SampleRequest(), _service, CancellationToken.None);
        Assert.Equal(StatusCodes.Status428PreconditionRequired,
            Assert.IsType<ObjectResult>(missing.Result).StatusCode);

        var bodyOnly = await controller.SaveVenueMap(
            venueId, SampleRequest() with { ExpectedVersion = 0 }, _service, CancellationToken.None);
        Assert.Equal(StatusCodes.Status428PreconditionRequired,
            Assert.IsType<ObjectResult>(bodyOnly.Result).StatusCode);

        httpContext.Request.Headers.IfMatch = "invalid";
        var invalid = await controller.SaveVenueMap(
            venueId, SampleRequest(), _service, CancellationToken.None);
        Assert.Equal(StatusCodes.Status400BadRequest,
            Assert.IsType<BadRequestObjectResult>(invalid.Result).StatusCode);

        httpContext.Request.Headers.IfMatch = "*";
        var wildcard = await controller.SaveVenueMap(
            venueId, SampleRequest(), _service, CancellationToken.None);
        Assert.Equal(StatusCodes.Status400BadRequest,
            Assert.IsType<BadRequestObjectResult>(wildcard.Result).StatusCode);

        httpContext.Request.Headers.IfMatch = "W/\"0\"";
        var weak = await controller.SaveVenueMap(
            venueId, SampleRequest(), _service, CancellationToken.None);
        Assert.Equal(StatusCodes.Status400BadRequest,
            Assert.IsType<BadRequestObjectResult>(weak.Result).StatusCode);

        httpContext.Request.Headers.IfMatch = new StringValues(new[] { "0", "1" });
        var multiple = await controller.SaveVenueMap(
            venueId, SampleRequest(), _service, CancellationToken.None);
        Assert.Equal(StatusCodes.Status400BadRequest,
            Assert.IsType<BadRequestObjectResult>(multiple.Result).StatusCode);

        httpContext.Request.Headers.IfMatch = "0";
        var accepted = await controller.SaveVenueMap(
            venueId, SampleRequest(), _service, CancellationToken.None);
        Assert.IsType<OkObjectResult>(accepted.Result);

        var mismatch = await controller.SaveVenueMap(
            venueId, SampleRequest() with { ExpectedVersion = 1 }, _service, CancellationToken.None);
        Assert.Equal(StatusCodes.Status400BadRequest,
            Assert.IsType<BadRequestObjectResult>(mismatch.Result).StatusCode);
    }

    [Fact]
    public async Task OrganizerReadPermission_IsBoundToCurrentUserAndOrganization()
    {
        var organizationB = Guid.NewGuid();
        var authorization = new FakeAuthorization
        {
            AllowedUserId = TestOwner,
            AllowedOrganizationId = TestOrganization
        };
        var context = new DefaultHttpContext();
        context.Request.Headers[OrganizationContext.HeaderName] = TestOrganization.ToString();
        var otherUserController = new VenueMapsController(
            new FakeControllerUser { UserId = Guid.NewGuid() },
            NullLogger<VenueMapsController>.Instance,
            authorization)
        {
            ControllerContext = new ControllerContext { HttpContext = context }
        };

        var wrongUser = await otherUserController.GetVenueMap(Guid.NewGuid(), _service, CancellationToken.None);

        Assert.IsType<ForbidResult>(wrongUser.Result);
        Assert.Equal(TestOrganization, Assert.Single(authorization.Calls).OrganizationId);
        Assert.NotEqual(TestOwner, authorization.Calls[0].UserId);

        context.Request.Headers[OrganizationContext.HeaderName] = organizationB.ToString();
        var ownerController = new VenueMapsController(
            new FakeControllerUser(), NullLogger<VenueMapsController>.Instance, authorization)
        {
            ControllerContext = new ControllerContext { HttpContext = context }
        };

        var wrongOrganization = await ownerController.GetVenueMap(Guid.NewGuid(), _service, CancellationToken.None);

        Assert.IsType<ForbidResult>(wrongOrganization.Result);
        Assert.Equal(TestOwner, authorization.Calls[1].UserId);
        Assert.Equal(organizationB, authorization.Calls[1].OrganizationId);
    }

    private sealed class FakeControllerUser : ICurrentUserContext
    {
        public Guid? UserId { get; init; } = TestOwner;
        public string? UserEmail => "test@example.com";
        public string? AuthStrength => "oidc";
        public bool IsAuthenticated { get; init; } = true;
        public IReadOnlyList<string> Roles => [];
        public IReadOnlyList<string> Permissions { get; init; } = ["catalog.events.update"];
        public bool HasPermission(string permission) => Permissions.Contains(permission);
        public bool HasRole(string role) => false;
    }

    private sealed class FakeAuthorization : IAuthorizationDecisionService
    {
        public Guid? AllowedUserId { get; init; }
        public Guid? AllowedOrganizationId { get; init; }
        public List<(Guid UserId, string PermissionKey, Guid? OrganizationId)> Calls { get; } = [];

        public Task<bool> HasPermissionAsync(
            Guid userId, string permissionKey, Guid? orgId, CancellationToken cancellationToken = default)
        {
            Calls.Add((userId, permissionKey, orgId));
            return Task.FromResult(
                (AllowedUserId is null || AllowedUserId == userId)
                && (AllowedOrganizationId is null || AllowedOrganizationId == orgId));
        }

        public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> CollectPermissionEffectsAsync(
            Guid userId, Guid? orgId, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<string>>>(
                new Dictionary<string, IReadOnlyList<string>>());
    }

    private sealed class FakeMediaReader : IMediaReader
    {
        private static readonly Guid DefaultMediaId = Guid.Parse("00000000-0000-0000-0000-000000000001");
        public bool Ready { get; set; } = true;
        public Guid AllowedMediaId { get; set; } = DefaultMediaId;
        public bool FailNextMark { get; set; }
        public Guid? AttachedOwnerEntityId { get; private set; }

        public Task<bool> ExistsAsync(
            Guid mediaId, string ownerModule, Guid actorId, Guid organizationId, Guid? ownerEntityId,
            CancellationToken cancellationToken = default)
            => ExistsImageAsync(mediaId, ownerModule, actorId, organizationId, ownerEntityId, cancellationToken);

        public Task<bool> ExistsImageAsync(
            Guid mediaId, string ownerModule, Guid actorId, Guid organizationId, Guid? ownerEntityId,
            CancellationToken cancellationToken = default)
            => Task.FromResult(Ready
                && mediaId == AllowedMediaId
                && ownerModule == "MapDefinition"
                && ownerEntityId != Guid.Empty);

        public Task AttachOwnerAsync(
            Guid mediaId, string ownerModule, Guid ownerEntityId, Guid actorId, Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            AttachedOwnerEntityId = ownerEntityId;
            return Task.CompletedTask;
        }

        public Task MarkPublicMapImageAsync(
            Guid mediaId, Guid mapVersionId, Guid venueId, Guid actorId, Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            if (FailNextMark)
            {
                FailNextMark = false;
                throw new InvalidOperationException("Simulated Media publication failure.");
            }
            return Task.CompletedTask;
        }
    }

    private sealed class FakeVenueScope(Guid owner) : IMapDefinitionVenueScope
    {
        public bool Published { get; set; }
        public bool PublicVenue { get; set; }
        public HashSet<Guid> PublicVersionIds { get; } = [];
        public Func<Task>? BeforeExecute { get; set; }
        public HashSet<Guid> ReferencedSections { get; } = [];
        public Dictionary<Guid, int> MaxCapacities { get; } = [];
        public SemaphoreSlim? WriteLock { get; set; }
        public Task<Guid?> GetVenueOwnerIdAsync(Guid venueId, CancellationToken ct = default)
            => Task.FromResult<Guid?>(owner);
        public Task<Guid?> GetVenueOrganizationIdAsync(Guid venueId, CancellationToken ct = default)
            => Task.FromResult<Guid?>(Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc"));
        public Task<bool> HasLegacyPublicEventAsync(Guid venueId, CancellationToken ct = default)
            => Task.FromResult(Published);
        public Task<bool> HasTicketTypeReferenceAsync(Guid sectionId, CancellationToken ct = default)
            => Task.FromResult(ReferencedSections.Contains(sectionId));
        public Task<bool> IsVenuePublicAsync(Guid venueId, CancellationToken ct = default)
            => Task.FromResult(PublicVenue);
        public Task<bool> IsVersionAssignedToPublicShowAsync(Guid versionId, CancellationToken ct = default)
            => Task.FromResult(PublicVersionIds.Contains(versionId));
        public Task<int?> GetMaxTicketTypeCapacityAsync(Guid sectionId, CancellationToken ct = default)
            => Task.FromResult(MaxCapacities.TryGetValue(sectionId, out var capacity) ? capacity : (int?)null);
        public async Task<T> ExecuteWithVenueWriteLockAsync<T>(Guid venueId, Func<Task<T>> action, CancellationToken ct = default)
        {
            if (WriteLock is not null)
            {
                await WriteLock.WaitAsync(ct);
                try
                {
                    if (BeforeExecute is not null) await BeforeExecute();
                    return await action();
                }
                finally
                {
                    WriteLock.Release();
                }
            }
            if (BeforeExecute is not null) await BeforeExecute();
            return await action();
        }
    }

    [Fact]
    public async Task Save_CannotReduceCapacityBelowReferencedTicketType()
    {
        var venueId = Guid.NewGuid();
        var owner = Guid.NewGuid();
        var scope = new FakeVenueScope(owner);
        var service = new VenueMapService(_db, scope, new DbMapVersionReader(_db), new FakeMediaReader());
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

        var version = await _service.CreateMapVersionAsync(venueId, TestOwner, Guid.NewGuid(), TestOrganization);

        Assert.Equal(1, await new DbMapVersionReader(_db).GetLiveRevisionAsync(venueId));
        Assert.Equal(venueId, version.VenueId);
        Assert.Equal(1, version.VersionNumber);
        Assert.Equal(1, version.SchemaVersion);
        var snapshotJson = (await _db.MapVersions.SingleAsync(v => v.Id == version.VersionId)).SnapshotJson;
        Assert.Contains(venueId.ToString(), snapshotJson, StringComparison.OrdinalIgnoreCase);

        var snapshot = JsonSerializer.Deserialize<VenueMapDto>(snapshotJson)!;
        var seated = snapshot.Sections.Single(s => s.Type == (int)SectionType.Seated);
        Assert.All(seated.Rows, row =>
        {
            Assert.True(row.IsGenerated);
            Assert.Equal(row.SeatCount, row.Seats.Count);
            Assert.All(row.Seats, seat =>
            {
                Assert.NotEqual(Guid.Empty, seat.Id);
                Assert.False(string.IsNullOrWhiteSpace(seat.SeatNumber));
            });
        });

        var loaded = await new DbMapVersionReader(_db).GetMapAsync(version.VersionId);
        Assert.NotNull(loaded);
        Assert.Equal(
            seated.Rows.SelectMany(row => row.Seats.Select(seat => seat.Id)).Order(),
            loaded!.GetSectionLayout(seated.Id)!.Seats.Select(seat => seat.SeatDefinitionId).Order());
    }

    [Fact]
    public async Task CreateMapVersion_MarkFailure_LeavesDurableVersionAndReplayRepairs()
    {
        var venueId = Guid.NewGuid();
        await SaveMap(_service, venueId, SampleRequest());
        var resourceId = Guid.NewGuid();
        var failingMedia = new FakeMediaReader { FailNextMark = true };
        var service = new VenueMapService(_db, new FakeVenueScope(TestOwner), new DbMapVersionReader(_db), failingMedia);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CreateMapVersionAsync(venueId, TestOwner, resourceId, TestOrganization));

        var durable = await _db.MapVersions.AsNoTracking().SingleAsync(v => v.Id == resourceId);
        var replay = await _service.CreateMapVersionAsync(venueId, TestOwner, resourceId, TestOrganization);

        Assert.Equal(durable.Id, replay.VersionId);
        Assert.Single(await _db.MapVersions.Where(v => v.CatalogVenueId == venueId).ToListAsync());
    }

    [Fact]
    public async Task CreateMapVersion_RejectsStaleLiveRevision()
    {
        var venueId = Guid.NewGuid();
        await SaveMap(_service, venueId, SampleRequest());

        var error = await Assert.ThrowsAsync<ConflictException>(() =>
            _service.CreateMapVersionAsync(venueId, TestOwner, Guid.NewGuid(), TestOrganization, 0));

        Assert.Equal(BusinessErrorCodes.MapVersionConflict, error.ErrorCode);
        Assert.Empty(await _db.MapVersions.Where(v => v.CatalogVenueId == venueId).ToListAsync());
    }

    [Fact]
    public async Task CreateMapVersion_RejectsReplayAfterLiveRevisionChanges()
    {
        var venueId = Guid.NewGuid();
        var resourceId = Guid.NewGuid();
        var first = await SaveMap(_service, venueId, SampleRequest());
        await _service.CreateMapVersionAsync(venueId, TestOwner, resourceId, TestOrganization, first.Version);
        var second = await SaveMap(_service, venueId, SampleRequest() with { ExpectedVersion = first.Version });

        var error = await Assert.ThrowsAsync<ConflictException>(() =>
            _service.CreateMapVersionAsync(venueId, TestOwner, resourceId, TestOrganization, second.Version));

        Assert.Equal(BusinessErrorCodes.MapVersionConflict, error.ErrorCode);
        Assert.Single(await _db.MapVersions.Where(v => v.CatalogVenueId == venueId).ToListAsync());
    }

    [Fact]
    public async Task PublicReads_RequireTheirNarrowScopes()
    {
        var venueId = Guid.NewGuid();
        var scope = new FakeVenueScope(TestOwner);
        var service = new VenueMapService(_db, scope, new DbMapVersionReader(_db), new FakeMediaReader());
        await service.SaveVenueMapAsync(venueId, SampleRequest(), TestOwner, TestOrganization);
        var version = await service.CreateMapVersionAsync(
            venueId, TestOwner, Guid.NewGuid(), TestOrganization);

        Assert.Null(await service.GetPublicVenueMapAsync(venueId));
        Assert.Null(await service.GetPublicMapVersionAsync(version.VersionId));

        scope.PublicVenue = true;
        scope.PublicVersionIds.Add(version.VersionId);

        Assert.Null(await service.GetPublicVenueMapAsync(venueId));
        Assert.NotNull(await service.GetPublicMapVersionAsync(version.VersionId));
    }

    [Fact]
    public async Task OrganizerReads_RequireVenueScope()
    {
        var venueId = Guid.NewGuid();
        await SaveMap(_service, venueId, SampleRequest());
        var version = await _service.CreateMapVersionAsync(venueId, TestOwner, Guid.NewGuid(), TestOrganization);

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            _service.GetVenueMapAsync(venueId, Guid.NewGuid(), TestOrganization));
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            _service.GetMapVersionAsync(version.VersionId, Guid.NewGuid(), TestOrganization));
    }

    [Fact]
    public async Task CreateMapVersion_ForPublishedVenue_CreatesImmutableSnapshot()
    {
        var venueId = Guid.NewGuid();
        var owner = Guid.NewGuid();
        var organizationId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
        var scope = new FakeVenueScope(owner);
        var service = new VenueMapService(_db, scope, new DbMapVersionReader(_db), new FakeMediaReader());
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

        var first = await _service.CreateMapVersionAsync(venueId, TestOwner, resourceId, TestOrganization);
        _db.Sections.RemoveRange(_db.Sections.Where(s => s.CatalogVenueId == venueId));
        _db.VenueMapImages.RemoveRange(_db.VenueMapImages.Where(i => i.CatalogVenueId == venueId));
        await _db.SaveChangesAsync();

        // A retry is a replay of the first request, not a request to read the
        // current (now missing) live map.
        var second = await _service.CreateMapVersionAsync(venueId, TestOwner, resourceId, TestOrganization);

        Assert.Equal(first.VersionId, second.VersionId);
        Assert.Single(await _db.MapVersions.Where(v => v.CatalogVenueId == venueId).ToListAsync());
    }

    [Fact]
    public async Task Save_StaleExpectedVersion_ReturnsStructuredConflict()
    {
        var venueId = Guid.NewGuid();
        await SaveMap(_service, venueId, SampleRequest());

        var error = await Assert.ThrowsAsync<ConflictException>(() => SaveMap(
            _service, venueId, SampleRequest() with { ExpectedVersion = 0 }));

        Assert.Equal(BusinessErrorCodes.MapVersionConflict, error.ErrorCode);
    }

    [Fact]
    public async Task Save_RemoveMapImage_IsExplicitAndRevisionAdvances()
    {
        var venueId = Guid.NewGuid();
        var first = await SaveMap(_service, venueId, SampleRequest());
        var second = await SaveMap(_service, venueId, SampleRequest() with
        {
            MapImageUrl = null,
            RemoveMapImage = true,
            ExpectedVersion = first.Version,
        });

        Assert.Equal(first.Version + 1, second.Version);
        Assert.Null((await ReadMap(venueId))!.MapImageUrl);
    }

    [Fact]
    public async Task SnapshotReader_UsesActiveSeats_AndRejectsInvalidSections()
    {
        var venueId = Guid.NewGuid();
        var sectionId = Guid.NewGuid();
        var rowId = Guid.NewGuid();
        var activeSeatId = Guid.NewGuid();
        var inactiveSeatId = Guid.NewGuid();
        var versionId = Guid.NewGuid();
        var snapshot = new VenueMapDto(
            venueId, null, 0, null, 1,
            [new MapSectionDto(
                sectionId, "Section A", (int)SectionType.Seated,
                [0, 0, 10, 0, 10, 10, 0, 10], null, null, 1,
                [new MapRowDto(
                    rowId, "A", 0, 1,
                    [new MapSeatDto(activeSeatId, "1", null, null, true),
                     new MapSeatDto(inactiveSeatId, "2", null, null, false)], true)])]);
        _db.MapVersions.Add(MapVersion.Create(
            versionId,
            venueId,
            1,
            1,
            JsonSerializer.Serialize(snapshot),
            DateTime.UtcNow));
        await _db.SaveChangesAsync();

        var reader = new DbMapVersionReader(_db);
        var loaded = await reader.GetMapAsync(versionId);

        Assert.NotNull(loaded);
        Assert.Equal(1, loaded!.GetSectionCapacity(sectionId));
        Assert.Single(loaded.GetSectionLayout(sectionId)!.Seats);

        var mismatchedSectionVersionId = Guid.NewGuid();
        _db.MapVersions.Add(MapVersion.Create(
            mismatchedSectionVersionId,
            venueId,
            2,
            1,
            JsonSerializer.Serialize(snapshot with
            {
                Sections = [snapshot.Sections[0] with { SeatCount = 2 }],
            }),
            DateTime.UtcNow));
        var mismatchedRowVersionId = Guid.NewGuid();
        _db.MapVersions.Add(MapVersion.Create(
            mismatchedRowVersionId,
            venueId,
            3,
            1,
            JsonSerializer.Serialize(snapshot with
            {
                Sections = [snapshot.Sections[0] with
                {
                    Rows = [snapshot.Sections[0].Rows[0] with { SeatCount = 2 }],
                }],
            }),
            DateTime.UtcNow));
        await _db.SaveChangesAsync();

        Assert.Null(await reader.GetMapAsync(mismatchedSectionVersionId));
        Assert.Null(await reader.GetMapAsync(mismatchedRowVersionId));

        var invalidVersionId = Guid.NewGuid();
        _db.MapVersions.Add(MapVersion.Create(
            invalidVersionId,
            venueId,
            4,
            1,
            JsonSerializer.Serialize(snapshot with
            {
                Sections = [snapshot.Sections[0] with { Type = 99 }],
            }),
            DateTime.UtcNow));
        await _db.SaveChangesAsync();

        Assert.Null(await reader.GetMapAsync(invalidVersionId));
    }

    [Fact]
    public async Task SnapshotReader_MalformedJson_ReturnsNull()
    {
        var venueId = Guid.NewGuid();
        var sectionId = Guid.NewGuid();
        var malformed = new[]
        {
            "{",
            $"{{\"venueId\":\"{venueId}\",\"mapImageUrl\":null,\"mapImageRotation\":0,\"updatedAt\":\"not-a-date\",\"version\":1,\"sections\":[]}}",
            $"{{\"venueId\":\"{venueId}\",\"sections\":[{{\"id\":\"{sectionId}\",\"type\":\"not-a-number\"}}]}}",
            $"{{\"venueId\":\"{venueId}\",\"sections\":[{{\"id\":\"{sectionId}\",\"rows\":[{{\"seatCount\":1e999}}]}}]}}",
        };

        for (var i = 0; i < malformed.Length; i++)
        {
            var versionId = Guid.NewGuid();
            _db.MapVersions.Add(MapVersion.Create(
                versionId, venueId, i + 1, 1, malformed[i], DateTime.UtcNow));
            await _db.SaveChangesAsync();
            Assert.Null(await new DbMapVersionReader(_db).GetMapAsync(versionId));
        }
    }

    [Fact]
    public async Task SnapshotReader_RejectsDuplicateIdsNullCollectionsAndInvalidCapacities()
    {
        var venueId = Guid.NewGuid();
        var sectionId = Guid.NewGuid();
        var rowId = Guid.NewGuid();
        var seatId = Guid.NewGuid();
        var seat = new MapSeatDto(seatId, "1", null, null, true);
        var row = new MapRowDto(rowId, "A", 0, 1, [seat], false);
        var section = new MapSectionDto(
            sectionId, "Section A", (int)SectionType.Seated,
            [0, 0, 10, 0, 5, 5], null, null, 1, [row]);
        var valid = new VenueMapDto(venueId, null, 0, null, 1, [section]);

        var invalidSnapshots = new[]
        {
            valid with
            {
                Sections = [section with { Name = "Section B" }, section],
            },
            valid with
            {
                Sections = [section with
                {
                    Rows = [row, row with { RowLabel = "B", SeatCount = 0, Seats = [] }],
                }],
            },
            valid with
            {
                Sections = [section with
                {
                    SeatCount = 2,
                    Rows = [row with
                    {
                        SeatCount = 2,
                        Seats = [seat, seat with { SeatNumber = "2" }],
                    }],
                }],
            },
            valid with { Sections = null! },
            valid with { Sections = [section with { Rows = null! }] },
            valid with { Sections = [section with { Rows = [null!] }] },
            valid with { Sections = [section with { Rows = [row with { Seats = [null!] }] }] },
            valid with { Sections = [section with { Type = 99 }] },
            valid with { Sections = [section with { Type = (int)SectionType.Ga, GaCapacity = -1, SeatCount = 0, Rows = [] }] },
            valid with { Sections = [section with { SeatCount = -1 }] },
            valid with
            {
                Sections = [section with
                {
                    SeatCount = 2,
                    Rows = [row with
                    {
                        SeatCount = 2,
                        Seats = [seat, new MapSeatDto(Guid.NewGuid(), "1", null, null, true)],
                    }],
                }],
            },
        };

        for (var i = 0; i < invalidSnapshots.Length; i++)
        {
            var versionId = Guid.NewGuid();
            _db.MapVersions.Add(MapVersion.Create(
                versionId, venueId, i + 1, 1,
                JsonSerializer.Serialize(invalidSnapshots[i]), DateTime.UtcNow));
        }
        await _db.SaveChangesAsync();

        var reader = new DbMapVersionReader(_db);
        foreach (var snapshot in _db.MapVersions.Where(v => v.CatalogVenueId == venueId).ToList())
            Assert.Null(await reader.GetMapAsync(snapshot.Id));
    }

    [Fact]
    public async Task SnapshotReader_RejectsNonFinitePolygonPoints()
    {
        var venueId = Guid.NewGuid();
        var sectionId = Guid.NewGuid();
        var snapshotJson = $"{{\"venueId\":\"{venueId}\",\"mapImageUrl\":null,\"mapImageRotation\":0,\"updatedAt\":null,\"version\":1,\"sections\":[{{\"id\":\"{sectionId}\",\"name\":\"Section A\",\"type\":0,\"points\":[NaN,0,10,0,5,5],\"gaCapacity\":10,\"seatCount\":0,\"rows\":[]}}]}}";
        var versionId = Guid.NewGuid();
        _db.MapVersions.Add(MapVersion.Create(
            versionId, venueId, 1, 1, snapshotJson, DateTime.UtcNow));
        await _db.SaveChangesAsync();

        Assert.Null(await new DbMapVersionReader(_db).GetMapAsync(versionId));
    }

    [Fact]
    public async Task SnapshotReader_RejectsAggregateSeatOverflow()
    {
        var venueId = Guid.NewGuid();
        var sectionId = Guid.NewGuid();
        var rowId = Guid.NewGuid();
        var seats = Enumerable.Range(0, MapDefinitionLimits.MaxTotalSeats + 1)
            .Select(index => new MapSeatDto(Guid.NewGuid(), index.ToString(), null, null, true))
            .ToList();
        var snapshot = new VenueMapDto(
            venueId, null, 0, null, 1,
            [new MapSectionDto(
                sectionId, "Section A", (int)SectionType.Seated, null, null, null,
                seats.Count,
                [new MapRowDto(rowId, "A", 0, seats.Count, seats, false)])]);
        var versionId = Guid.NewGuid();
        _db.MapVersions.Add(MapVersion.Create(
            versionId,
            venueId,
            1,
            1,
            JsonSerializer.Serialize(snapshot),
            DateTime.UtcNow));
        await _db.SaveChangesAsync();

        Assert.Null(await new DbMapVersionReader(_db).GetMapAsync(versionId));
    }

    [Fact]
    public async Task CreateMapVersion_WithSnapshot_RejectsNonZeroExpectedVersionWhenVenueHasNoLiveMap()
    {
        var venueId = Guid.NewGuid();
        var error = await Assert.ThrowsAsync<ConflictException>(() =>
            _service.CreateMapVersionAsync(venueId, TestOwner, Guid.NewGuid(), TestOrganization, 1, snapshot: SampleRequest()));

        Assert.Equal(BusinessErrorCodes.MapVersionConflict, error.ErrorCode);
        Assert.Empty(await _db.MapVersions.Where(v => v.CatalogVenueId == venueId).ToListAsync());
    }

    [Fact]
    public async Task CreateMapVersion_EmptyResourceId_IsValidationError()
    {
        await Assert.ThrowsAsync<VenueMapValidationException>(() =>
            _service.CreateMapVersionAsync(Guid.NewGuid(), Guid.NewGuid(), Guid.Empty, TestOrganization));
    }

    [Fact]
    public async Task CreateMapVersion_WithSnapshot_RejectsDuplicateRowIdAcrossSections()
    {
        var venueId = Guid.NewGuid();
        var sharedRowId = Guid.NewGuid();
        var snapshot = new SaveVenueMapRequest(
            null,
            0,
            [
                new SectionRequest(
                    null,
                    "Section 1",
                    (int)SectionType.Seated,
                    [0, 0, 10, 0, 10, 10, 0, 10],
                    "#3b82f6",
                    null,
                    [new RowRequest(sharedRowId, "Row A", 0, 1, [new SeatRequest("1", 0, 0, true, Guid.NewGuid())])]),
                new SectionRequest(
                    null,
                    "Section 2",
                    (int)SectionType.Seated,
                    [20, 0, 30, 0, 30, 10, 20, 10],
                    "#10b981",
                    null,
                    [new RowRequest(sharedRowId, "Row B", 0, 1, [new SeatRequest("1", 20, 0, true, Guid.NewGuid())])]),
            ]);

        var error = await Assert.ThrowsAsync<VenueMapValidationException>(() =>
            _service.CreateMapVersionAsync(venueId, TestOwner, Guid.NewGuid(), TestOrganization, 0, snapshot: snapshot));

        Assert.Contains("ID hàng bị trùng", error.Message);
    }
}
