using Ticketing.Notification.Application.Services;
using Ticketing.Notification.Domain.Entities;
using Ticketing.Notification.Infrastructure.Persistence;
using Ticketing.Notification.Tests.Fakes;

namespace Ticketing.Notification.Tests.Fakes;

/// <summary>Bộ ghép NotificationService với các phụ thuộc giả, dùng chung cho nhiều test.</summary>
public sealed class NotificationServiceHarness
{
    public required NotificationDbContext Context { get; init; }

    public FakeEmailService Email { get; init; } = new();

    public FakeSmsService Sms { get; init; } = new();

    public RecordingSignalRService SignalR { get; init; } = new();

    public FakePushService Push { get; init; } = new();

    public FakeTemplateResolver Resolver { get; init; } = null!;

    public FixedClock Clock { get; init; } = new();

    public NotificationService Service { get; init; } = null!;

    public static NotificationServiceHarness Create(
        NotificationDbContext context,
        NotificationTemplate? template = null,
        FakeEmailService? email = null,
        FakeSmsService? sms = null,
        INotificationTemplateResolver? templateResolver = null)
    {
        var emailService = email ?? new FakeEmailService();
        var smsService = sms ?? new FakeSmsService();
        var signalR = new RecordingSignalRService();
        var push = new FakePushService();
        var clock = new FixedClock();

        var resolver = templateResolver as FakeTemplateResolver ?? new FakeTemplateResolver(template);
        var service = new NotificationService(
            context,
            clock,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<NotificationService>.Instance,
            new FakeTemplateService(template),
            templateResolver ?? resolver,
            new FakeTemplateRenderer(),
            new AllowAllPreferenceService(),
            emailService,
            smsService,
            push,
            signalR);

        return new NotificationServiceHarness
        {
            Context = context,
            Email = emailService,
            Sms = smsService,
            SignalR = signalR,
            Push = push,
            Resolver = resolver,
            Clock = clock,
            Service = service
        };
    }
}

public sealed class FixedClock(DateTime? now = null) : Core.Abstractions.IDateTimeProvider
{
    public DateTime UtcNow { get; set; } = now ?? new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public DateTimeOffset UtcNowOffset => new(UtcNow, TimeSpan.Zero);
}

public sealed class FakeTemplateService(NotificationTemplate? template) : ITemplateService
{
    public Task<NotificationTemplate?> GetTemplateAsync(string templateCode)
        => Task.FromResult(template);

    public Task<NotificationTemplate?> GetByIdAsync(Guid templateId)
        => Task.FromResult(template);
}

public sealed class FakeTemplateResolver(NotificationTemplate? template) : INotificationTemplateResolver
{
    public bool Suppressed { get; set; }

    public Task<NotificationTemplateResolution> ResolveAsync(
        string notificationKey, Guid? eventId, CancellationToken cancellationToken = default)
        => Task.FromResult(Suppressed
            ? NotificationTemplateResolution.SuppressedByConfig
            : template is null
            ? NotificationTemplateResolution.None
            : NotificationTemplateResolution.FromTemplate(
                template, NotificationTemplateSource.System));
}

public sealed class FakeTemplateRenderer : ITemplateRenderingService
{
    public Task<NotificationContent> RenderAsync(
        NotificationTemplate template, Dictionary<string, object> data)
        => Task.FromResult(new NotificationContent
        {
            PushTitle = "Tiêu đề",
            PushContent = "Nội dung",
            EmailSubject = "Chủ đề",
            EmailBody = "Nội dung email",
            SmsContent = "Nội dung sms"
        });
}

public sealed class AllowAllPreferenceService : IUserPreferenceService
{
    public Task<UserNotificationPreference> GetPreferenceAsync(Guid userId, NotificationType type)
        => Task.FromResult(UserNotificationPreference.Create(userId, type));

    public Task UpdatePreferenceAsync(
        Guid userId, NotificationType type, bool? enableApp, bool? enableWeb, bool? enableEmail)
        => Task.CompletedTask;

    public Task<bool> IsChannelEnabledAsync(Guid userId, NotificationType type, NotificationChannel channel)
        => Task.FromResult(true);
}
