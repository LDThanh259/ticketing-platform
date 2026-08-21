namespace Ticketing.Catalog.Domain.Enums;

/// <summary>
/// Vòng đời của một Event.
/// Draft → PendingReview → Published → Completed
/// Draft | PendingReview | Published → Cancelled
/// </summary>
public enum EventStatus
{
    Draft = 0,
    PendingReview = 1,
    Published = 2,
    Completed = 3,
    Cancelled = 4
}

/// <summary>
/// Vòng đời của một Show.
/// Scheduled → Ongoing → Completed
/// Scheduled | Ongoing → Cancelled
/// </summary>
public enum ShowStatus
{
    Scheduled = 0,
    Ongoing = 1,
    Completed = 2,
    Cancelled = 3
}

/// <summary>
/// Vòng đời của một TicketType.
/// Scheduled → OnSale → SoldOut | Closed
/// </summary>
public enum TicketTypeStatus
{
    Scheduled = 0,
    OnSale = 1,
    SoldOut = 2,
    Closed = 3
}

/// <summary>
/// Hình thức tổ chức sự kiện.
/// </summary>
public enum EventMode
{
    Offline = 0,
    Online = 1
}