namespace Ticketing.Core.Utilities;

public static class DateTimeUtils
{
    public static long ToUnixTimestampSeconds(DateTime dateTime) =>
        new DateTimeOffset(dateTime.ToUniversalTime()).ToUnixTimeSeconds();

    public static long ToUnixTimestampMilliseconds(DateTime dateTime) =>
        new DateTimeOffset(dateTime.ToUniversalTime()).ToUnixTimeMilliseconds();

    public static DateTime FromUnixTimestampSeconds(long seconds) =>
        DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime;

    public static DateTime FromUnixTimestampMilliseconds(long milliseconds) =>
        DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).UtcDateTime;
}
