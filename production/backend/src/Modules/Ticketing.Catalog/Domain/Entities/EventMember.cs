using Ticketing.Core.Contracts.EventAccess;

namespace Ticketing.Catalog.Domain.Entities;

/// <summary>Nguồn của một lần tham gia sự kiện. Cố định từ lúc tạo, không bao giờ đổi.</summary>
public static class EventMemberSources
{
    /// <summary>Thành viên BTC được phân công trực tiếp; hiệu lực gắn với lần tham gia tổ chức.</summary>
    public const string Internal = "internal";

    /// <summary>Người được mời qua email (Đợt 2); không phụ thuộc tư cách thành viên BTC.</summary>
    public const string External = "external";
}

/// <summary>Lý do một lần tham gia kết thúc.</summary>
public static class EventMemberRevokeReasons
{
    public const string Manual = "manual";
    public const string Expired = "expired";
    public const string OrganizationLeft = "org_left";
    public const string Replaced = "replaced";
    public const string RoleRemoved = "role_removed";

    public static IReadOnlyList<string> All { get; } = [Manual, Expired, OrganizationLeft, Replaced, RoleRemoved];
}

/// <summary>
/// Một lần tham gia sự kiện của một người. Thu hồi rồi cấp lại thì tạo bản ghi mới để giữ lịch
/// sử; mỗi <c>(event_id, user_id)</c> chỉ có một bản ghi chưa thu hồi.
///
/// <para>Bản ghi chưa thu hồi vẫn có thể không có hiệu lực: quá hạn, hoặc với nguồn nội bộ thì
/// thành viên BTC đang tạm ngưng, đã rời, hay đã quay lại ở lần tham gia khác
/// (<see cref="OrganizationMembershipGeneration"/> lệch). Hiệu lực được tính lúc kiểm tra quyền.</para>
/// </summary>
public sealed class EventMember
{
    private readonly List<EventMemberRole> _roles = [];

    private EventMember() { }

    public Guid Id { get; private set; }
    public Guid EventId { get; private set; }
    public Guid UserId { get; private set; }
    public string Source { get; private set; } = null!;
    /// <summary>Bắt buộc khi nguồn nội bộ; null khi nguồn bên ngoài.</summary>
    public int? OrganizationMembershipGeneration { get; private set; }
    public Guid? InvitationId { get; private set; }
    public Guid AssignedBy { get; private set; }
    public DateTime JoinedAt { get; private set; }
    public DateTime? ExpiresAt { get; private set; }
    public DateTime? RevokedAt { get; private set; }
    public Guid? RevokedBy { get; private set; }
    public string? RevokeReason { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }
    public int RowVersion { get; private set; }

    public IReadOnlyCollection<EventMemberRole> Roles => _roles;
    public Event Event { get; private set; } = null!;

    public bool IsRevoked => RevokedAt is not null;

    public bool IsExpired(DateTime now) => ExpiresAt is { } expiresAt && expiresAt <= now;

    public IReadOnlyList<string> RoleCodes =>
        _roles.Select(role => role.RoleCode).Order(StringComparer.Ordinal).ToArray();

    public static EventMember CreateInternal(
        Guid eventId,
        Guid userId,
        int organizationMembershipGeneration,
        IEnumerable<string> roles,
        DateTime? expiresAt,
        Guid assignedBy,
        DateTime now)
    {
        if (organizationMembershipGeneration < 1)
            throw new ArgumentOutOfRangeException(nameof(organizationMembershipGeneration));
        var member = new EventMember
        {
            Id = Guid.NewGuid(),
            EventId = eventId,
            UserId = userId,
            Source = EventMemberSources.Internal,
            OrganizationMembershipGeneration = organizationMembershipGeneration,
            AssignedBy = assignedBy,
            JoinedAt = now,
            ExpiresAt = expiresAt,
            CreatedAt = now,
            UpdatedAt = now,
            RowVersion = 1
        };
        member.ReplaceRoles(roles, assignedBy, now);
        return member;
    }

