namespace Ticketing.Catalog.Domain.Entities;

public sealed class EventCategoryAssignment
{
    public Guid EventId { get; private set; }
    public Guid CategoryId { get; private set; }
    public Event Event { get; private set; } = null!;
    public EventCategory Category { get; private set; } = null!;

    private EventCategoryAssignment() { }

    public EventCategoryAssignment(Guid eventId, EventCategory category)
    {
        EventId = eventId;
        CategoryId = category.Id;
        Category = category;
    }
}
