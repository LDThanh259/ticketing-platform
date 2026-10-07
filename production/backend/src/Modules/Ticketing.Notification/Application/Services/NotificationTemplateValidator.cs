using System.Text.RegularExpressions;
using Ticketing.Core.Resources;

namespace Ticketing.Notification.Application.Services;

/// <summary>Một biến trong template chưa hợp lệ.</summary>
public sealed record TemplateVariableIssue(string Field, string Variable, string Message);

/// <summary>Kết quả validate một template theo notification key.</summary>
public sealed record TemplateValidationResult(bool IsValid, IReadOnlyList<TemplateVariableIssue> Issues)
{
    public static readonly TemplateValidationResult Ok = new(true, Array.Empty<TemplateVariableIssue>());
}

/// <summary>
/// Kiểm tra cú pháp <c>{{key}}</c> và tập biến của một notification key TRƯỚC khi lưu.
/// Nguồn sự thật của tập biến hợp lệ là <see cref="NotificationKeyCatalog"/>, không phải
/// danh sách người dùng tự nhập trong form.
/// </summary>
public static partial class NotificationTemplateValidator
{
    // Cú pháp hỗ trợ: {{ key }} — khoảng trắng thừa trong ngoặc được chấp nhận.
    [GeneratedRegex(@"\{\{\s*([A-Za-z0-9_.]+)\s*\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex VariableTokenRegex();

    // Dấu mở "{{" chưa đóng, hoặc nội dung giữa cặp ngoặc sai cú pháp.
    [GeneratedRegex(@"\{\{(?!\s*[A-Za-z0-9_.]+\s*\}\})", RegexOptions.CultureInvariant)]
    private static partial Regex MalformedTokenRegex();

    /// <summary>Các biến hợp lệ của key (rỗng nếu key không có trong catalog).</summary>
    public static IReadOnlyList<string> AllowedVariables(string notificationKey) =>
        NotificationKeyCatalog.Find(notificationKey)?.Variables ?? Array.Empty<string>();

    /// <summary>
    /// Validate nội dung của một template. Mỗi field được kiểm tra: cú pháp <c>{{key}}</c>
    /// và mọi biến dùng đều phải nằm trong tập khai báo của key.
    /// </summary>
    public static TemplateValidationResult Validate(
        string notificationKey,
        IReadOnlyDictionary<string, string?> fields)
    {
        var allowed = AllowedVariables(notificationKey);
        var allowedSet = new HashSet<string>(allowed, StringComparer.Ordinal);
        var issues = new List<TemplateVariableIssue>();

        foreach (var (field, value) in fields)
        {
            if (string.IsNullOrEmpty(value))
            {
                continue;
            }

            foreach (Match malformed in MalformedTokenRegex().Matches(value))
            {
                issues.Add(new TemplateVariableIssue(
                    field,
                    malformed.Value,
                    "Cú pháp {{...}} không hợp lệ."));
            }

            foreach (Match match in VariableTokenRegex().Matches(value))
            {
                var variable = match.Groups[1].Value;
                if (!allowedSet.Contains(variable))
                {
                    issues.Add(new TemplateVariableIssue(
                        field,
                        variable,
                        allowed.Count == 0
                            ? $"Key '{notificationKey}' không khai báo biến nào."
                            : $"Biến chưa khai báo. Biến hợp lệ: {string.Join(", ", allowed)}."));
                }
            }
        }

        return issues.Count == 0
            ? TemplateValidationResult.Ok
            : new TemplateValidationResult(false, issues);
    }

    /// <summary>
    /// Dựng bộ dữ liệu mẫu từ tập biến hợp lệ của key — dùng cho preview khi người quản
    /// trị chưa nhập giá trị. KHÔNG dùng tên hiển thị làm key.
    /// </summary>
    public static Dictionary<string, object> SampleData(string notificationKey) =>
        AllowedVariables(notificationKey).ToDictionary(
            variable => variable,
            variable => (object)(variable == "EventBannerUrl" ? string.Empty : variable),
            StringComparer.Ordinal);
}