    /// <summary>
    /// Thay toàn bộ vai trò. Trả về tập vai trò đã bị gỡ để người gọi xử lý hệ quả, ví dụ thu hồi
    /// ca trực khi gỡ <see cref="EventRoleCodes.Scanner"/>.
    /// </summary>
    public IReadOnlyList<string> ReplaceRoles(IEnumerable<string> roles, Guid actorId, DateTime now)
    {
        var requested = roles.Distinct(StringComparer.Ordinal).ToArray();
        if (requested.Length == 0) throw new ArgumentException("At least one role is required.", nameof(roles));
        foreach (var role in requested)
            if (!EventRoleCodes.IsKnown(role)) throw new ArgumentException($"Unknown event role '{role}'.", nameof(roles));

        var removed = _roles.Where(role => !requested.Contains(role.RoleCode, StringComparer.Ordinal)).ToArray();
        foreach (var role in removed) _roles.Remove(role);
        foreach (var role in requested)
            if (_roles.All(existing => existing.RoleCode != role))
                _roles.Add(EventMemberRole.Create(Id, role, actorId, now));
        return removed.Select(role => role.RoleCode).ToArray();
    }

    /// <summary>
    /// Kết thúc bản ghi này với lý do <see cref="EventMemberRevokeReasons.RoleRemoved"/> và tạo bản
    /// ghi kế tiếp cùng nguồn, cùng lần tham gia BTC, với vai trò mới. Dùng khi gỡ
    /// <see cref="EventRoleCodes.Scanner"/>: bản ghi cũ giữ nguyên vai trò làm lịch sử, nên lượt quét
    /// offline trước lúc gỡ vẫn xét được; ca trực cấp theo bản ghi cũ không áp được lên bản ghi mới.
    /// Người gọi phải lưu bản ghi cũ trước khi thêm bản ghi mới (chỉ mục duy nhất trên bản ghi chưa thu hồi).
    /// </summary>
    public EventMember Succeed(IEnumerable<string> roles, DateTime? expiresAt, Guid actorId, DateTime now)
    {
        if (IsRevoked) throw new InvalidOperationException("A revoked event member cannot be succeeded.");
        Revoke(EventMemberRevokeReasons.RoleRemoved, actorId, now);
        var next = new EventMember
        {
            Id = Guid.NewGuid(),
            EventId = EventId,
            UserId = UserId,
            Source = Source,
            OrganizationMembershipGeneration = OrganizationMembershipGeneration,
            InvitationId = InvitationId,
            AssignedBy = actorId,
            JoinedAt = now,
            ExpiresAt = expiresAt,
            CreatedAt = now,
            UpdatedAt = now,
            RowVersion = 1
        };
        next.ReplaceRoles(roles, actorId, now);
        return next;
    }

    public void SetExpiry(DateTime? expiresAt, DateTime now)
    {
        ExpiresAt = expiresAt;
        Touch(now);
    }

    public void Revoke(string reason, Guid? actorId, DateTime now)
    {
        if (IsRevoked) return;
        if (!EventMemberRevokeReasons.All.Contains(reason, StringComparer.Ordinal))
            throw new ArgumentException($"Unknown revoke reason '{reason}'.", nameof(reason));
        RevokedAt = now;
        RevokedBy = actorId;
        RevokeReason = reason;
        Touch(now);
    }

    /// <summary>
    /// Bản ghi đã kết thúc muộn hơn <paramref name="at"/> (ví dụ bị thay khi phân công lại trước khi
    /// tin rời BTC được xử lý): lùi mốc kết thúc về <paramref name="at"/>, giữ lý do cũ.
    /// </summary>
    /// <returns>True khi mốc thay đổi.</returns>
    public bool EndNoLaterThan(DateTime at, DateTime now)
    {
        if (RevokedAt is not DateTime ended || ended <= at) return false;
        RevokedAt = at;
        Touch(now);
        return true;
    }

    /// <summary>Đánh dấu đã đổi; tăng <see cref="RowVersion"/> để phát hiện cập nhật đồng thời.</summary>
    public void Touch(DateTime now)
    {
        UpdatedAt = now;
        RowVersion++;
    }
}

/// <summary>Một vai trò của một lần tham gia sự kiện.</summary>
public sealed class EventMemberRole
{
    private EventMemberRole() { }

    public Guid EventMemberId { get; private set; }
    public string RoleCode { get; private set; } = null!;
    public Guid AssignedBy { get; private set; }
    public DateTime AssignedAt { get; private set; }

    internal static EventMemberRole Create(Guid eventMemberId, string roleCode, Guid assignedBy, DateTime now) =>
        new() { EventMemberId = eventMemberId, RoleCode = roleCode, AssignedBy = assignedBy, AssignedAt = now };
}
