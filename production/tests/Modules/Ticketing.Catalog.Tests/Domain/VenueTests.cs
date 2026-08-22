using Ticketing.Catalog.Domain.Entities;
using Xunit;

namespace Ticketing.Catalog.Tests.Domain;

/// <summary>
/// Unit tests cho Venue entity (pure domain, không dependency).
/// </summary>
public class VenueTests
{
    [Fact]
    public void Create_WithValidData_SetsAllFields()
    {
        var venue = Venue.Create("Grand Hall", "TP.HCM", "District 1", "Ben Nghe", "123 Nguyen Hue");

        Assert.NotEqual(Guid.Empty, venue.Id);
        Assert.Equal("Grand Hall", venue.Name);
        Assert.Equal("TP.HCM", venue.Province);
        Assert.Equal("District 1", venue.District);
        Assert.Equal("Ben Nghe", venue.Ward);
        Assert.Equal("123 Nguyen Hue", venue.AddressDetail);
        Assert.True(DateTime.UtcNow - venue.CreatedAt < TimeSpan.FromSeconds(10));
        Assert.True(DateTime.UtcNow - venue.UpdatedAt < TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void Update_ChangesFieldsAndUpdatedAt()
    {
        var venue = Venue.Create("Old", "HN", null, null, null);

        venue.Update("New Hall", "TP.HCM", "District 3", "Ward X", "456 Ly Chinh Thang");

        Assert.Equal("New Hall", venue.Name);
        Assert.Equal("TP.HCM", venue.Province);
        Assert.Equal("District 3", venue.District);
        Assert.Equal("Ward X", venue.Ward);
        Assert.Equal("456 Ly Chinh Thang", venue.AddressDetail);
    }
}