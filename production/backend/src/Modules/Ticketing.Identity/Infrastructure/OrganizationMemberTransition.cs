namespace Ticketing.Identity.Infrastructure;

/// <summary>
/// Nơi duy nhất quyết định các cột đi kèm khi trạng thái thành viên BTC đổi. Mọi luồng thêm,
/// đổi trạng thái hay khôi phục chủ sở hữu đều đi qua đây, để không luồng nào quên:
///
/// <list type="bullet">
/// <item><c>membership_generation</c> tăng khi một thành viên đang <c>left</c> quay lại bất kỳ
/// trạng thái nào khác. Phân công sự kiện nội bộ ghi lại generation lúc cấp, nên phân công của lần
/// tham gia trước không tự có hiệu lực lại.</item>
/// <item><c>suspended_at</c> ghi lúc chuyển sang <c>suspended</c>, giữ nguyên khi vẫn đang tạm
/// ngưng, xóa khi chuyển trạng thái khác. Đồng bộ check-in offline dùng cột này để từ chối lượt
/// quét sau thời điểm tạm ngưng.</item>
/// </list>
/// </summary>
public static class OrganizationMemberTransition
{
    /// <summary>
    /// Mệnh đề <c>SET</c> cho <c>UPDATE organization_members</c> hoặc
    /// <c>ON CONFLICT ... DO UPDATE</c>. Trong cả hai, <c>organization_members.*</c> ở vế phải là
    /// giá trị cũ của dòng.
    /// </summary>
    /// <param name="statusSql">Biểu thức SQL của trạng thái mới, ví dụ <c>@status</c> hoặc <c>'active'</c>.</param>
    public static string SetClause(string statusSql) =>
        $"""
        status={statusSql},
        membership_generation=CASE WHEN organization_members.status='left' AND {statusSql}<>'left'
            THEN organization_members.membership_generation+1 ELSE organization_members.membership_generation END,
        suspended_at=CASE WHEN {statusSql}='suspended'
            THEN COALESCE(CASE WHEN organization_members.status='suspended' THEN organization_members.suspended_at END, now())
            ELSE NULL END,
        updated_at=now(),
        row_version=organization_members.row_version+1
        """;

    /// <summary>Giá trị <c>suspended_at</c> cho dòng mới chèn.</summary>
    public static string InsertSuspendedAtSql(string statusSql) =>
        $"CASE WHEN {statusSql}='suspended' THEN now() END";

    /// <summary>Bản InMemory của <see cref="SetClause"/>.</summary>
    public static InMemoryRbacStore.OrganizationMemberRow Apply(
        InMemoryRbacStore.OrganizationMemberRow current, string status, DateTime now) =>
        current with
        {
            Status = status,
            MembershipGeneration = current.Status == "left" && status != "left"
                ? current.MembershipGeneration + 1
                : current.MembershipGeneration,
            SuspendedAt = status == "suspended"
                ? current.Status == "suspended" ? current.SuspendedAt ?? now : now
                : null,
            UpdatedAt = now,
            RowVersion = current.RowVersion + 1
        };

    /// <summary>Dòng InMemory mới cho thành viên chưa từng tham gia tổ chức.</summary>
    public static InMemoryRbacStore.OrganizationMemberRow New(Guid orgId, Guid userId, string status, DateTime now) =>
        new(Guid.NewGuid(), orgId, userId, status, now, now, 1, 1, status == "suspended" ? now : null);
}
