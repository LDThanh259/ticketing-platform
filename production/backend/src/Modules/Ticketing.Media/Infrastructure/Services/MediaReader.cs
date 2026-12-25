using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.Media.Application.Abstractions;
using Ticketing.Media.Domain.Entities;
using Ticketing.Media.Domain.Enums;

namespace Ticketing.Media.Infrastructure.Services;

/// <summary>
/// Cross-module media contract. Catalog callers provide the actor and
/// organization they already validated; an asset is usable only by that scope.
/// </summary>
public sealed class MediaReader : IMediaReader
{
    private readonly IMediaRepository _repository;

    public MediaReader(IMediaRepository repository) => _repository = repository;

    public Task<bool> ExistsAsync(
        Guid mediaId,
        string ownerModule,
        Guid actorId,
        Guid organizationId,
        Guid? ownerEntityId,
        CancellationToken cancellationToken = default)
        => ExistsAsync(mediaId, ownerModule, actorId, organizationId, ownerEntityId, requireImage: false, cancellationToken: cancellationToken);

    public Task<bool> ExistsImageAsync(
        Guid mediaId,
        string ownerModule,
        Guid actorId,
        Guid organizationId,
        Guid? ownerEntityId,
        CancellationToken cancellationToken = default)
        => ExistsAsync(mediaId, ownerModule, actorId, organizationId, ownerEntityId, requireImage: true, cancellationToken: cancellationToken);

    public async Task AttachOwnerAsync(
        Guid mediaId,
        string ownerModule,
        Guid ownerEntityId,
        Guid actorId,
        Guid organizationId,
        CancellationToken cancellationToken = default)
    {
        var asset = await _repository.GetByIdAsync(mediaId, cancellationToken)
            ?? throw new NotFoundException(BusinessErrorCodes.NotFound, $"Media asset {mediaId} not found.");
        if (asset.OwnerEntityId == ownerEntityId && asset.CreatedOrganizationId == organizationId
            && string.Equals(asset.OwnerModule, ownerModule, StringComparison.OrdinalIgnoreCase))
            return;
        EnsureActorScope(asset, ownerModule, actorId, organizationId);
        if (asset.OwnerEntityId == ownerEntityId) return;
        if (asset.OwnerEntityId.HasValue)
            throw new ConflictException(BusinessErrorCodes.Conflict, "Media asset is already attached to another owner.");
        if (!asset.CreatedBy.HasValue || !asset.CreatedOrganizationId.HasValue)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Legacy media asset cannot be claimed by a new owner.");

        asset.AttachOwner(ownerModule, ownerEntityId);
        await _repository.UpdateAsync(asset, cancellationToken);
    }

    public async Task MarkPublicMapImageAsync(
        Guid mediaId,
        Guid mapVersionId,
        Guid venueId,
        Guid actorId,
        Guid organizationId,
        CancellationToken cancellationToken = default)
    {
        if (mediaId == Guid.Empty || mapVersionId == Guid.Empty || venueId == Guid.Empty)
            throw new ArgumentException("Media, map version, and venue ids are required.");

        var asset = await _repository.GetByIdAsync(mediaId, cancellationToken)
            ?? throw new NotFoundException(BusinessErrorCodes.NotFound, $"Media asset {mediaId} not found.");
        EnsureActorScope(asset, "MapDefinition", actorId, organizationId);
        if (asset.OwnerEntityId != venueId)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Map image is not owned by the venue.");

        asset.MarkPublicMapImage(mapVersionId);
        await _repository.UpdateAsync(asset, cancellationToken);
    }

    private async Task<bool> ExistsAsync(
        Guid mediaId,
        string ownerModule,
        Guid actorId,
        Guid organizationId,
        Guid? ownerEntityId,
        bool requireImage,
        CancellationToken cancellationToken)
    {
        if (actorId == Guid.Empty || organizationId == Guid.Empty) return false;
        var asset = await _repository.GetByIdAsync(mediaId, cancellationToken);
        if (asset is null || asset.Status != MediaStatus.Ready) return false;
        if (requireImage && asset.Kind != MediaKind.Image) return false;
        return IsInScope(asset, ownerModule, actorId, organizationId, ownerEntityId);
    }

    private static bool IsInScope(
        MediaAsset asset,
        string ownerModule,
        Guid actorId,
        Guid organizationId,
        Guid? ownerEntityId)
    {
        if (!string.Equals(asset.OwnerModule, ownerModule, StringComparison.OrdinalIgnoreCase))
            return false;
        // Ảnh đã gắn với đúng entity này (ví dụ banner của sự kiện) dùng lại được bởi người khác
        // trong cùng tổ chức: người gọi đã kiểm quyền trên entity. Nhân sự sự kiện sửa sự kiện
        // không phải là người đã tải banner lên.
        if (ownerEntityId is { } attached && asset.OwnerEntityId == attached
            && asset.CreatedOrganizationId == organizationId)
            return true;
        if (asset.CreatedBy.HasValue && asset.CreatedBy.Value != actorId)
            return false;
        if (asset.CreatedOrganizationId.HasValue && asset.CreatedOrganizationId.Value != organizationId)
            return false;

        // Legacy assets have no creator/org. They may only be reused by the
        // entity they were already attached to; they cannot bootstrap a new owner.
        if (!asset.CreatedBy.HasValue || !asset.CreatedOrganizationId.HasValue)
            return ownerEntityId is { } expected && asset.OwnerEntityId == expected;

        return ownerEntityId is { } expectedOwner
            ? asset.OwnerEntityId is null || asset.OwnerEntityId == expectedOwner
            : asset.OwnerEntityId is null;
    }

    private static void EnsureActorScope(
        MediaAsset asset,
        string ownerModule,
        Guid actorId,
        Guid organizationId)
    {
        if (asset.Status != MediaStatus.Ready ||
            !string.Equals(asset.OwnerModule, ownerModule, StringComparison.OrdinalIgnoreCase) ||
            (asset.CreatedBy.HasValue && asset.CreatedBy.Value != actorId) ||
            (asset.CreatedOrganizationId.HasValue && asset.CreatedOrganizationId.Value != organizationId))
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Media asset is outside the actor organization scope.");
    }
}
