using Ticketing.Core.Abstractions;

namespace Ticketing.Infrastructure.Services;

/// <summary>
/// Đọc flag từ <c>Features:{name}</c> mỗi lần hỏi. <see cref="IConfiguration"/> theo dõi thay đổi
/// của file cấu hình và biến môi trường lúc khởi động, nên bật/tắt có hiệu lực ở request kế tiếp
/// mà không cần build lại.
/// </summary>
public sealed class ConfigurationFeatureFlags(IConfiguration configuration) : IFeatureFlags
{
    public const string SectionName = "Features";

    public bool IsEnabled(string feature) =>
        bool.TryParse(configuration[$"{SectionName}:{feature}"], out var enabled) && enabled;
}
