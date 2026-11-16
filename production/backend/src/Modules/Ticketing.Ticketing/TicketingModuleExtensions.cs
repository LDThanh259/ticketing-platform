using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ticketing.Ticketing.Application;
using Ticketing.Ticketing.Application.Qr;
using Ticketing.Ticketing.Persistence;
using Ticketing.Core.Contracts;
using Ticketing.Infrastructure.Auditing;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Infrastructure.Persistence;
using Ticketing.Ticketing.Infrastructure;

namespace Ticketing.Ticketing;

/// <summary>
/// Composition root extension for the Ticketing module.
/// Module dependency: Ticketing -> Booking (order/order_items là nguồn sự thật của vé).
/// Payment đến qua outbox event, không gọi trực tiếp.
///
/// Layer structure:
///   Api/           - Endpoints, response DTOs
///   Application/   - Use cases, queries, outbox consumers
///   Domain/        - Aggregates, value objects
///   Infrastructure - Repositories, database access
///   Contracts/     - Public interfaces và integration events cho module khác
/// </summary>
public static class TicketingModuleExtensions
{
    public static IServiceCollection AddTicketingModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddTicketIssuanceCore(configuration);
        // Persistence — Postgres khi có connection string, InMemory fallback cho dev/test.
        var postgresConnection = configuration.GetConnectionString("Postgres");
        services.AddHostedService<PaidOrderTicketReconciliationWorker>();
        services.AddScoped<ITicketDeliveryReader, TicketDeliveryReader>();
        services.AddOutboxConsumer<PaymentConfirmedOutboxPublisher>("payment.confirmed");

        // TICKETING-003: consumer THẬT cho payment.refunded. Cùng lý do: không có consumer thì
        // vé đã phát hành không bao giờ bị thu hồi khi khách được hoàn tiền.
        services.AddScoped<ITicketRevoker, TicketRevoker>();
        services.AddScoped<IOrderAcceptedTicketLookup, OrderAcceptedTicketLookup>();
        services.AddOutboxConsumer<PaymentRefundedConsumer>("payment.refunded");

        // D15 (chốt 2026-10-02): thu hồi vé ĐÃ có check-in vẫn thực hiện, nhưng phải hỏi Admission
        // vé nào đã vào cổng để ghi tín hiệu manual-review. Admission đăng ký bằng TryAdd nên
        // thiếu module này thì rơi về hiện thực rỗng — tập rỗng là ĐÚNG khi không có bảng check_ins.
        services.TryAddScoped<IAcceptedTicketLookup, EmptyAcceptedTicketLookup>();

        // Audit D15 ghi vào `audit_logs` chung của platform (Identity sở hữu bảng), giống
        // Admission. Luôn đăng ký một hiện thực: TicketRevoker nhận nó qua constructor, thiếu
        // đăng ký sẽ làm hỏng DI lúc khởi động chứ không phải lúc chạy.
        services.TryAddSingleton<IAuditLogWriter>(sp =>
            string.IsNullOrWhiteSpace(postgresConnection)
                ? new UnavailableAuditLogWriter(
                    sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<UnavailableAuditLogWriter>>())
                : new TicketingAuditLogWriter(postgresConnection));

        services.AddScoped<TicketQueries>();

        // Organizer Center: vé đã phát hành theo show (người tham dự + vé đã bán).
        services.AddScoped<OrganizerTicketQueries>();

        // Prompt 6 — ranh giới Ticketing → Admission: contract đọc trạng thái vé và điểm
        // serialize D11. Admission chỉ biết interface này, không thấy DbContext/repository.
        services.AddScoped<TicketStateReader>();
        services.AddScoped<ITicketStateReader>(sp => sp.GetRequiredService<TicketStateReader>());
        services.AddScoped<ITicketOfflineSnapshotReader>(sp => sp.GetRequiredService<TicketStateReader>());
        services.AddScoped<ITicketStateGuard, TicketStateGuard>();

        // TICKETING-002: ký token vé ES256. Private key chỉ nằm ở module này; Admission chỉ
        // đọc public key qua contract ITicketQrKeyProvider.
        services.AddTicketingQrSigning(configuration);
        services.AddScoped<TicketQrQueries>();
        services.AddHealthChecks().AddCheck<QrSigningHealthCheck>(
            QrSigningHealthCheck.Name, tags: new[] { "readiness" });

        return services;
    }

    /// <summary>Registers only the persistence, issuer, and queue options needed by the worker.</summary>
    public static IServiceCollection AddTicketIssuanceCore(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var postgresConnection = configuration.GetConnectionString("Postgres");
        services.AddDbContext<TicketingDbContext>(options =>
        {
            if (!string.IsNullOrWhiteSpace(postgresConnection))
                options.UseNpgsql(postgresConnection);
            else
                options.UseInMemoryDatabase("ticketing_inmemory");
        });

        services.AddScoped<ITicketIssuer, TicketIssuer>();
        services.AddOptions<TicketIssuanceRabbitOptions>()
            .Bind(configuration.GetSection(TicketIssuanceRabbitOptions.SectionName))
            .Validate(options => !string.IsNullOrWhiteSpace(options.Queue)
                && !string.IsNullOrWhiteSpace(options.RetryQueue)
                && !string.IsNullOrWhiteSpace(options.DeadLetterQueue)
                && options.Queue != options.RetryQueue
                && options.Queue != options.DeadLetterQueue
                && options.RetryQueue != options.DeadLetterQueue,
                "Ticket issuance queue names must be non-empty and distinct.")
            .ValidateOnStart();
        return services;
    }
}
