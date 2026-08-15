namespace Ticketing.Core.Extensions;

public static class DateTimeExtensions
{
    public static DateTime StartOfDayUtc(this DateTime dateTime) =>
        new(dateTime.Year, dateTime.Month, dateTime.Day, 0, 0, 0, DateTimeKind.Utc);

    public static DateTime EndOfDayUtc(this DateTime dateTime) =>
        new(dateTime.Year, dateTime.Month, dateTime.Day, 23, 59, 59, 999, DateTimeKind.Utc);

    public static string ToIso8601String(this DateTime dateTime) =>
        dateTime.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
}
