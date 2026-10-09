using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Ticketing.Notification.Application.Interfaces;
using Ticketing.Notification.Domain.Entities;
using Ticketing.Notification.Infrastructure.Persistence;

namespace Ticketing.Notification.Tests.Fakes;

/// <summary>
/// Provider giả cho kịch bản "gửi hỏng" — đây là điều kiện mà toàn bộ thay đổi về
/// retry/DLQ nhắm tới. Trước khi sửa, lỗi ở đây bị nuốt và message vẫn được ACK.
/// </summary>
public abstract class FailingProvider
{
    private int _sendCount;

    public int SendCount => Volatile.Read(ref _sendCount);

    /// <summary>Số lần gửi thất bại trước khi bắt đầu trả về thành công.</summary>
    public int FailuresBeforeSuccess { get; init; }

    /// <summary>Bắt buộc hỏng vĩnh viễn.</summary>
    public bool AlwaysFail { get; init; }

    protected void RecordSend()
    {
        var attempt = Interlocked.Increment(ref _sendCount);

        if (AlwaysFail || attempt <= FailuresBeforeSuccess)
        {
            throw new InvalidOperationException("Provider unavailable (test).");
        }
    }
}

public sealed class FakeEmailService : FailingProvider, IEmailService
{
    public List<(string To, string Subject, string Body, List<EmailAttachment>? Attachments)> Sent { get; } = [];
    public List<string?> IdempotencyKeys { get; } = [];

    public Task SendEmailAsync(
        string to, string subject, string body,
        List<EmailAttachment>? attachments = null,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default)
    {
        RecordSend();
        Sent.Add((to, subject, body, attachments));
        IdempotencyKeys.Add(idempotencyKey);
        return Task.CompletedTask;
    }
}

public sealed class FakeSmsService : FailingProvider, ISmsService
{
    public Task SendSmsAsync(string phoneNumber, string message)
    {
        RecordSend();
        return Task.CompletedTask;
    }
}

public sealed class FakePushService : IPushNotificationService
{
    public Queue<PushNotificationResult> Results { get; } = new();

    public List<List<string>> SentTokenBatches { get; } = [];

    public Task<PushNotificationResult> SendAsync(
        List<string> tokens,
        string title,
        string body,
        IDictionary<string, string>? data = null,
        NotificationPriority priority = NotificationPriority.Normal,
        int ttlHours = 72,
        string? collapseKey = null)
    {
        SentTokenBatches.Add(tokens.ToList());
        return Task.FromResult(Results.Count > 0
            ? Results.Dequeue()
            : new PushNotificationResult
            {
                SuccessCount = tokens.Count,
                SuccessfulTokens = tokens.ToList()
            });
    }

    public Task SendNotificationAsync(
        string token,
        string title,
        string body,
        string? imageUrl = null,
        string? actionCode = null,
        Dictionary<string, string>? payload = null)
        => Task.CompletedTask;
}

public sealed class RecordingSignalRService : ISignalRNotificationService
{
    private readonly List<Guid> _sentTo = [];

    public IReadOnlyList<Guid> SentTo
    {
        get
        {
            lock (_sentTo)
            {
                return _sentTo.ToList();
            }
        }
    }

    public Task SendNotificationToUserAsync(Guid userId, object notification)
    {
        lock (_sentTo)
        {
            _sentTo.Add(userId);
        }

        return Task.CompletedTask;
    }

    public Task NotifyNotificationReadAsync(Guid userId, Guid notificationId) => Task.CompletedTask;
}

/// <summary>InMemory store cho NotificationDbContext, tách mỗi test một database riêng.</summary>
public static class TestDb
{
    /// <summary>
    /// Tên database là GUID, không dùng tên test: InMemory cache store theo tên trong suốt
    /// process, nên hai lần chạy cùng tên sẽ thấy dữ liệu của nhau và test fail theo thứ tự
    /// chạy — loại lỗi rất dễ tưởng là bug sản phẩm.
    /// </summary>
    public static NotificationDbContext Create(string? label = null)
    {
        var name = $"notification-{label}-{Guid.NewGuid():N}";
        var options = new DbContextOptionsBuilder<NotificationDbContext>()
            .UseInMemoryDatabase(name)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        return new NotificationDbContext(options);
    }
}
