using Ticketing.Catalog.Domain.Enums;

namespace Ticketing.Catalog.Domain.Entities;

/// <summary>
/// Một suất diễn của Event. Thuộc duy nhất 1 Event.
/// StartAt/EndAt phải nằm trong khoảng thời gian của Event.
/// </summary>
public class Show
{
    public Guid Id { get; private set; }
    public Guid EventId { get; private set; }
    public DateTime StartAt { get; private set; }
    public DateTime EndAt { get; private set; }
    public ShowStatus Status { get; private set; }
    public Guid? MapVersionId { get; private set; }
    public int ConfigRevision { get; private set; } = 1;
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    private readonly List<TicketType> _ticketTypes = new();
    public IReadOnlyList<TicketType> TicketTypes => _ticketTypes.AsReadOnly();

    private Show() { }

    public static Show Create(
        Guid eventId,
        DateTime startAt,
        DateTime endAt,
        DateTime eventStartAt,
        DateTime eventEndAt,
        DateTime? now = null,
        Guid? id = null)
    {
        var utcNow = (now ?? DateTime.UtcNow).ToUniversalTime();
        if (endAt <= startAt)
        {
            throw new ArgumentException("Show EndAt must be after StartAt.", nameof(endAt));
        }

        if (startAt < eventStartAt || endAt > eventEndAt)
        {
            throw new ArgumentException("Show time window must be within the event time window.", nameof(startAt));
        }

        return new Show
        {
            Id = id ?? Guid.NewGuid(),
            EventId = eventId,
            StartAt = startAt,
            EndAt = endAt,
            Status = ShowStatus.Scheduled,
            ConfigRevision = 1,
            CreatedAt = utcNow,
            UpdatedAt = utcNow
        };
    }

    /// <summary>
    /// Sửa thời gian bắt đầu và kết thúc của Show. Chỉ cho phép khi Show còn Scheduled.
    /// Thời gian phải nằm trong khung giờ của Event.
    /// </summary>
    public void UpdateSchedule(
        DateTime startAt,
        DateTime endAt,
        DateTime eventStartAt,
        DateTime eventEndAt,
        DateTime? now = null)
    {
        if (Status != ShowStatus.Scheduled)
        {
            throw new InvalidOperationException($"Cannot update schedule for show in status {Status}.");
        }

        if (endAt <= startAt)
        {
            throw new ArgumentException("Show EndAt must be after StartAt.", nameof(endAt));
        }

        if (startAt < eventStartAt || endAt > eventEndAt)
        {
            throw new ArgumentException("Show time window must be within the event time window.", nameof(startAt));
        }

        StartAt = startAt.ToUniversalTime();
        EndAt = endAt.ToUniversalTime();
        UpdatedAt = (now ?? DateTime.UtcNow).ToUniversalTime();
    }

    /// <summary>
    /// Tăng revision cấu hình của suất diễn khi lưu sơ đồ hoặc liên kết vé.
    /// </summary>
    public void IncrementConfigRevision(DateTime? now = null)
    {
        ConfigRevision++;
        UpdatedAt = (now ?? DateTime.UtcNow).ToUniversalTime();
    }

    /// <summary>
    /// Xóa một hạng vé khỏi Show khi Show còn Scheduled và vé chưa phát sinh bán.
    /// </summary>
    public void RemoveTicketType(Guid ticketTypeId, DateTime? now = null)
    {
        if (Status is ShowStatus.Cancelled or ShowStatus.Completed)
        {
            throw new InvalidOperationException("Cannot remove ticket type from a closed show.");
        }

        var ticket = _ticketTypes.FirstOrDefault(t => t.Id == ticketTypeId)
            ?? throw new InvalidOperationException($"Ticket type {ticketTypeId} not found in show.");
        if (ticket.Status != TicketTypeStatus.Scheduled)
        {
            throw new InvalidOperationException($"Cannot remove ticket type in status {ticket.Status}.");
        }

        _ticketTypes.Remove(ticket);
        UpdatedAt = (now ?? DateTime.UtcNow).ToUniversalTime();
    }

    /// <summary>
    /// Tạo TicketType cho Show này.
    /// </summary>
    public TicketType AddTicketType(
        Guid? seatMapSectionId,
        string name,
        decimal price,
        int capacity,
        int minPerOrder,
        int maxPerOrder,
        string? description,
        Guid? imageMediaId,
        DateTime saleStartAt,
        DateTime saleEndAt,
        DateTime? now = null,
        Guid? id = null,
        TicketSalesMode? salesMode = null,
        int? plannedCapacity = null)
    {
        if (Status is ShowStatus.Cancelled or ShowStatus.Completed)
        {
            throw new InvalidOperationException("Cannot add ticket types to a closed show.");
        }

        var ticketType = TicketType.Create(
            Id,
            seatMapSectionId,
            name,
            price,
            capacity,
            minPerOrder,
            maxPerOrder,
            description,
            imageMediaId,
            saleStartAt,
            saleEndAt,
            now,
            id,
            salesMode,
            plannedCapacity);
        _ticketTypes.Add(ticketType);
        UpdatedAt = (now ?? DateTime.UtcNow).ToUniversalTime();
        return ticketType;
    }

    public void AssignMapVersion(Guid mapVersionId, DateTime? now = null)
    {
        if (Status is ShowStatus.Cancelled or ShowStatus.Completed)
            throw new InvalidOperationException("Cannot assign a map version to a closed show.");
        MapVersionId = mapVersionId;
        UpdatedAt = (now ?? DateTime.UtcNow).ToUniversalTime();
    }

    public void ClearMapVersion(DateTime? now = null)
    {
        MapVersionId = null;
        UpdatedAt = (now ?? DateTime.UtcNow).ToUniversalTime();
    }

    /// <summary>
    /// Hủy Show — từ Scheduled | Ongoing.
    /// </summary>
    public void Cancel(DateTime? now = null)
    {
        if (Status is ShowStatus.Completed or ShowStatus.Cancelled)
        {
            throw new InvalidOperationException($"Cannot cancel show in status {Status}.");
        }

        Status = ShowStatus.Cancelled;
        UpdatedAt = (now ?? DateTime.UtcNow).ToUniversalTime();
    }

    /// <summary>
    /// Chuyển Scheduled → Ongoing khi tới StartAt (background job).
    /// </summary>
    public void MarkOngoing(DateTime? now = null)
    {
        if (Status != ShowStatus.Scheduled)
        {
            return;
        }

        Status = ShowStatus.Ongoing;
        UpdatedAt = (now ?? DateTime.UtcNow).ToUniversalTime();
    }

    /// <summary>
    /// Chuyển Ongoing → Completed khi qua EndAt (background job).
    /// Show chưa Ongoing không được nhảy thẳng sang Completed; Cancelled/Completed là no-op.
    /// </summary>
    public void MarkCompleted(DateTime? now = null)
    {
        if (Status != ShowStatus.Ongoing)
        {
            return;
        }

        Status = ShowStatus.Completed;
        UpdatedAt = (now ?? DateTime.UtcNow).ToUniversalTime();
    }
}
