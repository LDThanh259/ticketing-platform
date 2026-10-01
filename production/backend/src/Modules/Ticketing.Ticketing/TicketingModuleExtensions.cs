using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Ticketing.Ticketing.Application;
using Ticketing.Ticketing.Application.Qr;
using Ticketing.Ticketing.Persistence;
using Ticketing.Core.Contracts;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Infrastructure.Persistence;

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
        // Persistence — Postgres khi có connection string, InMemory fallback cho dev/test.
        var postgresConnection = configuration.GetConnectionString("Postgres");
        services.AddDbContext<TicketingDbContext>(options =>
        {
            if (!string.IsNullOrWhiteSpace(postgresConnection))
                options.UseNpgsql(postgresConnection);
            else
                options.UseInMemoryDatabase("ticketing_inmemory");
        });

        // TICKETING-001: consumer THẬT cho payment.confirmed. Trước đây event này không có
        // consumer nào nên RoutingOutboxPublisher ném OutboxConsumerMissingException và mọi
        // message bị quarantine — tiền đã thu mà khách không có vé.
        services.AddScoped<ITicketIssuer, TicketIssuer>();
        services.AddScoped<IOutboxMessageConsumer, PaymentConfirmedConsumer>();

        // TICKETING-003: consumer THẬT cho payment.refunded. Cùng lý do: không có consumer thì
        // vé đã phát hành không bao giờ bị thu hồi khi khách được hoàn tiền.
        services.AddScoped<ITicketRevoker, TicketRevoker>();
        services.AddScoped<IOutboxMessageConsumer, PaymentRefundedConsumer>();

        services.AddScoped<TicketQueries>();

        // Prompt 6 — ranh giới Ticketing → Admission: contract đọc trạng thái vé và điểm
        // serialize D11. Admission chỉ biết interface này, không thấy DbContext/repository.
        services.AddScoped<ITicketStateReader, TicketStateReader>();
        services.AddScoped<ITicketStateGuard, TicketStateGuard>();

        // TICKETING-002: ký token vé ES256. Private key chỉ nằm ở module này; Admission chỉ
        // đọc public key qua contract ITicketQrKeyProvider.
        services.AddTicketingQrSigning(configuration);
        services.AddScoped<TicketQrQueries>();
        services.AddHealthChecks().AddCheck<QrSigningHealthCheck>(
            QrSigningHealthCheck.Name, tags: new[] { "ready" });

        return services;
    }
}
