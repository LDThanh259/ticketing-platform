namespace Ticketing.Core.Contracts.EventAccess;

/// <summary>
/// Năm vai trò cố định của nhân sự sự kiện. Database giới hạn bằng check constraint cùng danh
/// sách này. Một người được kiêm nhiều vai trò trên cùng sự kiện.
/// </summary>
public static class EventRoleCodes
{
    public const string Manager = "event_manager";
    public const string Sales = "event_sales";
    public const string Accountant = "event_accountant";
    public const string GateManager = "event_gate_manager";
    public const string Scanner = "event_scanner";

    public static IReadOnlyList<string> All { get; } = [Manager, Sales, Accountant, GateManager, Scanner];

    /// <summary>
    /// Vai trò được phép gán ở Đợt 1. Ba vai trò còn lại mở ở Đợt 2, sau khi dữ liệu tài chính
    /// đã được tách theo vai trò.
    /// </summary>
    public static IReadOnlyList<string> Assignable { get; } = [Manager, Scanner];

    public static bool IsKnown(string role) => All.Contains(role, StringComparer.Ordinal);

    public static bool IsAssignable(string role) => Assignable.Contains(role, StringComparer.Ordinal);

    /// <summary>Biểu thức check constraint dùng chung cho các bảng có cột <c>role_code</c>.</summary>
    public static string CheckConstraintSql(string column) =>
        $"{column} IN ({string.Join(", ", All.Select(role => $"'{role}'"))})";
}
