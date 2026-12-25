namespace Ticketing.Core.Abstractions;

/// <summary>
/// Feature flag đọc từ cấu hình <c>Features:{name}</c>, đổi được khi đang chạy mà không cần build
/// lại. Mặc định tắt khi chưa cấu hình.
/// </summary>
public interface IFeatureFlags
{
    bool IsEnabled(string feature);
}

/// <summary>Tên các feature flag đang dùng.</summary>
public static class FeatureNames
{
    /// <summary>
    /// Phân quyền theo nhân sự sự kiện. Tắt: quay về điều kiện người tạo sự kiện cũ. Các quyết định
    /// thu hồi đã ghi vẫn có hiệu lực vì được ghi thẳng vào bảng ca trực.
    /// </summary>
    public const string EventMembershipV1 = "EventMembershipV1";
}
