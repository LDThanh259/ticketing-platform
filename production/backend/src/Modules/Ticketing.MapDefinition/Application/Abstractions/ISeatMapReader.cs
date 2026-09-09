namespace Ticketing.MapDefinition.Application.Abstractions;

/// <summary>
/// Application service contract dùng bởi module khác (vd Catalog) để đọc thông tin
/// section trong sơ đồ ghế (MapDefinition) — read-only, KHÔNG JOIN trực tiếp.
/// <para>
/// Catalog tham chiếu interface này (qua project reference tới Ticketing.MapDefinition)
/// và gọi qua DI. MapDefinitionModuleExtensions đăng ký implementation cụ thể.
/// </para>
/// </summary>
public interface ISeatMapReader
{
    /// <summary>
    /// Số ghế thực tế của một section. Trả null nếu section không tồn tại
    /// hoặc chưa được định nghĩa capacity (map chưa publish).
    /// </summary>
    Task<int?> GetSectionCapacityAsync(Guid sectionId, CancellationToken cancellationToken = default);

    Task<Guid?> GetSectionVenueIdAsync(Guid sectionId, CancellationToken cancellationToken = default)
        => Task.FromResult<Guid?>(null);
}
