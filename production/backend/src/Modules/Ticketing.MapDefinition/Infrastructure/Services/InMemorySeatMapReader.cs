using System.Collections.Concurrent;
using Ticketing.MapDefinition.Application.Abstractions;

namespace Ticketing.MapDefinition.Infrastructure.Services;

/// <summary>
/// Implementation tạm của <see cref="ISeatMapReader"/> cho giai đoạn Catalog MVP —
/// lưu section capacity trong bộ nhớ, seed từ config (MapDefinition:SectionCapacities).
/// <para>
/// Khi MapDefinition có schema thật (sprint map editor), thay bằng implementation
/// đọc từ MapDefinitionDbContext. Interface KHÔNG đổi — Catalog không bị ảnh hưởng.
/// </para>
/// </summary>
public sealed class InMemorySeatMapReader : ISeatMapReader
{
    private readonly ConcurrentDictionary<Guid, int> _capacities = new();

    public InMemorySeatMapReader(IConfiguration configuration)
    {
        var section = configuration.GetSection("MapDefinition:SectionCapacities");
        foreach (var child in section.GetChildren())
        {
            if (Guid.TryParse(child.Key, out var sectionId)
                && int.TryParse(child.Value, out var capacity))
            {
                _capacities[sectionId] = capacity;
            }
        }
    }

    public Task<int?> GetSectionCapacityAsync(Guid sectionId, CancellationToken cancellationToken = default)
        => Task.FromResult(_capacities.TryGetValue(sectionId, out var capacity) ? capacity : (int?)null);

    /// <summary>Helper cho test/integration: ghi trực tiếp capacity cho section.</summary>
    public void SeedSection(Guid sectionId, int capacity) => _capacities[sectionId] = capacity;
}