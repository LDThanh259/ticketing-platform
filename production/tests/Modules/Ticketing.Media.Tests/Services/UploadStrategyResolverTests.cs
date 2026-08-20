using Ticketing.Media.Application.Services;
using Ticketing.Media.Domain.Enums;
using Ticketing.Media.Options;
using Xunit;

namespace Ticketing.Media.Tests.Services;

public class UploadStrategyResolverTests
{
    private static UploadStrategyResolver CreateResolver(long directMaxMb = 10, long presignedMaxMb = 100)
    {
        var opts = new MediaModuleOptions
        {
            DirectUploadMaxMb = directMaxMb,
            PresignedSingleMaxMb = presignedMaxMb,
            ChunkedUploadMinMb = presignedMaxMb
        };
        return new UploadStrategyResolver(Microsoft.Extensions.Options.Options.Create(opts));
    }

    [Fact]
    public void Resolve_1MB_ReturnsDirect()
    {
        var resolver = CreateResolver();
        var result = resolver.Resolve(1 * 1024 * 1024);
        Assert.Equal(UploadStrategy.Direct, result);
    }

    [Fact]
    public void Resolve_10MB_ReturnsDirect()
    {
        var resolver = CreateResolver();
        var result = resolver.Resolve(10 * 1024 * 1024);
        Assert.Equal(UploadStrategy.Direct, result);
    }

    [Fact]
    public void Resolve_11MB_ReturnsPresignedSingle()
    {
        var resolver = CreateResolver();
        var result = resolver.Resolve(11 * 1024 * 1024);
        Assert.Equal(UploadStrategy.PresignedSingle, result);
    }

    [Fact]
    public void Resolve_100MB_ReturnsPresignedSingle()
    {
        var resolver = CreateResolver();
        var result = resolver.Resolve(100 * 1024 * 1024);
        Assert.Equal(UploadStrategy.PresignedSingle, result);
    }

    [Fact]
    public void Resolve_101MB_ReturnsChunked()
    {
        var resolver = CreateResolver();
        var result = resolver.Resolve(101 * 1024 * 1024);
        Assert.Equal(UploadStrategy.Chunked, result);
    }

    [Fact]
    public void Resolve_Zero_ReturnsDirect()
    {
        var resolver = CreateResolver();
        var result = resolver.Resolve(0);
        Assert.Equal(UploadStrategy.Direct, result);
    }

    [Fact]
    public void Resolve_CustomThresholds_RespectsOptions()
    {
        var resolver = CreateResolver(directMaxMb: 5, presignedMaxMb: 50);
        Assert.Equal(UploadStrategy.Direct, resolver.Resolve(5 * 1024 * 1024));
        Assert.Equal(UploadStrategy.PresignedSingle, resolver.Resolve(5 * 1024 * 1024 + 1));
        Assert.Equal(UploadStrategy.PresignedSingle, resolver.Resolve(50 * 1024 * 1024));
        Assert.Equal(UploadStrategy.Chunked, resolver.Resolve(50 * 1024 * 1024 + 1));
    }
}