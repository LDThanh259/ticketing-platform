using Microsoft.EntityFrameworkCore;
using Ticketing.Notification.Api.Hubs;
using Ticketing.Notification.Api.Services;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Core.Contracts.IntegrationEvents;
using Ticketing.Notification.Application;
using Ticketing.Notification.Application.Interfaces;
using Ticketing.Notification.Application.Services;
using Ticketing.Notification.Infrastructure.Email;
using Ticketing.Notification.Infrastructure.Persistence;
using Ticketing.Notification.Infrastructure.PushNotification;
using Ticketing.Notification.Infrastructure.Sms;
using Ticketing.Notification.Workers;

namespace Ticketing.Notification;

/// <summary>
/// Composition root cho Ticketing.Notification.
/// Đăng ký DbContext, các channel services (Email/SMS/FCM/SignalR),
/// application services và background workers của module.
/// </summary>
public static class NotificationModuleExtensions
{
    public static IServiceCollection AddNotificationModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // Persistence — chỉ đăng ký Postgres khi có connection string
        var postgresConnection = configuration.GetConnectionString("Postgres");
        var hasPostgres = !string.IsNullOrWhiteSpace(postgresConnection);

        services.AddDbContext<NotificationDbContext>(options =>
        {
            if (hasPostgres)
            {
                options.UseNpgsql(postgresConnection);
            }
            else
            {
                // Fallback InMemory khi không cấu hình Postgres
                // (chỉ dùng cho dev / test; dữ liệu sẽ mất khi restart)
                options.UseInMemoryDatabase("notification_inmemory");
            }
        });
        services.AddScoped<INotificationDbContext>(sp =>
            sp.GetRequiredService<NotificationDbContext>());

        // Channel configuration
        services.Configure<EmailConfiguration>(configuration.GetSection("Notification:Email"));
        services.AddSingleton<EmailSendPacer>(sp => new EmailSendPacer(
            sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<EmailConfiguration>>().Value.MaxSendsPerSecond));
        services.Configure<TelegramConfiguration>(configuration.GetSection("Notification:Telegram"));
        services.Configure<FirebaseConfiguration>(configuration.GetSection("Notification:Firebase"));

        // Outbound channel services
        services.AddHttpClient<IEmailService, EmailService>();
        services.AddHttpClient<ISmsService, SmsService>();
        services.AddSingleton<IFcmService, FcmService>();
        services.AddSingleton<IPushNotificationService>(sp => sp.GetRequiredService<IFcmService>());

        // Real-time notifications (SignalR)
        services.AddSignalR();
        services.AddSingleton<ISignalRNotificationService, SignalRNotificationService>();

        // Application services
        services.AddScoped<ITemplateService, TemplateService>();
        services.AddScoped<INotificationTemplateResolver, NotificationTemplateResolver>();
        services.AddScoped<INotificationConfigService, NotificationConfigService>();
        services.AddScoped<ITemplateRenderingService, TemplateRenderingService>();
        services.AddScoped<IUserPreferenceService, UserPreferenceService>();
        services.AddScoped<INotificationService, NotificationService>();
        // Phạm vi đọc của màn hình quản trị dùng chung cho list + stats.
        services.AddScoped<NotificationAdminScopeService>();
        services.AddScoped<NotificationDataSeeder>();
        services.AddOutboxConsumer<IdentityAccountEmailConsumer>("identity.email_confirmation_requested");
        services.AddOutboxConsumer<IdentityAccountActivatedManuallyEmailConsumer>(
            IdentityEventTypes.AccountActivatedManually);
        services.AddOutboxConsumer<IdentityPasswordResetEmailConsumer>("identity.password_reset_requested");
        services.AddOutboxConsumer<IdentityPasswordChangedEmailConsumer>("identity.password_changed");

        // Đồng bộ hồ sơ (email/số điện thoại) từ Identity sang bảng mirror NotificationUsers.
        // Không có event này thì mọi kênh Email/SMS đều bị bỏ qua vì không tìm được địa chỉ.
        services.AddOutboxConsumer<IdentityUserProfileChangedConsumer>("identity.user_profile_changed");

        // Thông báo sự kiện cho người mua. Chạy sau khi transaction thanh toán commit,
        // nên lỗi gửi không đụng tới trạng thái booking/thanh toán.
        services.AddOutboxConsumer<BookingSucceededNotificationConsumer>("ticket.issued");
        services.AddOutboxConsumer<BookingFailedNotificationConsumer>("payment.late_success_refund_pending");
        foreach (var eventType in new[] { "payment.refund_requested", "payment.refunded" })
        {
            var refundEventType = eventType;
            services.AddOutboxConsumer(refundEventType, sp => new PaymentRefundNotificationConsumer(
                refundEventType,
                sp.GetRequiredService<INotificationService>(),
                sp.GetRequiredService<Ticketing.Core.Contracts.IBookingOrderReader>(),
                sp.GetRequiredService<Ticketing.Core.Contracts.ICatalogEventReader>(),
                sp.GetRequiredService<Ticketing.Core.Contracts.ICatalogShowScheduleReader>(),
                sp.GetRequiredService<ILogger<PaymentRefundNotificationConsumer>>()));
        }
        foreach (var eventType in new[] { CatalogEventTypes.EventCancelled, CatalogEventTypes.ShowCancelled })
        {
            var cancellationEventType = eventType;
            services.AddOutboxConsumer(eventType, sp => new EventCancellationNotificationConsumer(
                cancellationEventType,
                sp.GetRequiredService<INotificationService>(),
                sp.GetRequiredService<Ticketing.Core.Contracts.IBookingOrderReader>(),
                sp.GetRequiredService<Ticketing.Core.Contracts.ICatalogEventReader>(),
                sp.GetRequiredService<Ticketing.Core.Contracts.ICatalogShowScheduleReader>(),
                sp.GetRequiredService<ILogger<EventCancellationNotificationConsumer>>()));
        }

        // Background services
        services.AddHostedService<NotificationInitializer>();
        services.AddHostedService<GenericNotificationWorker>();

        // ScheduledNotificationWorker chỉ có nghĩa khi có Postgres;
        // InMemory không cần worker vì không có dữ liệu bền vững
        if (hasPostgres)
        {
            services.AddHostedService<ScheduledNotificationWorker>();
        }

        return services;
    }
}
