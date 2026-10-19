using Ticketing.Catalog.Domain.Enums;

namespace Ticketing.Catalog.Domain.Entities;

/// <summary>
/// Loại vé bán cho một Show.
/// <para>
/// - SeatMapSectionId null = General Admission (GA), chỉ quản lý số lượng (capacity).
/// - SeatMapSectionId có giá trị = Reserved Seating hoặc GA section.
///   Ghế cụ thể cho reserved seating nằm trong SeatAllocations.
/// - Capacity phải dương; có thể chỉnh trong Draft/PendingReview qua
///   SetCapacityBeforePublish, sau đó bất biến khi event publish.
/// </para>
/// </summary>
public class TicketType
{
    private readonly List<TicketTypeSeatAllocation> _seatAllocations = [];

    public Guid Id { get; private set; }
    public Guid ShowId { get; private set; }

    /// <summary>null = GA; có giá trị = Reserved Seating (tham chiếu lỏng tới MapDefinition section).</summary>
    public Guid? SeatMapSectionId { get; private set; }
    public IReadOnlyList<TicketTypeSeatAllocation> SeatAllocations => _seatAllocations.AsReadOnly();

    public string Name { get; private set; } = null!;
    public decimal Price { get; private set; }
    public int Capacity { get; private set; }
    public int MinPerOrder { get; private set; }
    public int MaxPerOrder { get; private set; }

    /// <summary>Mô tả chi tiết về loại vé (đặc quyền, lưu ý...).</summary>
    public string? Description { get; private set; }

    /// <summary>Hình ảnh minh họa cho loại vé — tham chiếu tới Media module.</summary>
    public Guid? ImageMediaId { get; private set; }

    public DateTime SaleStartAt { get; private set; }
    public DateTime SaleEndAt { get; private set; }
    public TicketTypeStatus Status { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }
    /// <summary>Monotonic draft mutation token exposed to clients.</summary>
    public int Revision { get; private set; } = 1;

    private TicketType() { }

    public static TicketType Create(
        Guid showId,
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
        Guid? id = null)
    {
        var utcNow = (now ?? DateTime.UtcNow).ToUniversalTime();
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Ticket type name is required.", nameof(name));
        }

        if (price < 0)
        {
            throw new ArgumentException("Ticket type price cannot be negative.", nameof(price));
        }

        if (capacity < 0)
        {
            throw new ArgumentException("Ticket type capacity cannot be negative.", nameof(capacity));
        }

        if (minPerOrder < 1)
        {
            throw new ArgumentException("MinPerOrder must be at least 1.", nameof(minPerOrder));
        }

        if (maxPerOrder < minPerOrder)
        {
            throw new ArgumentException("MaxPerOrder must be greater than or equal to MinPerOrder.", nameof(maxPerOrder));
        }

        if (saleEndAt <= saleStartAt)
        {
            throw new ArgumentException("SaleEndAt must be after SaleStartAt.", nameof(saleEndAt));
        }

