namespace Ticketing.Catalog.Domain.Entities;

public sealed class EventCategory
{
    public Guid Id { get; private set; }
    public string Slug { get; private set; } = null!;
    public string Name { get; private set; } = null!;
    public bool IsActive { get; private set; }
    public int SortOrder { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    private EventCategory() { }

    public static EventCategory Create(string slug, string name, int sortOrder, DateTime? now = null)
    {
        var timestamp = (now ?? DateTime.UtcNow).ToUniversalTime();
        return new EventCategory
        {
            Id = Guid.NewGuid(),
            Slug = slug,
            Name = name,
            IsActive = true,
            SortOrder = sortOrder,
            CreatedAt = timestamp,
            UpdatedAt = timestamp
        };
    }
}
