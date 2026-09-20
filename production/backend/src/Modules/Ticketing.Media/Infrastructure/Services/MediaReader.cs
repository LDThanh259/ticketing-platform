using Ticketing.Media.Application.Abstractions;
using Ticketing.Media.Domain.Enums;

namespace Ticketing.Media.Infrastructure.Services;

/// <summary>
/// Implementation của <see cref="IMediaReader"/> — dùng repository của Media module.
/// Được đăng ký trong MediaModuleExtensions để module khác (Catalog) resolve qua DI.
/// </summary>
public sealed class MediaReader : IMediaReader
{
    private readonly IMediaRepository _repository;

    public MediaReader(IMediaRepository repository) => _repository = repository;

    public async Task<bool> ExistsAsync(Guid mediaId, string ownerModule, CancellationToken cancellationToken = default)
    {
        var asset = await _repository.GetByIdAsync(mediaId, cancellationToken);
        return asset is not null
               && asset.Status == MediaStatus.Ready
               && string.Equals(asset.OwnerModule, ownerModule, StringComparison.OrdinalIgnoreCase);
    }

    public async Task<bool> ExistsImageAsync(Guid mediaId, string ownerModule, CancellationToken cancellationToken = default)
    {
        var asset = await _repository.GetByIdAsync(mediaId, cancellationToken);
        return asset is not null
               && asset.Kind == MediaKind.Image
               && asset.Status == MediaStatus.Ready
               && string.Equals(asset.OwnerModule, ownerModule, StringComparison.OrdinalIgnoreCase);
    }

    public async Task AttachOwnerAsync(Guid mediaId, string ownerModule, Guid ownerEntityId, CancellationToken cancellationToken = default)
    {
        var asset = await _repository.GetByIdAsync(mediaId, cancellationToken);
        if (asset is null)
        {
            return;
        }

        asset.AttachOwner(ownerModule, ownerEntityId);
        await _repository.UpdateAsync(asset, cancellationToken);
    }
}