        var status = saleStartAt > utcNow ? TicketTypeStatus.Scheduled : TicketTypeStatus.OnSale;
        return new TicketType
        {
            Id = id ?? Guid.NewGuid(),
            ShowId = showId,
            SeatMapSectionId = seatMapSectionId,
            Name = name.Trim(),
            Price = price,
            Capacity = capacity,
            MinPerOrder = minPerOrder,
            MaxPerOrder = maxPerOrder,
            Description = description,
            ImageMediaId = imageMediaId,
            SaleStartAt = saleStartAt,
            SaleEndAt = saleEndAt,
            Status = status,
            CreatedAt = utcNow,
            UpdatedAt = utcNow
        };
    }

    private void Touch(DateTime? now = null)
    {
        UpdatedAt = (now ?? DateTime.UtcNow).ToUniversalTime();
        Revision++;
    }

    /// <summary>
    /// Đóng bán sớm. Không có method sửa capacity — theo quyết định (5).
    /// </summary>
    public void Close(DateTime? now = null)
    {
        if (Status != TicketTypeStatus.Closed)
        {
            Status = TicketTypeStatus.Closed;
            Touch(now);
        }

        ReplaceSeatAllocations([], incrementRevision: false);
    }

    /// <summary>
    /// Gắn/bỏ liên kết khu vực sơ đồ ghế (Reserved Seating ↔ GA) — dùng bởi
    /// Map Editor khi organizer liên kết khu vực với hạng vé ngay lúc vẽ sơ đồ.
    /// Chỉ hợp lệ khi sự kiện còn Draft/PendingReview (handler kiểm tra).
    /// </summary>
    public void RelinkSeatMap(Guid? seatMapSectionId, DateTime? now = null)
    {
        if (Status == TicketTypeStatus.Closed)
        {
            throw new InvalidOperationException("Cannot relink seat map section on a closed ticket type.");
        }

        SeatMapSectionId = seatMapSectionId;
        Touch(now);
    }

    /// <summary>
    /// Điều chỉnh capacity khi sự kiện CHƯA xuất bản (Draft/PendingReview) —
    /// phục vụ auto-validate số ghế khu vực ↔ capacity hạng vé sau khi chỉnh
    /// sơ đồ (xóa/thêm ghế). Sau publish vẫn IMMUTABLE.
    /// </summary>
    public void SetCapacityBeforePublish(int capacity, DateTime? now = null)
    {
        if (capacity < 0)
        {
            throw new ArgumentException("Ticket type capacity cannot be negative.", nameof(capacity));
        }

        Capacity = capacity;
        Touch(now);
    }

    /// <summary>Edits descriptive and sale fields while the owning event is a draft.</summary>
    public void UpdateDetailsBeforePublish(
        string name,
        decimal price,
        int minPerOrder,
        int maxPerOrder,
        string? description,
        Guid? imageMediaId,
        DateTime saleStartAt,
        DateTime saleEndAt,
        DateTime? now = null)
    {
        if (Status == TicketTypeStatus.Closed)
            throw new InvalidOperationException("Cannot update a closed ticket type.");
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Ticket type name is required.", nameof(name));
        if (price < 0)
            throw new ArgumentException("Ticket type price cannot be negative.", nameof(price));
        if (minPerOrder < 1)
            throw new ArgumentException("MinPerOrder must be at least 1.", nameof(minPerOrder));
        if (maxPerOrder < minPerOrder)
            throw new ArgumentException("MaxPerOrder must be greater than or equal to MinPerOrder.", nameof(maxPerOrder));
        if (saleEndAt <= saleStartAt)
            throw new ArgumentException("SaleEndAt must be after SaleStartAt.", nameof(saleEndAt));

        var utcNow = (now ?? DateTime.UtcNow).ToUniversalTime();
        Name = name.Trim();
        Price = price;
        MinPerOrder = minPerOrder;
        MaxPerOrder = maxPerOrder;
        Description = description;
        ImageMediaId = imageMediaId;
        SaleStartAt = saleStartAt.ToUniversalTime();
        SaleEndAt = saleEndAt.ToUniversalTime();
        if (Status is TicketTypeStatus.Scheduled or TicketTypeStatus.OnSale)
            Status = SaleStartAt > utcNow ? TicketTypeStatus.Scheduled : TicketTypeStatus.OnSale;
        Touch(utcNow);
    }

    public void ReplaceSeatAllocations(IEnumerable<Guid> seatDefinitionIds, DateTime? now = null, bool incrementRevision = true)
    {
        ArgumentNullException.ThrowIfNull(seatDefinitionIds);
        var ids = seatDefinitionIds.ToArray();
        if (ids.Any(id => id == Guid.Empty) || ids.Distinct().Count() != ids.Length)
            throw new ArgumentException("Seat allocations must contain unique, non-empty seat IDs.", nameof(seatDefinitionIds));
        if (SeatMapSectionId is null && ids.Length > 0)
            throw new ArgumentException("A ticket type without a map section cannot allocate reserved seats.", nameof(seatDefinitionIds));

        var nextIds = ids.ToHashSet();
        if (_seatAllocations.Count == nextIds.Count &&
            _seatAllocations.All(allocation => nextIds.Contains(allocation.SeatDefinitionId))) return;

        _seatAllocations.RemoveAll(allocation => !nextIds.Contains(allocation.SeatDefinitionId));
        var currentIds = _seatAllocations.Select(allocation => allocation.SeatDefinitionId).ToHashSet();
        _seatAllocations.AddRange(ids
            .Where(id => !currentIds.Contains(id))
            .Select(id => new TicketTypeSeatAllocation(ShowId, Id, id)));
        if (incrementRevision) Touch(now);
    }

    /// <summary>
    /// Đánh dấu SoldOut khi Inventory báo hết chỗ (nhận qua event, Catalog không tự đếm).
    /// </summary>
    public void MarkSoldOut(DateTime? now = null)
    {
        if (Status == TicketTypeStatus.Closed)
        {
            return;
        }

        Status = TicketTypeStatus.SoldOut;
        Touch(now);
    }

    /// <summary>
    /// Chuyển Scheduled → OnSale khi tới SaleStartAt (background job).
    /// </summary>
    public void MarkOnSale(DateTime? now = null)
    {
        if (Status != TicketTypeStatus.Scheduled)
        {
            return;
        }

        Status = TicketTypeStatus.OnSale;
        Touch(now);
    }
}
