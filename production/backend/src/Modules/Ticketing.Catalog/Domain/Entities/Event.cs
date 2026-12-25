using Ganss.Xss;
using Ticketing.Catalog.Domain;
using Ticketing.Catalog.Domain.Events;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Core.Money;

namespace Ticketing.Catalog.Domain.Entities;

/// <summary>
/// Event là aggregate root của Catalog module.
/// Quản lý lifecycle: Draft → PendingReview → Published → Completed | Cancelled.
/// <para>
/// Invariants:
/// 1. Show phải thuộc duy nhất 1 Event; Show.StartAt/EndAt nằm trong Event.StartAt/EndAt.
/// 2. Bắt buộc có ít nhất 1 banner media trước khi SubmitForReview.
/// 3. Publish chỉ khi tất cả TicketType đã khai báo capacity đầy đủ (capacity &gt; 0).
/// 4. BannerMediaId tham chiếu lỏng tới Media module (không FK xuyên module).
/// 5. Một Event có đúng MỘT <see cref="Currency"/> cho mọi hạng vé; đổi currency chỉ
///    được phép khi sự kiện chưa có giao dịch (kiểm ở application handler vì Booking
///    giữ order, Catalog không đọc được bảng đó).
/// </para>
/// </summary>
public class Event
{
    public Guid Id { get; private set; }
    public string Title { get; private set; } = null!;
    public string? Description { get; private set; }
    public string? Category { get; private set; }
    public EventMode Mode { get; private set; }

    /// <summary>Nullable nếu Online; bắt buộc khi Offline.</summary>
    public Guid? VenueId { get; private set; }
    public string? VenueName { get; private set; }
    public string? VenueProvince { get; private set; }
    public string? VenueDistrict { get; private set; }
    public string? VenueWard { get; private set; }
    public string? VenueAddressDetail { get; private set; }

    public void CaptureVenueDetails(Venue? venue)
    {
        if (venue is null || VenueName is not null) return;
        if (VenueId != venue.Id)
            throw new ArgumentException("Venue must match the event venue.", nameof(venue));
        VenueName = venue.Name;
        VenueProvince = venue.Province;
        VenueDistrict = venue.District;
        VenueWard = venue.Ward;
        VenueAddressDetail = venue.AddressDetail;
    }

