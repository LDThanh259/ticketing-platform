using System.Text.Json;
using Ticketing.Core.Contracts.MapDefinition;
using Xunit;

namespace Ticketing.InventoryBooking.Tests;

public sealed class MapDefinitionContractSerializationTests
{
    [Fact]
    public void VenueMapSnapshot_PreservesJsonNamesAndNumericSectionTypes()
    {
        var venueId = Guid.NewGuid();
        var sectionId = Guid.NewGuid();
        var rowId = Guid.NewGuid();
        var seatId = Guid.NewGuid();
        var map = new VenueMapDto(
            venueId,
            "/map.png",
            90,
            null,
            7,
            [new MapSectionDto(
                sectionId,
                "Balcony",
                (int)MapSectionType.Seated,
                [0, 0, 10, 0, 10, 10],
                "#123456",
                null,
                1,
                [new MapRowDto(
                    rowId,
                    "A",
                    1,
                    1,
                    [new MapSeatDto(seatId, "1", 1.5m, 2.5m, true)],
                    true)])]);

        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var json = JsonSerializer.Serialize(map, options);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var section = root.GetProperty("sections")[0];
        var row = section.GetProperty("rows")[0];
        var seat = row.GetProperty("seats")[0];

        Assert.Equal(venueId, root.GetProperty("venueId").GetGuid());
        Assert.Equal(90, root.GetProperty("mapImageRotation").GetInt32());
        Assert.Equal(7, root.GetProperty("version").GetInt64());
        Assert.Equal((int)MapSectionType.Seated, section.GetProperty("type").GetInt32());
        Assert.True(row.GetProperty("isGenerated").GetBoolean());
        Assert.Equal(seatId, seat.GetProperty("id").GetGuid());

        var deserialized = JsonSerializer.Deserialize<VenueMapDto>(json, options);
        Assert.NotNull(deserialized);
        Assert.Equal(MapSectionType.Seated, (MapSectionType)deserialized.Sections[0].Type);
        Assert.Equal(sectionId, deserialized.Sections[0].Id);
        Assert.Equal(rowId, deserialized.Sections[0].Rows[0].Id);
        Assert.Equal(seatId, deserialized.Sections[0].Rows[0].Seats[0].Id);
    }
}
