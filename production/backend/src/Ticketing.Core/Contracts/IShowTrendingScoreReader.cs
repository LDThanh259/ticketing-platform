namespace Ticketing.Core.Contracts;

/// <summary>
/// Điểm "xu hướng" (trending score) cho các show, tính từ dữ liệu bán vé thật của
/// Booking. Catalog cần điểm này để sắp xếp <c>sort=trending</c> cho danh sách sự
/// kiện công khai mà không đọc thẳng bảng order — cùng pattern với
/// <see cref="IEventTransactionProbe"/>: interface ở Core, Booking implement,
/// Catalog consume.
///
/// <para><b>Đơn vị trả về.</b> Mỗi mục là một show cùng điểm đã tính tại mốc
/// <c>asOfUtc</c> do caller truyền xuống (thường là "bây giờ"). Việc tính điểm nằm
/// ở Booking vì chỉ Booking biết trạng thái đơn hợp lệ và số vé trong từng đơn;
/// Catalog chỉ sắp xếp theo điểm và giữ nguyên thứ tự mặc định khi điểm bằng 0.</para>
///
/// <para><b>Point-in-time.</b> Chỉ các đơn đã trả tiền với <c>PaidAt &lt;= asOfUtc</c>
/// được tính. Nhờ vậy cùng một mốc thời gian luôn cho cùng một kết quả, kể cả khi
/// dữ liệu bán vé thay đổi sau đó — thứ tự trending có thể tái lập và kiểm chứng.</para>
///
/// <para><b>Fail-open có kiểm soát.</b> Implementation lỗi/timeout phải ném; phía
/// Catalog coi như không có điểm (mọi show bằng 0) và rơi về thứ tự mặc định,
/// không trả lỗi cho người dùng vì trending chỉ là sắp xếp, không phải dữ liệu.</para>
/// </summary>
public interface IShowTrendingScoreReader
{
    /// <summary>
    /// Điểm xu hướng theo show tại mốc <paramref name="asOfUtc"/>. Show không có
    /// trong kết quả được hiểu là điểm 0.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, double>> GetScoresAsync(
        IReadOnlyCollection<Guid> showIds,
        DateTime asOfUtc,
        CancellationToken cancellationToken = default);
}
