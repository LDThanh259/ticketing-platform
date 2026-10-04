namespace Ticketing.OrganizerCenter.Tests;

/// <summary>
/// Đồng hồ cố định. Tab `upcoming`/`past` phụ thuộc thời gian, nên test không được để
/// chạy theo đồng hồ thật — nếu không một test "sắp tới" sẽ hỏng đúng vào ngày nó được viết.
/// </summary>
internal sealed class FixedClock(DateTime utcNow) : global::Ticketing.Core.Abstractions.IDateTimeProvider
{
    public DateTime UtcNow { get; } = utcNow.ToUniversalTime();
    public DateTimeOffset UtcNowOffset { get; } = new(utcNow.ToUniversalTime());
}