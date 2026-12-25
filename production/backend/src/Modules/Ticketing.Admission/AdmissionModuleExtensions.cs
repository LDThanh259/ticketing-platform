using Ticketing.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ticketing.Admission.Application;
using Ticketing.Admission.Application.Qr;
using Ticketing.Admission.Persistence;

namespace Ticketing.Admission;

/// <summary>
/// Composition root của module Admission (soát vé / cổng vào).
/// Module dependency: Admission -> Ticketing, Identity
///
/// <para><b>Ranh giới module (Prompt 6).</b> Admission KHÔNG tham chiếu DbContext hay
/// repository của Ticketing. Nó chỉ biết hai contract đặt ngoài module:
/// <c>ITicketStateReader</c> (đọc trạng thái vé) và <c>ITicketStateGuard</c> (điểm serialize
/// D11). Chiều phụ thuộc là một chiều: Ticketing không biết gì về Admission.</para>
///
/// <para><b>Không có phụ thuộc vòng.</b> Admission không tham chiếu Booking/Payment/Catalog
/// assembly; lịch show và cổng đến qua contract hoặc qua id mềm đã ghi trong ticket.</para>
///
/// Layer structure:
///   Api/           - Endpoints, DTO (Prompt 9)
///   Application/   - Check-in service, idempotency store, assignment check (Prompt 8/9)
///   Domain/        - CheckIn, CheckInIdempotencyRecord, CheckInAssignment, Gate
///   Infrastructure - AdmissionDbContext + migrations
///   Contracts/     - (dùng chung Ticketing.Core/Contracts cho ranh giới với Ticketing)
/// </summary>
public static class AdmissionModuleExtensions
{
    public static IServiceCollection AddAdmissionModule(
        this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton<TimeProvider>(TimeProvider.System);

        // Persistence — Postgres khi có connection string, InMemory fallback cho dev/test
        // (đúng cách các module khác làm: Payment thì chỉ chấp nhận Postgres).
        var postgresConnection = configuration.GetConnectionString("Postgres");
        services.AddDbContext<AdmissionDbContext>(options =>
        {
            if (!string.IsNullOrWhiteSpace(postgresConnection))
                options.UseNpgsql(postgresConnection);
            else
                options.UseInMemoryDatabase("admission_inmemory");
        });

        // ADMISSION-002/003 — quét vé và cấp/thu hồi assignment.
        services.Configure<AdmissionQrOptions>(configuration.GetSection(AdmissionQrOptions.SectionName));
        services.Configure<Api.AdmissionRateLimitOptions>(
            configuration.GetSection(Api.AdmissionRateLimitOptions.SectionName));
        services.Configure<Application.IdempotencyRetentionOptions>(
            configuration.GetSection(Application.IdempotencyRetentionOptions.SectionName));
        services.AddScoped<CheckInAssignmentStore>();
        services.AddScoped<CheckInIdempotencyStore>();
        services.AddScoped<StaffCheckInEligibility>();
        services.AddScoped<Ticketing.Core.Contracts.EventAccess.ICheckInShiftDirectory, CheckInShiftDirectory>();
        services.AddScoped<CheckInAuthorizationService>();
        // Nhân sự sự kiện: Catalog báo quyền soát vé đổi → thu hồi hoặc kẹp hạn ca trực.
        services.AddOutboxConsumer<EventMemberScannerAccessConsumer>(
            Ticketing.Core.Contracts.IntegrationEvents.EventMembershipEventTypes.ScannerAccessChanged);
        services.AddScoped<GateStore>();
        services.AddScoped<CheckInService>();
        services.AddScoped<ManualCheckInService>();
        services.AddScoped<ScanAttemptAuditService>();
        services.AddScoped<OfflineCheckInBundleService>();
        services.AddScoped<OfflineCheckInSyncService>();
        services.AddScoped<OfflineCheckInEventProcessor>();
        // Organizer Center: thống kê đã check-in theo show (chỉ đọc check_ins).
        services.AddScoped<OrganizerCheckInQueries>();

        // Thay fallback của Ticketing bằng lookup thật. AddAdmissionModule chạy sau
        // AddTicketingModule trong composition root.
        services.Replace(ServiceDescriptor.Scoped<Ticketing.Core.Contracts.IAcceptedTicketLookup,
            AdmissionAcceptedTicketLookup>());

        // Observability (Prompt 11). Meter là singleton: tạo Meter theo scope sẽ đăng ký
        // instrument trùng tên mỗi request và rò rỉ handle.
        services.AddSingleton<Observability.CheckInMetrics>();

        // Cổng readiness: thiếu issuer/audience thì mọi vé đều bị từ chối ở cổng, mà triệu
        // chứng nhìn từ đâu thì rất khó đoán.
        services.AddHealthChecks()
            .AddCheck<Health.AdmissionQrConfigurationHealthCheck>(
                Health.AdmissionQrConfigurationHealthCheck.Name,
                tags: new[] { "readiness" });

        // Audit provisioning — ghi vào audit_logs chung của platform (Identity sở hữu bảng).
        // Luôn đăng ký một hiện thực: endpoint nhận IAuditLogWriter làm tham số nên thiếu
        // đăng ký sẽ làm nổ endpoint table lúc dựng app, kéo theo mọi endpoint khác.
        services.TryAddSingleton<Ticketing.Infrastructure.Auditing.IAuditLogWriter>(sp =>
            string.IsNullOrWhiteSpace(postgresConnection)
                ? new Ticketing.Infrastructure.Auditing.UnavailableAuditLogWriter(
                    sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<Ticketing.Infrastructure.Auditing.UnavailableAuditLogWriter>>())
                : new Infrastructure.AdmissionAuditLogWriter(postgresConnection));

        // Job dọn bản ghi idempotency — chỉ chạy khi có PostgreSQL. Dùng DB InMemory thì job vô
        // nghĩa và chỉ gây nhiễu log.
        if (!string.IsNullOrWhiteSpace(postgresConnection))
        {
            services.AddSingleton(_ => new Api.PostgresAdmissionRateLimitStore(postgresConnection));
            services.AddHostedService<Infrastructure.Workers.AdmissionRateLimitCleanupWorker>();
            services.AddHostedService<IdempotencyRetentionService>();
        }

        return services;
    }
}
