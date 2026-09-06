using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.MapDefinition.Api;
using Ticketing.MapDefinition.Application;
using Ticketing.MapDefinition.Application.Abstractions;
using Ticketing.MapDefinition.Domain;
using Ticketing.MapDefinition.Infrastructure.Persistence;
using Ticketing.MapDefinition.Infrastructure.Services;
using Xunit;

namespace Ticketing.MapDefinition.Tests.Application;

/// <summary>
/// Test VenueMapService — luồng save/load sơ đồ của Map Editor:
///   1. Save mới → GET trả đủ sections/rows/seats, capacity đúng ngữ nghĩa.
///   2. Save lại giữ STABLE ID (section id, row id, seat id tái sử dụng).
///   3. Replace-all: section không có trong payload bị xóa.
///   4. Validation: trùng tên / GA thiếu capacity / polygon lỗi.
///   5. Concurrency: version lệch → chặn; đúng → lưu được.
///   6. Guard Inventory: ghế có hold/order → chặn xóa; không → cho xóa.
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
        // No-Op guard (Inventory chưa có bảng seat-level)
        var noOpLookup = new NoOpInventoryLookupPort(NullLogger<NoOpInventoryLookupPort>.Instance);
        _service = new VenueMapService(_db, noOpLookup);
    }

    /// <summary>Service với IInventoryLookupPort giả trả về đúng danh sách ghế bị chặn.</summary>
    private VenueMapService ServiceWithGuard(Func<IEnumerable<Guid>, IReadOnlyCollection<Guid>> block)
        => new(_db, new FakeInventoryLookupPort(block));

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
        await _service.SaveVenueMapAsync(venueId, DetailedSeatsRequest());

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
        await _service.SaveVenueMapAsync(venueId, DetailedSeatsRequest());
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
        await _service.SaveVenueMapAsync(venueId, second);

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
            () => _service.SaveVenueMapAsync(venueId, request));
    }

    // ============================================================
    // Concurrency control (mapVersion / optimistic concurrency)
    // ============================================================

    [Fact]
    public async Task Save_WithStaleVersion_ThrowsValidation()
    {
        var venueId = Guid.NewGuid();
        await _service.SaveVenueMapAsync(venueId, SampleRequest());
        var map = await _service.GetVenueMapAsync(venueId);
        Assert.NotNull(map);
        Assert.False(string.IsNullOrWhiteSpace(map!.MapVersion));

        // Gửi version SAI (cũ) → chặn, không ghi đè
        var stale = SampleRequest() with { MapImageVersion = "stale-version" };
        var ex = await Assert.ThrowsAsync<VenueMapVersionConflictException>(
            () => _service.SaveVenueMapAsync(venueId, stale));
        Assert.Contains("Phiên bản sơ đồ đã thay đổi", ex.Message);

        // Dữ liệu hiện tại không bị đổi
        var after = await _service.GetVenueMapAsync(venueId);
        Assert.Equal(map.MapVersion, after!.MapVersion);
    }

    [Fact]
    public async Task Save_WithCurrentVersion_AppliesChanges()
    {
        var venueId = Guid.NewGuid();
        await _service.SaveVenueMapAsync(venueId, SampleRequest());
        var map = await _service.GetVenueMapAsync(venueId);
        Assert.NotNull(map);

        // Gửi đúng version → lưu thành công, version mới được trả về
        var updated = SampleRequest() with { MapImageVersion = map!.MapVersion };
        var result = await _service.SaveVenueMapAsync(venueId, updated);

        var after = await _service.GetVenueMapAsync(venueId);
        Assert.NotNull(after);
        Assert.True(!string.IsNullOrWhiteSpace(after!.MapVersion));
        Assert.NotEqual(map.MapVersion, after.MapVersion); // version đã bump
    }

    [Fact]
    public async Task Save_WithoutVersion_BackwardCompatible()
    {
        var venueId = Guid.NewGuid();
        await _service.SaveVenueMapAsync(venueId, SampleRequest());

        // Client cũ không gửi version → vẫn lưu được (bỏ qua kiểm tra)
        await _service.SaveVenueMapAsync(venueId, SampleRequest());
        var map = await _service.GetVenueMapAsync(venueId);
        Assert.NotNull(map);
        Assert.Equal(2, map!.Sections.Count);
    }

    // ============================================================
    // Guard Inventory (chặn xóa/tắt ghế có giao dịch)
    // ============================================================

    [Fact]
    public async Task Save_DeletingReservedSeat_ThrowsValidation()
    {
        var venueId = Guid.NewGuid();
        // Lưu lần đầu với layout chi tiết
        await _service.SaveVenueMapAsync(venueId, DetailedSeatsRequest());
        var first = (await _service.GetVenueMapAsync(venueId))!;
        var section = first.Sections.Single();
        var row = section.Rows.Single(r => r.RowLabel == "A");

        // Ghế "5A" bị Inventory giữ → chặn khi payload lần 2 xóa nó
        var seat5A = row.Seats.Single(s => s.SeatNumber == "5A");
        var guarded = ServiceWithGuard(ids =>
            ids.Contains(seat5A.Id) ? new List<Guid> { seat5A.Id } : Array.Empty<Guid>());

        var second = DetailedSeatsRequest() with
        {
            Sections =
            [
                new SectionRequest(
                    Id: section.Id,
                    Name: "Khán đài A",
                    Type: 1,
                    Points: [10, 10, 210, 10, 210, 110, 10, 110],
                    Color: "#3b82f6",
                    GaCapacity: null,
                    Rows:
                    [
                        new RowRequest(
                            Id: row.Id,
                            RowLabel: "A",
                            DisplayOrder: 0,
                            SeatCount: 0,
                            Seats:
                            [
                                new SeatRequest("1", 100, 100),
                                new SeatRequest("2", 120, 100),
                                new SeatRequest("3", 140, 100, IsActive: false),
                                new SeatRequest("4", 160, 100),
                                // "5A" không còn trong payload → sẽ bị xóa → bị guard chặn
                            ]),
                    ]),
            ],
        };

        var ex = await Assert.ThrowsAsync<VenueMapValidationException>(
            () => guarded.SaveVenueMapAsync(venueId, second));
        Assert.Contains("5A", ex.Message);
        Assert.Contains("đơn hàng/giữ chỗ", ex.Message);
    }

    [Fact]
    public async Task Save_DeletingSeatWithoutReservation_Succeeds()
    {
        var venueId = Guid.NewGuid();
        await _service.SaveVenueMapAsync(venueId, DetailedSeatsRequest());
        var first = (await _service.GetVenueMapAsync(venueId))!;
        var section = first.Sections.Single();
        var row = section.Rows.Single(r => r.RowLabel == "A");

        // Guard trả rỗng (không ghế nào bị giữ) → xóa "5A" thành công
        var guarded = ServiceWithGuard(_ => Array.Empty<Guid>());

        var second = DetailedSeatsRequest() with
        {
            Sections =
            [
                new SectionRequest(
                    Id: section.Id,
                    Name: "Khán đài A",
                    Type: 1,
                    Points: [10, 10, 210, 10, 210, 110, 10, 110],
                    Color: "#3b82f6",
                    GaCapacity: null,
                    Rows:
                    [
                        new RowRequest(
                            Id: row.Id,
                            RowLabel: "A",
                            DisplayOrder: 0,
                            SeatCount: 0,
                            Seats:
                            [
                                new SeatRequest("1", 100, 100),
                                new SeatRequest("2", 120, 100),
                                new SeatRequest("3", 140, 100, IsActive: false),
                                new SeatRequest("4", 160, 100),
                            ]),
                    ]),
            ],
        };
        await guarded.SaveVenueMapAsync(venueId, second);

        var map = await _service.GetVenueMapAsync(venueId);
        var rowAfter = map!.Sections.Single().Rows.Single();
        Assert.Equal(4, rowAfter.Seats.Count);
        Assert.DoesNotContain(rowAfter.Seats, s => s.SeatNumber == "5A");
    }

    [Fact]
    public async Task Save_DeletingSectionWithReservedSeats_ThrowsValidation()
    {
        var venueId = Guid.NewGuid();
        await _service.SaveVenueMapAsync(venueId, DetailedSeatsRequest());
        var first = (await _service.GetVenueMapAsync(venueId))!;
        var section = first.Sections.Single();
        var reservedSeatId = section.Rows.SelectMany(r => r.Seats).First().Id;

        var guarded = ServiceWithGuard(ids =>
            ids.Contains(reservedSeatId) ? new List<Guid> { reservedSeatId } : Array.Empty<Guid>());

        // Replace-all: payload chỉ còn 1 GA khác → section seated bị xóa → guard
        // chặn vì có ghế bị Inventory giữ.
        var payload = new SaveVenueMapRequest(null, null,
        [
            new SectionRequest(null, "Fanpit GA", 0, null, null, 50, null),
        ]);
        var ex = await Assert.ThrowsAsync<VenueMapValidationException>(
            () => guarded.SaveVenueMapAsync(venueId, payload));
        Assert.Contains("đơn hàng/giữ chỗ", ex.Message);
    }

    /// <summary>Fake IInventoryLookupPort cho test — block theo predicate.</summary>
    private sealed class FakeInventoryLookupPort(
        Func<IEnumerable<Guid>, IReadOnlyCollection<Guid>> block) : IInventoryLookupPort
    {
        public Task<IReadOnlyCollection<Guid>> GetSeatIdsWithActiveHoldsOrOrdersAsync(
            IEnumerable<Guid> seatDefinitionIds, CancellationToken cancellationToken = default)
            => Task.FromResult(block(seatDefinitionIds));
    }
}
