using System.Reflection;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Ticketing.MapDefinition.Api.Controllers;
using Ticketing.MapDefinition.Application;
using Ticketing.MapDefinition.Domain;
using Xunit;

namespace Ticketing.MapDefinition.Tests.Application;

public sealed class MapResourceLimitTests
{
    [Fact]
    public void SnapshotValidation_AllowsSnapshotAtByteLimit()
    {
        var snapshot = new string('x', MapDefinitionLimits.MaxSnapshotBytes);

        VenueMapService.ValidateSnapshotSize(snapshot);
    }

    [Fact]
    public void SnapshotValidation_RejectsSnapshotOverByteLimit()
    {
        var snapshot = new string('x', MapDefinitionLimits.MaxSnapshotBytes + 1);

        var error = Assert.Throws<VenueMapValidationException>(() => VenueMapService.ValidateSnapshotSize(snapshot));

        Assert.Contains("snapshot", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MapVersionFactory_RejectsSnapshotOverByteLimit()
    {
        var snapshot = new string('x', MapDefinitionLimits.MaxSnapshotBytes + 1);

        Assert.Throws<ArgumentOutOfRangeException>(() => MapVersion.Create(
            Guid.NewGuid(), Guid.NewGuid(), 1, 1, snapshot, DateTime.UtcNow));
    }

    [Theory]
    [InlineData(nameof(VenueMapsController.SaveVenueMap))]
    [InlineData(nameof(VenueMapsController.CreateVersion))]
    public void MapMutationEndpoints_DeclareRequestBodyLimit(string methodName)
    {
        var method = typeof(VenueMapsController).GetMethod(methodName);
        var attribute = method?.GetCustomAttribute<RequestSizeLimitAttribute>();

        Assert.NotNull(attribute);
        var metadata = Assert.IsAssignableFrom<IRequestSizeLimitMetadata>(attribute);
        Assert.Equal(MapDefinitionLimits.MaxRequestBodyBytes, metadata.MaxRequestBodySize);
    }
}
