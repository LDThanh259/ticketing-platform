using Ticketing.Notification.Domain.Entities;
using Xunit;

namespace Ticketing.Notification.Tests.Domain;

/// <summary>
/// Claim nguyên tử + retry có backoff cho lịch gửi (P1).
///
/// <para>Trước khi sửa, worker đọc lịch Pending rồi gửi mà không khoá: nhiều replica cùng
/// nhặt một lịch và cùng tạo thông báo. Và một lần gửi hỏng là chuyển thẳng Failed, dù
/// provider thường chỉ hỏng tạm thời.</para>
/// </summary>
public sealed class ScheduledNotificationClaimTests
{
    private static ScheduledNotification CreateDue(DateTime now, int maxRetries = 3)
    {
        var template = NotificationTemplate.Create("t", "T");
        return ScheduledNotification.Create(
            Guid.NewGuid(), Guid.NewGuid(), new NotificationContent(),
            NotificationType.System, now.AddMinutes(-1), "UTC", maxRetries);
    }

    [Fact]
    public void Claim_SucceedsOnce_ThenRefuses()
    {
        var now = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var scheduled = CreateDue(now);

        Assert.True(scheduled.TryClaim(now));
        Assert.Equal(ScheduledNotificationStatus.Processing, scheduled.Status);

        // Worker thứ hai cùng lấy lịch này phải thua, không gửi trùng.
        Assert.False(scheduled.TryClaim(now));
    }

    [Fact]
    public void Claim_RefusesBeforeScheduledAt()
    {
        var now = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var template = NotificationTemplate.Create("t", "T");
        var scheduled = ScheduledNotification.Create(
            Guid.NewGuid(), Guid.NewGuid(), new NotificationContent(),
            NotificationType.System, now.AddHours(1), "UTC", 3);

        Assert.False(scheduled.TryClaim(now));
        Assert.Equal(ScheduledNotificationStatus.Pending, scheduled.Status);
    }

    [Fact]
    public void FailedAttempt_ReturnsToPending_WithBackoff()
    {
        var now = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var scheduled = CreateDue(now);
        scheduled.TryClaim(now);

        var hasRetry = scheduled.RecordFailedAttempt(now);

        Assert.True(hasRetry);
        Assert.Equal(ScheduledNotificationStatus.Pending, scheduled.Status);
        Assert.Equal(1, scheduled.RetryCount);
        Assert.True(scheduled.NextAttemptAtUtc() > now);
    }

    [Fact]
    public void Backoff_Grows_AndIsCapped()
    {
        var now = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var scheduled = CreateDue(now, maxRetries: 10);

        var delays = new List<TimeSpan>();
        for (var i = 0; i < 5; i++)
        {
            scheduled.RecordFailedAttempt(now);
            delays.Add(scheduled.NextAttemptAtUtc()!.Value - now);
        }

        // Luỹ thừa: 1, 2, 4, 8, 16 phút.
        Assert.Equal(TimeSpan.FromMinutes(1), delays[0]);
        Assert.Equal(TimeSpan.FromMinutes(2), delays[1]);
        Assert.Equal(TimeSpan.FromMinutes(4), delays[2]);

        // Trần 30 phút: không để lịch nằm im quá lâu rồi bị bỏ qua tới đợt deploy sau.
        Assert.All(delays, d => Assert.True(d <= TimeSpan.FromMinutes(30)));
    }

    [Fact]
    public void RetriesAreBounded_ThenFailPermanently()
    {
        var now = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var scheduled = CreateDue(now, maxRetries: 2);

        Assert.True(scheduled.RecordFailedAttempt(now));   // lần 1
        Assert.True(scheduled.RecordFailedAttempt(now));   // lần 2
        Assert.False(scheduled.RecordFailedAttempt(now));  // hết lượt

        Assert.Equal(ScheduledNotificationStatus.Failed, scheduled.Status);
    }

    [Fact]
    public void RetryState_RoundTripsThroughTheJsonColumn()
    {
        // Data lưu trong jsonb, đọc lại có thể là JsonElement thay vì DateTime/int gốc.
        var now = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var scheduled = CreateDue(now);
        scheduled.RecordFailedAttempt(now);

        var json = System.Text.Json.JsonSerializer.Serialize(scheduled.Data);
        var restored = System.Text.Json.JsonSerializer
            .Deserialize<Dictionary<string, object>>(json)!;

        var reread = ScheduledNotification.Create(
            scheduled.UserId, scheduled.TemplateId, scheduled.Content, scheduled.Type,
            scheduled.ScheduledAt, "UTC", scheduled.MaxRetries, restored);

        Assert.Equal(1, reread.RetryCount);
        Assert.NotNull(reread.NextAttemptAtUtc());
    }

    [Fact]
    public void ClaimedSchedule_IsNotCancelled_ByLateCancel()
    {
        var now = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var scheduled = CreateDue(now);
        scheduled.TryClaim(now);

        // Cancel chỉ áp dụng cho Pending — lịch đang gửi không bị huỷ nửa chừng.
        Assert.False(scheduled.Cancel());
        Assert.Equal(ScheduledNotificationStatus.Processing, scheduled.Status);
    }
}
