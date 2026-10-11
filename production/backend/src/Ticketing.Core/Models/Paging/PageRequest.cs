namespace Ticketing.Core.Models.Paging;

/// <summary>
/// Chuẩn hoá tham số phân trang trước khi đưa vào <c>Skip</c>/<c>Take</c>.
///
/// <para><b>Vì sao cần.</b> Tham số <c>page</c>/<c>pageSize</c> từ query string không kiểm
/// soát được. Đưa thẳng vào <c>Skip((page - 1) * pageSize)</c> và <c>Take(pageSize)</c> thì:</para>
/// <list type="bullet">
/// <item><c>pageSize</c> âm hoặc bằng 0 → <c>Take</c> âm ném lỗi runtime ở tầng provider;</item>
/// <item><c>pageSize</c> khổng lồ → một request kéo về gần như toàn bộ bảng;</item>
/// <item><c>(page - 1) * pageSize</c> tràn số với giá trị cực lớn → offset âm/tính sai,
/// lệch dữ liệu trả về.</item>
/// </list>
///
/// <para>Giá trị ngoài khoảng được kẹp về biên thay vì trả lỗi: đây là tham số tiện ích của
/// client, kẹp cho một trang còn hữu ích hơn là trả 400 cho một tham số quá tay.</para>
/// </summary>
public readonly record struct PageRequest(int Page, int PageSize)
{
    /// <summary>Số bản ghi tối đa cho một lần gọi.</summary>
    public const int DefaultPageSize = 20;

    /// <summary>Trần cứng — chặn một request kéo về toàn bộ bảng.</summary>
    public const int MaxPageSize = 100;

    /// <summary>Chuẩn hoá giá trị đầu vào từ query string về khoảng hợp lệ.</summary>
    public static PageRequest From(int? page, int? pageSize)
    {
        var normalizedPage = page is > 0 ? page.Value : 1;
        var normalizedSize = pageSize switch
        {
            null or <= 0 => DefaultPageSize,
            > MaxPageSize => MaxPageSize,
            _ => pageSize.Value
        };

        return new PageRequest(normalizedPage, normalizedSize);
    }

    /// <summary>Số bản ghi bị bỏ qua, đã chặn tràn số.</summary>
    public int Skip => (int)Math.Min((long)(Page - 1) * PageSize, int.MaxValue);
}