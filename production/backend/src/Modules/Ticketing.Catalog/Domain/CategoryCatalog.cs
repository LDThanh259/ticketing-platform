namespace Ticketing.Catalog.Domain;

public sealed record CategoryDefinition(string Slug, string Name);

public static class CategoryCatalog
{
    public static IReadOnlyList<CategoryDefinition> All { get; } =
    [
        new("live-music", "Nhạc sống"),
        new("stage-art", "Sân khấu & Nghệ thuật"),
        new("sport", "Thể thao"),
        new("festival-market", "Lễ hội & Hội chợ"),
        new("exhibition", "Triển lãm"),
        new("food", "Ẩm thực"),
        new("family-kids", "Gia đình & Thiếu nhi"),
        new("workshop", "Hội thảo & Workshop"),
        new("travel-experience", "Tham quan & Trải nghiệm")
    ];

    public static bool IsValidSlug(string? slug)
        => !string.IsNullOrWhiteSpace(slug)
            && All.Any(category => category.Slug == slug.Trim().ToLowerInvariant());

    public static string? GetName(string? slug)
        => All.FirstOrDefault(item => item.Slug == slug?.Trim().ToLowerInvariant())?.Name;

    public static bool TryResolveSlug(string? value, out CategoryDefinition category)
    {
        var normalized = value?.Trim().ToLowerInvariant();
        category = All.FirstOrDefault(item => item.Slug == normalized)
            ?? All.FirstOrDefault(item => string.Equals(item.Name, value?.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? (normalized switch
            {
                "music" => All[0],
                "sport" => All[2],
                "art" => All[1],
                "workshop" or "hội thảo" => All[7],
                _ => null
            })!;
        return category is not null;
    }
}
