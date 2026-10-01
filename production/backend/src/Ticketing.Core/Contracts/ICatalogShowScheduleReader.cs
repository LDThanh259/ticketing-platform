namespace Ticketing.Core.Contracts;

/// <summary>Lịch diễn của một show, đọc qua contract từ Catalog.</summary>
/// <param name="StartAt">Bắt đầu show.</param>
/// <param name="EndAt">Kết thúc show — cơ sở tính hạn token vé (D5: hết show + 24h).</param>
/// <param name="IsCancelled">Show đã bị huỷ hay chưa.</param>
public sealed record ShowScheduleDto(DateTime StartAt, DateTime EndAt, bool IsCancelled);

/// <summary>
/// Catalog → Ticketing: lịch show. Contract riêng khỏi <see cref="ICatalogShowMapReader"/> vì
/// map version chụp lúc mua và lịch show phục vụ hai mục đích khác nhau; gộp chung sẽ khiến
/// một contract phải trả về thứ không cần thiết.
///
/// <para>Ticketing chỉ đọc lịch để tính hạn token; KHÔNG đọc DbContext của Catalog.</para>
/// </summary>
public interface ICatalogShowScheduleReader
{
    /// <summary>Lịch show, hoặc <c>null</c> khi show không tồn tại.</summary>
    Task<ShowScheduleDto?> GetScheduleAsync(Guid showId, CancellationToken cancellationToken = default);
}