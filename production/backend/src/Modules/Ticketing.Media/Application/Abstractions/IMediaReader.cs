namespace Ticketing.Media.Application.Abstractions;

/// <summary>
/// Application service contract dùng bởi module khác (vd Catalog) để validate
/// và gán owner cho media asset — KHÔNG truy cập thẳng MediaDbContext.
/// <para>
/// Catalog tham chiếu tới interface này (qua project reference tới Ticketing.Media)
/// và gọi qua DI. MediaModuleExtensions đăng ký implementation cụ thể.
/// </para>
/// </summary>
public interface IMediaReader
{
    /// <summary>
    /// Kiểm tra asset Ready, thuộc actor + organization + ownerModule và
    /// chưa bị gắn cho entity khác. <paramref name="ownerEntityId"/> null
    /// yêu cầu asset chưa có owner; nếu có thì cũng chấp nhận owner hiện tại.
    /// </summary>
    Task<bool> ExistsAsync(
        Guid mediaId,
        string ownerModule,
        Guid actorId,
        Guid organizationId,
        Guid? ownerEntityId,
        CancellationToken cancellationToken = default);

    /// <summary>Kiểm tra asset Ready thuộc actor + organization + module và là ảnh.</summary>
    Task<bool> ExistsImageAsync(
        Guid mediaId,
        string ownerModule,
        Guid actorId,
        Guid organizationId,
        Guid? ownerEntityId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gán liên kết ngược OwnerEntityId cho asset thuộc actor + organization.
    /// Không ghi đè owner đã gắn cho entity khác.
    /// </summary>
    Task AttachOwnerAsync(
        Guid mediaId,
        string ownerModule,
        Guid ownerEntityId,
        Guid actorId,
        Guid organizationId,
        CancellationToken cancellationToken = default);

    /// <summary>Marks a ready MapDefinition image public only for an exact immutable version.</summary>
    Task MarkPublicMapImageAsync(
        Guid mediaId,
        Guid mapVersionId,
        Guid venueId,
        Guid actorId,
        Guid organizationId,
        CancellationToken cancellationToken = default);
}