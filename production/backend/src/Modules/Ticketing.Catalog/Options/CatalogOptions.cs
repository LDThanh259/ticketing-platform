namespace Ticketing.Catalog.Options;

/// <summary>
/// Cấu hình module Catalog. Section: "Catalog".
/// </summary>
public class CatalogOptions
{
    public const string SectionName = "Catalog";

    /// <summary>
    /// true = SubmitForReview tự động approve (Published ngay).
    /// false = chờ Admin duyệt thủ công (PendingReview giữ nguyên).
    /// </summary>
    public bool AutoApproveEvents { get; set; } = false;
}
