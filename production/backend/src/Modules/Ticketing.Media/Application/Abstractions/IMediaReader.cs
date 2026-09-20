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
    /// Kiểm tra asset tồn tại, thuộc ownerModule chỉ định và sẵn sàng sử dụng (Ready).
    /// </summary>
    Task<bool> ExistsAsync(Guid mediaId, string ownerModule, CancellationToken cancellationToken = default);

    /// <summary>Kiểm tra asset Ready thuộc module và là ảnh.</summary>
    Task<bool> ExistsImageAsync(Guid mediaId, string ownerModule, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gán liên kết ngược OwnerEntityId cho asset (phục vụ dọn rác orphan file).
    /// Idempotent — không lỗi nếu asset không tồn tại.
    /// </summary>
    Task AttachOwnerAsync(Guid mediaId, string ownerModule, Guid ownerEntityId, CancellationToken cancellationToken = default);
}