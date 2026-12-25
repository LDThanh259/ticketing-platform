namespace Ticketing.Core.Contracts.IntegrationEvents;

/// <summary>Event type cho nhân sự sự kiện và vòng đời thành viên BTC liên quan.</summary>
public static class EventMembershipEventTypes
{
    /// <summary>
    /// Quyền soát vé của một lần tham gia sự kiện thay đổi: bị thu hồi (thu hồi bản ghi, gỡ vai trò
    /// soát vé, rời BTC) hoặc đổi hạn. Admission thu hồi hoặc kẹp hạn các ca trỏ tới lần tham gia.
    /// </summary>
    public const string ScannerAccessChanged = "catalog.event_member.scanner_access_changed";

    /// <summary>Thành viên BTC chuyển sang <c>left</c>. Catalog kết thúc các phân công nội bộ.</summary>
    public const string OrganizationMemberLeft = "identity.organization_member.left";
}

/// <param name="ScannerActive">False: thu hồi mọi ca từ <paramref name="OccurredAt"/>. True: chỉ kẹp hạn theo <paramref name="ValidUntil"/>.</param>
/// <param name="ValidUntil">Hạn mới của lần tham gia; null là không giới hạn.</param>
public sealed record EventMemberScannerAccessChangedIntegrationEvent(
    Guid EventMemberId,
    Guid EventId,
    Guid UserId,
    bool ScannerActive,
    DateTime? ValidUntil,
    string Reason,
    DateTimeOffset OccurredAt);

public sealed record OrganizationMemberLeftIntegrationEvent(
    Guid OrganizationId,
    Guid UserId,
    int MembershipGeneration,
    Guid? ActorUserId,
    DateTimeOffset OccurredAt);
