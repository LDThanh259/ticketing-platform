using Microsoft.Extensions.Options;
using Ticketing.Media.Application.Abstractions;
using Ticketing.Media.Domain.Enums;
using Ticketing.Media.Options;

namespace Ticketing.Media.Application.Services;

/// <summary>
/// Chọn luồng dựa trên kích thước server (không theo provider).
/// Client KHÔNG được chọn.
/// </summary>
public sealed class UploadStrategyResolver : IUploadStrategyResolver
{
    private readonly MediaModuleOptions _options;

    public UploadStrategyResolver(IOptions<MediaModuleOptions> options)
    {
        _options = options.Value;
    }

    public UploadStrategy Resolve(long sizeBytes)
    {
        if (sizeBytes <= _options.DirectUploadMaxBytes)
        {
            return UploadStrategy.Direct;
        }

        if (sizeBytes <= _options.PresignedSingleMaxBytes)
        {
            return UploadStrategy.PresignedSingle;
        }

        return UploadStrategy.Chunked;
    }
}
