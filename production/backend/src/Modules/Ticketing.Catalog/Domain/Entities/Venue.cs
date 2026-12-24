using Ticketing.Catalog.Domain;

namespace Ticketing.Catalog.Domain.Entities;

/// <summary>
/// Địa điểm tổ chức sự kiện (offline). Một Venue có thể có nhiều Event.
/// Aggregate root riêng, không chứa Event list (chỉ tham chiếu qua Event.VenueId).
/// </summary>
public class Venue
{
    public Guid Id { get; private set; }
    public Guid? OrganizerId { get; private set; }
    public Guid OrganizationId { get; private set; }
    public string Name { get; private set; } = null!;
    public string? Province { get; private set; }
    public string? District { get; private set; }
    public string? Ward { get; private set; }
    public string? AddressDetail { get; private set; }

    /// <summary>Múi giờ IANA của địa điểm; sự kiện mới tại đây kế thừa giá trị này.</summary>
    public string TimeZone { get; private set; } = EventTimeZone.Default;
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    private Venue() { }

    public static Venue Create(
        string name,
        string? province,
        string? district,
        string? ward,
        string? addressDetail,
        Guid organizerId = default,
        Guid organizationId = default,
        Guid? id = null,
        string? timeZone = null)
    {
        var now = DateTime.UtcNow;
        return new Venue
        {
            Id = id ?? Guid.NewGuid(),
            OrganizerId = organizerId,
            OrganizationId = organizationId,
            Name = name,
            Province = province,
            District = district,
            Ward = ward,
            AddressDetail = addressDetail,
            TimeZone = EventTimeZone.Resolve(timeZone),
            CreatedAt = now,
            UpdatedAt = now
        };
    }

    public void Update(
        string name,
        string? province,
        string? district,
        string? ward,
        string? addressDetail,
        string? timeZone = null)
    {
        Name = name;
        Province = province;
        District = district;
        Ward = ward;
        AddressDetail = addressDetail;
        // null = giữ nguyên, để client cũ không gửi trường này không làm mất giá trị đã lưu.
        if (timeZone is not null) TimeZone = EventTimeZone.Resolve(timeZone);
        UpdatedAt = DateTime.UtcNow;
    }
}