    public void UpdateVenueDetails(string name, string? province, string? district, string? ward, string? addressDetail)
    {
        EnsureDraft();
        if (Mode != EventMode.Offline || VenueId is null)
            throw new ArgumentException("Only offline events can have venue details.");
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 300
            || province?.Length > 100 || district?.Length > 100 || ward?.Length > 100 || addressDetail?.Length > 500)
            throw new ArgumentException("Venue name is required and venue details must stay within their length limits.");
        VenueName = name.Trim();
        VenueProvince = province?.Trim();
        VenueDistrict = district?.Trim();
        VenueWard = ward?.Trim();
        VenueAddressDetail = addressDetail?.Trim();
    }

    /// <summary>Tham chiếu lỏng tới Media module — bắt buộc trước khi Publish.</summary>
    public Guid? BannerMediaId { get; private set; }

    /// <summary>Banner mobile (ảnh dọc) — tham chiếu lỏng tới Media module.</summary>
    public Guid? BannerMobileMediaId { get; private set; }

    /// <summary>Hình thức nhận vé: E-Ticket | Paper-Ticket.</summary>
    public string? DeliveryMode { get; private set; }

    /// <summary>Chính sách hoàn trả: No-Refund | Refundable.</summary>
    public string? RefundPolicy { get; private set; }

    /// <summary>Tên người liên hệ hỗ trợ.</summary>
    public string? SupportContactName { get; private set; }

    /// <summary>Số điện thoại liên hệ hỗ trợ.</summary>
    public string? SupportContactPhone { get; private set; }

    /// <summary>Từ khóa SEO.</summary>
    public string? SeoKeywords { get; private set; }

    /// <summary>Tên ngân hàng nhận thanh toán.</summary>
    public string? BankName { get; private set; }

    /// <summary>Số tài khoản ngân hàng.</summary>
    public string? BankAccountNumber { get; private set; }

    /// <summary>Chủ tài khoản ngân hàng.</summary>
    public string? BankAccountHolder { get; private set; }

    /// <summary>Chi nhánh ngân hàng.</summary>
    public string? BankBranch { get; private set; }

    /// <summary>Tên ban tổ chức — được lưu từ wizard tạo sự kiện.</summary>
    public string? OrganizerName { get; private set; }
    /// <summary>Mô tả ngắn về ban tổ chức.</summary>
    public string? OrganizerInfo { get; private set; }
    /// <summary>Logo ban tổ chức — tham chiếu tới Media module.</summary>
    public Guid? OrganizerLogoMediaId { get; private set; }

    /// <summary>
    /// Tiền tệ của TOÀN BỘ giá vé của sự kiện (ISO 4217). Một sự kiện chỉ có đúng một
    /// currency — TicketType KHÔNG tự mang currency, nên "hai hạng vé khác currency" là
    /// điều không thể biểu diễn, không phải thứ phải validate.
    ///
    /// <para>Null/blank khi tạo = <see cref="CurrencyCatalog.DefaultCode"/> (USD).
    /// Event cũ giữ nguyên currency đã lưu, gồm cả VND.</para>
    /// </summary>
    public string Currency { get; private set; } = CurrencyCatalog.DefaultCode;

    /// <summary>
    /// Múi giờ IANA để hiển thị giờ diễn và chia ngày báo cáo. Mặc định lấy từ địa điểm khi tạo;
    /// ban tổ chức ghi đè được (sự kiện online, hoặc địa điểm khai sai múi giờ).
    /// </summary>
    public string TimeZone { get; private set; } = EventTimeZone.Default;

    public Guid OrganizerId { get; private set; }
    public Guid OrganizationId { get; private set; }
    public DateTime StartAt { get; private set; }
    public DateTime EndAt { get; private set; }
    public EventStatus Status { get; private set; }
    public bool IsFeatured { get; private set; }
    public DateTime? ApprovedAt { get; private set; }
    public string? CancelReason { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    private readonly List<Show> _shows = new();
    public IReadOnlyList<Show> Shows => _shows.AsReadOnly();
    private readonly List<EventCategoryAssignment> _categoryAssignments = new();
    public IReadOnlyList<EventCategoryAssignment> CategoryAssignments => _categoryAssignments.AsReadOnly();

    public void SetCategories(IEnumerable<EventCategory> categories)
    {
        _categoryAssignments.Clear();
        foreach (var category in categories.DistinctBy(category => category.Id))
            _categoryAssignments.Add(new EventCategoryAssignment(Id, category));
    }

    private static string? Sanitize(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
            return html;

        var sanitizer = new HtmlSanitizer();
        sanitizer.AllowedTags.Clear();
        foreach (var tag in new[] { "p", "br", "strong", "em", "u", "ul", "ol", "li", "a", "span", "div", "b", "i" })
        {
            sanitizer.AllowedTags.Add(tag);
        }

        sanitizer.AllowedAttributes.Clear();
        foreach (var attribute in new[] { "href", "title", "target", "rel" })
        {
            sanitizer.AllowedAttributes.Add(attribute);
        }

        sanitizer.AllowedSchemes.Clear();
        foreach (var scheme in new[] { "http", "https", "mailto" })
        {
            sanitizer.AllowedSchemes.Add(scheme);
        }

        var sanitized = sanitizer.Sanitize(html);
        if (sanitized.Length > 4000)
            throw new ArgumentException("Event description must be at most 4000 characters after HTML sanitization.", nameof(html));
        return sanitized;
    }

    private Event() { }

    /// <summary>
    /// null/blank = mặc định USD. Mã không nằm trong danh sách cho phép thì ném
    /// ArgumentException để tầng trên đổi thành ValidationException — không lặng lẽ
    /// thay bằng mặc định, vì làm vậy là ghi sai tiền tệ vào một sự kiện đã chọn.
    /// </summary>
    private static string ResolveCurrency(string? currency)
    {
        if (string.IsNullOrWhiteSpace(currency))
            return CurrencyCatalog.DefaultCode;

        return CurrencyCatalog.Find(currency)?.Code
            ?? throw new ArgumentException(
                $"Currency {currency} is not supported. Allowed: {string.Join(", ", CurrencyCatalog.Supported.Select(c => c.Code))}.",
                nameof(currency));
    }

    public static Event Create(
        string title,
        string? description,
        string? category,
        EventMode mode,
        Guid? venueId,
        Guid? bannerMediaId,
        Guid? bannerMobileMediaId,
        string? deliveryMode,
        string? refundPolicy,
        string? supportContactName,
        string? supportContactPhone,
        string? seoKeywords,
        string? bankName,
        string? bankAccountNumber,
        string? bankAccountHolder,
        string? bankBranch,
        string? organizerName,
        string? organizerInfo,
        Guid? organizerLogoMediaId,
        Guid organizerId,
        DateTime startAt,
        DateTime endAt,
        DateTime? now = null,
        bool isFeatured = false,
        Guid organizationId = default,
        Guid? id = null,
        string? currency = null)
    {
        var utcNow = (now ?? DateTime.UtcNow).ToUniversalTime();
        if (string.IsNullOrWhiteSpace(title))
        {
            throw new ArgumentException("Event title is required.", nameof(title));
        }

        if (endAt <= startAt)
        {
            throw new ArgumentException("Event EndAt must be after StartAt.", nameof(endAt));
        }

        if (mode == EventMode.Offline && venueId is null)
        {
            throw new ArgumentException(@"Offline event requires a venue.", nameof(venueId));
        }

        return new Event
        {
            Id = id ?? Guid.NewGuid(),
            Title = title.Trim(),
            Description = Sanitize(description),
            Category = category?.Trim(),
            Mode = mode,
            VenueId = venueId,
            BannerMediaId = bannerMediaId,
            BannerMobileMediaId = bannerMobileMediaId,
            DeliveryMode = deliveryMode,
            RefundPolicy = refundPolicy,
            SupportContactName = supportContactName,
            SupportContactPhone = supportContactPhone,
            SeoKeywords = seoKeywords,
            BankName = bankName,
            BankAccountNumber = bankAccountNumber,
            BankAccountHolder = bankAccountHolder,
            BankBranch = bankBranch,
            OrganizerName = organizerName,
            OrganizerInfo = organizerInfo,
            OrganizerLogoMediaId = organizerLogoMediaId,
            Currency = ResolveCurrency(currency),
            OrganizerId = organizerId,
            OrganizationId = organizationId,
            StartAt = startAt,
            EndAt = endAt,
            Status = EventStatus.Draft,
            IsFeatured = isFeatured,
            CreatedAt = utcNow,
            UpdatedAt = utcNow
        };
    }

    /// <summary>
    /// Copies active event setup into a new draft. Closed ticket types are omitted because
    /// their released seat allocations cannot be restored. Media IDs are omitted because
    /// Catalog media assets are owned by exactly one event.
    /// </summary>
    /// <summary>Đặt múi giờ; null/blank = giữ nguyên. Không ràng buộc trạng thái vì không đổi dữ liệu UTC.</summary>
    public void SetTimeZone(string? timeZone)
    {
        if (string.IsNullOrWhiteSpace(timeZone)) return;
        TimeZone = EventTimeZone.Resolve(timeZone);
    }

    public Event DuplicateDraft(DateTime? now = null)
    {
        const string suffix = " (Bản sao)";
        var title = Title.Length + suffix.Length <= 300 ? Title : Title[..(300 - suffix.Length)];
        var duplicate = Create(
            title + suffix,
            Description,
            Category,
            Mode,
            VenueId,
            bannerMediaId: null,
            bannerMobileMediaId: null,
            deliveryMode: DeliveryMode,
            refundPolicy: RefundPolicy,
            supportContactName: SupportContactName,
            supportContactPhone: SupportContactPhone,
            seoKeywords: SeoKeywords,
            bankName: BankName,
            bankAccountNumber: BankAccountNumber,
            bankAccountHolder: BankAccountHolder,
            bankBranch: BankBranch,
            organizerName: OrganizerName,
            organizerInfo: OrganizerInfo,
            organizerLogoMediaId: null,
            organizerId: OrganizerId,
            startAt: StartAt,
            endAt: EndAt,
            now: now,
            organizationId: OrganizationId,
            currency: Currency);

        duplicate.SetCategories(_categoryAssignments.Select(assignment => assignment.Category));
        duplicate.VenueName = VenueName;
        duplicate.VenueProvince = VenueProvince;
        duplicate.VenueDistrict = VenueDistrict;
        duplicate.VenueWard = VenueWard;
        duplicate.VenueAddressDetail = VenueAddressDetail;
        duplicate.TimeZone = TimeZone;
        foreach (var sourceShow in _shows)
        {
            var show = duplicate.AddShow(sourceShow.StartAt, sourceShow.EndAt, now);

            foreach (var sourceTicket in sourceShow.TicketTypes
                         .Where(ticket => ticket.Status != TicketTypeStatus.Closed))
            {
                var duplicatedTicket = show.AddTicketType(
                    seatMapSectionId: sourceTicket.SeatMapSectionId,
                    name: sourceTicket.Name,
                    price: sourceTicket.Price,
                    capacity: sourceTicket.Capacity,
                    minPerOrder: sourceTicket.MinPerOrder,
                    maxPerOrder: sourceTicket.MaxPerOrder,
                    description: sourceTicket.Description,
                    imageMediaId: null,
                    saleStartAt: sourceTicket.SaleStartAt,
                    saleEndAt: sourceTicket.SaleEndAt,
                    now: now,
                    salesMode: sourceTicket.SalesMode,
                    plannedCapacity: sourceTicket.PlannedCapacity);
                duplicatedTicket.ReplaceSeatAllocations(
                    sourceTicket.SeatAllocations.Select(allocation => allocation.SeatDefinitionId),
                    now,
                    incrementRevision: false);
            }
        }

        return duplicate;
    }

    /// <summary>
    /// Sửa thông tin Event — chỉ cho phép khi còn Draft.
    /// </summary>
    public void UpdateDetails(
        string title,
        string? description,
        string? category,
        EventMode mode,
        Guid? venueId,
        Guid? bannerMediaId,
        Guid? bannerMobileMediaId,
        string? deliveryMode,
        string? refundPolicy,
        string? supportContactName,
        string? supportContactPhone,
        string? seoKeywords,
        string? bankName,
        string? bankAccountNumber,
        string? bankAccountHolder,
        string? bankBranch,
        string? organizerName,
        string? organizerInfo,
        Guid? organizerLogoMediaId,
        DateTime startAt,
        DateTime endAt,
        DateTime? now = null,
        bool isFeatured = false,
        string? currency = null)
    {
        EnsureDraft();
        if (string.IsNullOrWhiteSpace(title))
        {
            throw new ArgumentException("Event title is required.", nameof(title));
        }

        if (endAt <= startAt)
        {
            throw new ArgumentException("Event EndAt must be after StartAt.", nameof(endAt));
        }

        if (mode == EventMode.Offline && venueId is null)
        {
            throw new ArgumentException("Offline event requires a venue.", nameof(venueId));
        }

        // null/blank = giữ nguyên currency hiện tại. Đổi currency là đổi đơn vị của
        // mọi TicketType.Price đã khai báo, nên handler phải chặn khi sự kiện đã có
        // giao dịch TRƯỚC khi gọi vào đây.
        var resolvedCurrency = string.IsNullOrWhiteSpace(currency) ? Currency : ResolveCurrency(currency);
        var sanitizedDescription = Sanitize(description);

        if (Mode != mode || VenueId != venueId)
        {
            VenueName = null;
            VenueProvince = null;
            VenueDistrict = null;
            VenueWard = null;
            VenueAddressDetail = null;
            foreach (var show in _shows)
                show.ClearMapVersion(now);
        }

        Title = title.Trim();
        Description = sanitizedDescription;
        Category = category?.Trim();
        Mode = mode;
        VenueId = venueId;
        BannerMediaId = bannerMediaId;
        BannerMobileMediaId = bannerMobileMediaId;
        DeliveryMode = deliveryMode;
        RefundPolicy = refundPolicy;
        SupportContactName = supportContactName;
        SupportContactPhone = supportContactPhone;
        SeoKeywords = seoKeywords;
        BankName = bankName;
        BankAccountNumber = bankAccountNumber;
        BankAccountHolder = bankAccountHolder;
        BankBranch = bankBranch;
        OrganizerName = organizerName;
        OrganizerInfo = organizerInfo;
        OrganizerLogoMediaId = organizerLogoMediaId;
        Currency = resolvedCurrency;
        StartAt = startAt;
        EndAt = endAt;
        IsFeatured = isFeatured;
        UpdatedAt = (now ?? DateTime.UtcNow).ToUniversalTime();
    }

    /// <summary>Đổi riêng tài khoản nhận tiền (quyền event.payout.update); như UpdateDetails, chỉ khi còn Nháp.</summary>
    public void UpdatePayoutAccount(
        string? bankName, string? bankAccountNumber, string? bankAccountHolder, string? bankBranch, DateTime? now = null)
    {
        if (Status != EventStatus.Draft)
            throw new InvalidOperationException("Only draft events can change the payout account.");
        // Giới hạn trùng cột DB (CatalogDbContext) để lỗi là 400 thay vì lỗi lưu.
        BankName = Normalize(bankName, 200, nameof(bankName));
        BankAccountNumber = Normalize(bankAccountNumber, 100, nameof(bankAccountNumber));
        BankAccountHolder = Normalize(bankAccountHolder, 300, nameof(bankAccountHolder));
        BankBranch = Normalize(bankBranch, 300, nameof(bankBranch));
        UpdatedAt = (now ?? DateTime.UtcNow).ToUniversalTime();

        static string? Normalize(string? value, int max, string name)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var trimmed = value.Trim();
            if (trimmed.Length > max) throw new ArgumentException($"{name} must be at most {max} characters.", name);
            return trimmed;
        }
    }

    /// <summary>
    /// Thêm Show — chỉ khi Event còn Draft, và thời gian phải nằm trong khoảng Event.
    /// </summary>
    public Show AddShow(DateTime startAt, DateTime endAt, DateTime? now = null, Guid? id = null)
    {
        EnsureDraft();
        var show = Show.Create(Id, startAt, endAt, StartAt, EndAt, now, id);
        _shows.Add(show);
        UpdatedAt = (now ?? DateTime.UtcNow).ToUniversalTime();
        return show;
    }

    /// <summary>
    /// Xóa một Show khỏi Event — chỉ cho phép khi Event còn Draft và Show chưa phát sinh bán.
    /// </summary>
    public void RemoveShow(Guid showId, DateTime? now = null)
    {
        EnsureDraft();
        var show = _shows.FirstOrDefault(s => s.Id == showId)
            ?? throw new InvalidOperationException($"Show {showId} not found in event.");
        if (show.Status != ShowStatus.Scheduled)
            throw new InvalidOperationException($"Cannot remove show in status {show.Status}.");
        _shows.Remove(show);
        UpdatedAt = (now ?? DateTime.UtcNow).ToUniversalTime();
    }

    /// <summary>
    /// Chuyển Draft → PendingReview (và auto-approve nếu được bật trong cấu hình server).
    /// Validate: có banner + ≥1 Show + mọi TicketType có capacity &gt; 0.
    /// </summary>
    public void SubmitForReview(bool autoApprove = true, DateTime? now = null)
    {
        EnsureDraft();

        if (BannerMediaId is null)
        {
            throw new InvalidOperationException("Event requires a banner media before review.");
        }

        var activeShows = _shows.Where(s => s.Status is not (ShowStatus.Cancelled or ShowStatus.Completed)).ToList();
        if (activeShows.Count == 0)
        {
            throw new InvalidOperationException("Event requires at least one non-closed show before review.");
        }

        if (activeShows.Any(s => s.TicketTypes.Count == 0))
        {
            throw new InvalidOperationException("Every active show requires at least one ticket type before review.");
        }

        if (activeShows.SelectMany(s => s.TicketTypes).Any(t => t.Capacity <= 0))
        {
            throw new InvalidOperationException("Every ticket type must declare capacity greater than zero before review.");
        }

        if (activeShows.SelectMany(s => s.TicketTypes)
                .Where(t => t.Status != TicketTypeStatus.Closed)
                .Any(t => t.SalesMode == TicketSalesMode.Unconfigured))
        {
            throw new InvalidOperationException("Every active ticket type must be configured before review.");
        }



        var utcNow = (now ?? DateTime.UtcNow).ToUniversalTime();
        Status = EventStatus.PendingReview;
        UpdatedAt = utcNow;

        if (autoApprove)
        {
            Approve(utcNow);
        }
    }

    /// <summary>
    /// PendingReview → Published. Phát EventPublishedDomainEvent.
    /// </summary>
    public void Approve(DateTime? now = null)
    {
        if (Status is not (EventStatus.Draft or EventStatus.PendingReview))
        {
            throw new InvalidOperationException($"Cannot approve event in status {Status}.");
        }

        // Suất có thể bị hủy giữa lúc submit và lúc duyệt. Không publish một event
        // không còn suất bán được — payload khi đó rỗng và không có gì để provision.
        var activeShows = _shows.Where(s => s.Status is not (ShowStatus.Cancelled or ShowStatus.Completed)).ToList();
        if (activeShows.Count == 0)
        {
            throw new InvalidOperationException("Event requires at least one non-closed show before approval.");
        }

        if (activeShows.SelectMany(s => s.TicketTypes)
                .Where(t => t.Status != TicketTypeStatus.Closed)
                .Any(t => t.SalesMode == TicketSalesMode.Unconfigured))
        {
            throw new InvalidOperationException("Every active ticket type must be configured before approval.");
        }



        var utcNow = (now ?? DateTime.UtcNow).ToUniversalTime();
        Status = EventStatus.Published;
        ApprovedAt = utcNow;
        UpdatedAt = utcNow;
    }

    /// <summary>
    /// Đánh dấu sự kiện nổi bật (lên slide trang chủ / section "Sự kiện đặc biệt")
    /// hoặc bỏ đánh dấu. Chỉ có tác dụng hiển thị danh sách công khai — không đổi
    /// trạng thái vòng đời nào.
    /// </summary>
    public void SetFeatured(bool featured)
    {
        IsFeatured = featured;
    }

    public void RejectReview(string reason, DateTime? now = null)
    {
        if (Status != EventStatus.PendingReview)
            throw new InvalidOperationException($"Cannot reject event in status {Status}.");
        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("Review rejection reason is required.", nameof(reason));
        Status = EventStatus.Draft;
        CancelReason = reason.Trim();
        UpdatedAt = (now ?? DateTime.UtcNow).ToUniversalTime();
    }

    /// <summary>
    /// Hủy Event — hợp lệ từ Draft | PendingReview | Published.
    /// </summary>
    public void Cancel(string reason, DateTime? now = null)
    {
        if (Status is EventStatus.Completed or EventStatus.Cancelled)
        {
            throw new InvalidOperationException($"Cannot cancel event in status {Status}.");
        }

        CancelReason = reason;
        Status = EventStatus.Cancelled;
        UpdatedAt = (now ?? DateTime.UtcNow).ToUniversalTime();
    }

    /// <summary>
    /// Đánh dấu Completed khi show cuối cùng kết thúc.
    /// Invariant: mọi show phải Completed | Cancelled — aggregate không được biểu diễn
    /// "event đã xong" khi còn suất chưa kết thúc.
    /// </summary>
    public void MarkCompleted(DateTime? now = null)
    {
        if (Status != EventStatus.Published)
        {
            throw new InvalidOperationException($"Cannot complete event in status {Status}.");
        }

        if (_shows.Any(show => show.Status is not (ShowStatus.Completed or ShowStatus.Cancelled)))
        {
            throw new InvalidOperationException("Cannot complete event while a show is still open.");
        }

        Status = EventStatus.Completed;
        UpdatedAt = (now ?? DateTime.UtcNow).ToUniversalTime();
    }

    private void EnsureDraft()
    {
        if (Status != EventStatus.Draft)
        {
            throw new InvalidOperationException($"Event can only be modified in Draft, current status is {Status}.");
        }
    }

}
