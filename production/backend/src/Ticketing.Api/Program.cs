using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using System.Net;
using System.Threading.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi.Models;
using Npgsql;
using Ticketing.Core.Resources;
using Ticketing.Core.Contracts.IntegrationEvents;
using Serilog;
using Ticketing.Admission;
using Ticketing.Admission.Api;
using Ticketing.Admission.Observability;
using Ticketing.Admission.Persistence;
using Ticketing.Booking;
using Ticketing.Booking.Api;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Catalog;
using Ticketing.Identity;
using Ticketing.Identity.Infrastructure;
using Ticketing.Identity.Infrastructure.Persistence;
using OpenIddict.Abstractions;
using OpenTelemetry.Metrics;
using Ticketing.Infrastructure;
using Ticketing.Infrastructure.Health;
using Ticketing.Infrastructure.Middleware;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Infrastructure.RabbitMq;
using Ticketing.Inventory;
using Ticketing.Inventory.Api.Hubs;
using Ticketing.Inventory.Infrastructure.Persistence;
using Ticketing.MapDefinition;
using Ticketing.MapDefinition.Infrastructure.Persistence;
using Ticketing.Media;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Media.Infrastructure.Persistence;
using Ticketing.Notification;
using Ticketing.Notification.Api.Hubs;
using Ticketing.Notification.Infrastructure.Persistence;
using Ticketing.Payment;
using Ticketing.Payment.Api;

using Ticketing.Payment.Persistence;
using Ticketing.Ticketing;
using Ticketing.Ticketing.Api;
using Ticketing.Ticketing.Application.Qr;
using Ticketing.Ticketing.Persistence;

namespace Ticketing.Api;

public class Program
{
    private static readonly SemaphoreSlim OpenIddictSeedLock = new(1, 1);

    public static async Task Main(string[] args)
    {
        // Serilog bootstrap: đọc cấu hình từ appsettings (Serilog section)
        // trước khi host được dựng, để log sớm nhất có thể (Program start, DI lỗi...).
        var builder = WebApplication.CreateBuilder(args);
        builder.Host.ConfigureHostOptions(options => options.ShutdownTimeout = TimeSpan.FromSeconds(75));
        ValidateRuntimeConfiguration(builder.Configuration, builder.Environment);

        builder.Services.AddOpenTelemetry()
            .WithMetrics(metrics =>
            {
                metrics.AddMeter("Ticketing.Infrastructure.Outbox")
                .AddMeter("Ticketing.Infrastructure.Cache")
                .AddMeter("Ticketing.Transactions")
                .AddMeter("Ticketing.Payment.Reconciliation")
                .AddMeter("Ticketing.Ticketing.Reconciliation")
                .AddMeter("Ticketing.Ticketing.Issuance")
                .AddMeter(CheckInMetrics.MeterName)
                .AddMeter("Ticketing.Inventory")
                .AddMeter("Ticketing.Booking");
                if (builder.Configuration.GetValue("Observability:Otlp:Enabled", true))
                    metrics.AddOtlpExporter();
            });

        // Validate optional Seq settings before the sink is registered. A disabled
        // Seq leaves Console/File logging unchanged; an enabled but invalid Seq
        // configuration fails startup without exposing the API key.
        var seqLogging = SeqLoggingConfiguration.Resolve(builder.Configuration);
        builder.Host.UseSerilog((context, services, loggerConfiguration) =>
        {
            var configuration = loggerConfiguration
                .ReadFrom.Configuration(context.Configuration)
                .ReadFrom.Services(services)
                .Enrich.FromLogContext()
                // Framework request/exception logs can contain signed transfer URLs.
                .Filter.ByExcluding(e => e.Properties.Any(p =>
                    (p.Key is "RequestPath" or "Path" or "RequestUri") &&
                    p.Value.ToString().Contains("/api/media/internal-", StringComparison.OrdinalIgnoreCase)))
                .Enrich.WithMachineName()
                .Enrich.WithThreadId();

            if (seqLogging is not null)
            {
                // Serilog's LoggerConfiguration is mutable: WriteTo.Seq registers
                // the sink in place. UseSerilog expects a void delegate here.
                SeqLoggingConfiguration.AddSeqSink(configuration, seqLogging);
            }
        });

        // Core Controllers
        builder.Services.AddControllers(options => options.Filters.Add<BaseExceptionFilter>());
        builder.Services.AddCors(options =>
        {
            options.AddPolicy("Frontend", policy =>
            {
                var origins = builder.Configuration
                    .GetSection("Cors:AllowedOrigins")
                    .Get<string[]>() ?? [];

                if (origins.Length == 0)
                {
                    policy.WithOrigins(
                        "http://localhost:5173",
                        "http://localhost:5174");
                }
                else
                {
                    policy.WithOrigins(origins);
                }

                policy.AllowAnyHeader()
                    .AllowAnyMethod()
                    .AllowCredentials()
                    .WithExposedHeaders("X-Correlation-ID");
            });
        });

        // Register Shared Infrastructure
        builder.Services.AddInfrastructure(builder.Configuration);

        // SignalR — shared realtime infrastructure đăng ký một lần ở composition root
        // (đề án refactor availability bước B): NotificationHub (/hubs/notifications) và
        // AvailabilityHub (/hubs/availability) dùng chung runtime/auth/CORS nhưng KHÔNG
        // dùng chung hub, group namespace hay event contract. AddSignalR là TryAdd nên
        // registration trong AddNotificationModule không gây xung đột.
        builder.Services.AddSignalR();

        // Register Independent Modules
        builder.Services.AddIdentityModule(builder.Configuration, builder.Environment.EnvironmentName);
        builder.Services.AddNotificationModule(builder.Configuration);
        builder.Services.AddCatalogModule(builder.Configuration);
        builder.Services.AddMapDefinitionModule(builder.Configuration);
        builder.Services.AddInventoryModule(builder.Configuration);
        builder.Services.AddBookingModule(builder.Configuration);
        builder.Services.AddBookingRateLimiter(builder.Configuration);
        builder.Services.AddPaymentModule(builder.Configuration);
        builder.Services.AddTicketingModule(builder.Configuration);
        builder.Services.AddAdmissionModule(builder.Configuration);
        builder.Services.AddMediaModule(builder.Configuration);

        if (!string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("Postgres")))
        {
            builder.Services.AddHostedService<InventoryBookingReconciliationWorker>();
            builder.Services.AddHostedService<FinancialOrderReconciliationWorker>();
        }

        // Optional payment-event copy for the legacy/general feed. payment.confirmed
        // always uses its dedicated ticket-issuance queue, independent of this switch.
        if (builder.Configuration.GetValue("Outbox:RabbitCopyEnabled", false))
        {
            foreach (var eventType in new[]
            {
                PaymentEventOutboxConsumer.PaymentRefunded,
                PaymentEventOutboxConsumer.PaymentLateSuccessRefundPending
            })
            {
                builder.Services.AddOutboxConsumer(eventType, sp =>
                    new PaymentEventOutboxConsumer(
                        sp.GetRequiredService<IRabbitMqMessagePublisher>(), eventType));
            }
        }

        // Payment state transitions run independently from email/media/ancillary events.
        // Register separate IHostedService instances directly: AddHostedService<T> deduplicates
        // by worker type, but both lanes use the same implementation type.
        builder.Services.AddSingleton<IHostedService>(sp => new OutboxWorker(
            sp.GetRequiredService<IConfiguration>(),
            sp.GetRequiredService<IOutboxRepository>(),
            sp.GetRequiredService<IOutboxPublisher>(),
            OutboxLane.Money,
            sp.GetRequiredService<ILogger<OutboxWorker>>(),
            GetOutboxEventTypes(sp, OutboxLane.Money)));
        builder.Services.AddSingleton<IHostedService>(sp => new OutboxWorker(
            sp.GetRequiredService<IConfiguration>(),
            sp.GetRequiredService<IOutboxRepository>(),
            sp.GetRequiredService<IOutboxPublisher>(),
            OutboxLane.Auxiliary,
            sp.GetRequiredService<ILogger<OutboxWorker>>(),
            GetOutboxEventTypes(sp, OutboxLane.Auxiliary)));
        builder.Services.AddHealthChecks().AddCheck<OutboxReadinessCheck>(
            "outbox-worker-ready", tags: ["diagnostic"]);

        // Rate limiter cho endpoint nội bộ nhạy cảm (F1b hardening):
        //   - "internal-confirm": 20 req/phút theo actor (user) — lạm dụng bởi 1 tài khoản
        //   - "internal-confirm-ip": 120 req/giờ theo IP — traffic bất thường khi credential bị lộ
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy("internal-confirm", httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    "u:" + (httpContext.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                        ?? httpContext.Connection.RemoteIpAddress?.ToString() ?? "anon"),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 20,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    }));
            options.AddPolicy("internal-confirm-ip", httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    "ip:" + (httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 120,
                        Window = TimeSpan.FromHours(1),
                        QueueLimit = 0
                    }));
            options.AddPolicy("paypal-webhook-ip", httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    "paypal-webhook:" + (httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = builder.Configuration.GetValue("Payment:PayPal:WebhookRateLimitPerMinute", 120),
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    }));

            // Public Booking API — ngưỡng đọc từ cấu hình Booking:RateLimit.
            options.AddBookingRateLimitPolicies(builder.Configuration);
            // Admission check-in — staff theo tài khoản; request ẩn danh theo IP.
            options.AddAdmissionRateLimitPolicies(builder.Configuration);
            options.AddPolicy("ticket-qr", httpContext =>
            {
                var actor = httpContext.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
                var ticketId = httpContext.Request.RouteValues["ticketId"]?.ToString() ?? "unknown";
                var key = string.IsNullOrWhiteSpace(actor)
                    ? "anonymous:" + (httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown") + ":" + ticketId
                    : "actor:" + actor + ":ticket:" + ticketId;
                return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = Math.Max(1, builder.Configuration.GetValue("Ticketing:QrRateLimitPerMinute", 60)),
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0
                });
            });
        });

        // Swagger / OpenAPI
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen(options =>
        {
            options.SwaggerDoc("v1", new OpenApiInfo
            {
                Title = "Ticketing Platform API",
                Version = "v1",
                Description = "Modular monolith backend for the Ticketing Platform: Identity (session, OIDC, RBAC, audit), Catalog (events/shows/ticket-types/venues), Notification (email/SMS/push/SignalR), Media (direct/presigned/chunked uploads), plus infrastructure (health, outbox).",
                Contact = new OpenApiContact
                {
                    Name = "Ticketing Platform Team"
                }
            });

            // Nhóm endpoint theo module (tag) thay vì theo controller để dễ tra cứu.
            options.TagActionsBy(api =>
            {
                var name = api.ActionDescriptor.EndpointMetadata
                    .OfType<Microsoft.AspNetCore.Mvc.Controllers.ControllerActionDescriptor>()
                    .Select(desc => desc.ControllerName)
                    .FirstOrDefault() ?? "General";

                var tag = name switch
                {
                    "Auth" => "Identity - Auth (OIDC)",
                    "Session" => "Identity - Session",
                    "AdminRoles" => "Identity - Admin RBAC",
                    "AdminUsers" => "Identity - Admin Users",
                    "AdminOrgs" => "Identity - Org Members",
                    "Audit" => "Identity - Audit",
                    "Org" => "Identity - Org Demo",
                    "Events" => "Catalog - Events",
                    "Shows" => "Catalog - Shows",
                    "TicketTypes" => "Catalog - Ticket Types",
                    "Venues" => "Catalog - Venues",
                    "VenueMaps" => "Map - Venue Maps",
                    "Notifications" => "Notification - Core",
                    "NotificationQuery" => "Notification - Query",
                    "Templates" => "Notification - Templates",
                    "DeviceTokens" => "Notification - Device Tokens",
                    "Preferences" => "Notification - Preferences",
                    "SignalRInternal" => "Notification - Internal",
                    "Media" => "Media - Uploads",
                    "LargeMediaUpload" => "Media - Chunked Upload",
                    "AdminMedia" => "Media - Admin",
                    "Health" => "Infrastructure - Health",
                    "Outbox" => "Infrastructure - Outbox",
                    _ => name
                };

                return new List<string> { tag };
            });

            options.DocInclusionPredicate((_, api) => !api.RelativePath!.Contains("/internal", StringComparison.OrdinalIgnoreCase));

            // Bearer JWT cho Swagger UI (authorize button).
            options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
            {
                Name = "Authorization",
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                In = ParameterLocation.Header,
                Description = "Nhập JWT access token (Keycloak). Lấy qua /auth/login (OIDC) hoặc dán token thủ công."
            });
            options.AddSecurityRequirement(new OpenApiSecurityRequirement
            {
                {
                    new OpenApiSecurityScheme
                    {
                        Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
                    },
                    Array.Empty<string>()
                }
            });
        });

        var app = builder.Build();

        if (app.Environment.IsProduction())
        {
            var qrKeyRing = app.Services.GetRequiredService<QrKeyRing>();
            if (qrKeyRing.ConfigurationError is { } keyError)
                throw new InvalidOperationException($"Production QR signing key configuration is invalid: {keyError}");
        }
        app.Logger.LogInformation("Starting Ticketing API at revision {GitSha}.", app.Configuration["GIT_SHA"] ?? "unknown");
        if (args.Contains("--migrate", StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(app.Configuration.GetConnectionString("Postgres")))
                throw new InvalidOperationException("--migrate requires ConnectionStrings:Postgres.");
            // Production disables startup migrations, so the dedicated migration run
            // must also provision the configured OpenIddict clients and scopes.
            await BootstrapPersistenceAsync(app, force: true, seedIdentity: true);
            app.Logger.LogInformation("Migration-only run completed; exiting without starting the web host.");
            await app.DisposeAsync();
            return;
        }

        var emittedOutboxEventTypes = new[]
        {
            CatalogEventTypes.EventPublished,
            CatalogEventTypes.EventRejected,
            CatalogEventTypes.EventCancelled,
            CatalogEventTypes.ShowCancelled,
            CatalogEventTypes.TicketTypeClosed,
            PaymentEventOutboxConsumer.PaymentConfirmed,
            PaymentEventOutboxConsumer.PaymentRefunded,
            PaymentEventOutboxConsumer.PaymentLateSuccessRefundPending,
            "ticket.issued",
            "identity.email_confirmation_requested",
            "identity.password_reset_requested",
            "identity.password_changed",
            "identity.user_profile_changed",
            "media.ready",
            "media.deleted"
        };
        OutboxConsumerRegistrationValidator.Validate(
            emittedOutboxEventTypes,
            app.Services.GetServices<OutboxConsumerRegistration>()
                .Select(registration => registration.EventType),
            IsDevelopmentDeployment(app.Configuration, app.Environment),
            app.Logger);

        var mfaOptions = app.Services.GetRequiredService<global::Ticketing.Identity.MfaOptions>();
        if (!mfaOptions.Enabled)
        {
            app.Logger.LogWarning("Privileged MFA policy is disabled by Identity:Mfa:Enabled=false.");
        }
        else if (!mfaOptions.RequireForPrivilegedActions)
        {
            app.Logger.LogWarning("Privileged MFA evidence is not required by Identity:Mfa:RequireForPrivilegedActions=false. Authentication, permission checks and enrolled-account login MFA remain enabled.");
        }

        await BootstrapPersistenceAsync(app);

        // Global Middleware Pipeline
        // Forwarded headers phải chạy TRƯỚC rate limiter vì partition key theo IP đọc
        // Connection.RemoteIpAddress.
        //
        // Bảo mật: ForwardedHeadersOptions mặc định tin MỌI proxy (KnownProxies/
        // KnownNetworks rỗng = trust anything). Nếu để nguyên, client tự gửi
        // X-Forwarded-For sẽ đổi được RemoteIpAddress và lách được mọi giới hạn theo IP.
        // Vì vậy chỉ xử lý X-Forwarded-For khi reverse proxy được khai báo tường minh.
        // X-Forwarded-Proto giữ nguyên như cũ để không phá scheme/redirect sau TLS termination.
        //
        // QUAN TRỌNG: quyết định dựa trên SỐ ĐỊA ĐÃ PARSE THÀNH CÔNG, không phải độ dài
        // mảng cấu hình. Nếu để một mục rỗng/hỏng (ví dụ biến môi trường đặt sai) thì
        // mảng khác rỗng nhưng danh sách vẫn rỗng — mà rỗng nghĩa là "tin tất cả", tức là
        // quay lại đúng lỗ hổng này.
        var configuredProxies = app.Configuration.GetSection("ReverseProxy:KnownProxies")
            .Get<string[]>() ?? [];
        var configuredNetworks = app.Configuration.GetSection("ReverseProxy:KnownNetworks")
            .Get<string[]>() ?? [];

        var trustedProxies = configuredProxies
            .Select(p => IPAddress.TryParse(p?.Trim(), out var ip) ? ip : null)
            .Where(ip => ip is not null)
            .ToList();
        var trustedNetworks = configuredNetworks
            .Select(n => System.Net.IPNetwork.TryParse(n?.Trim(), out var net)
                ? (System.Net.IPNetwork?)net
                : null)
            .Where(net => net.HasValue)
            .Select(net => net!.Value)
            .ToList();

        var hasTrustedProxy = trustedProxies.Count > 0 || trustedNetworks.Count > 0;
        var misconfigured = configuredProxies.Length + configuredNetworks.Length
                            - trustedProxies.Count - trustedNetworks.Count;

        var forwarded = new ForwardedHeadersOptions
        {
            ForwardedHeaders = hasTrustedProxy
                ? ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
                : ForwardedHeaders.XForwardedProto
        };
        foreach (var ip in trustedProxies) forwarded.KnownProxies.Add(ip!);
        foreach (var net in trustedNetworks) forwarded.KnownIPNetworks.Add(net!);

        app.UseForwardedHeaders(forwarded);

        if (!hasTrustedProxy)
        {
            app.Logger.LogInformation(
                "ReverseProxy:KnownProxies/KnownNetworks rỗng — bỏ qua X-Forwarded-For để client không giả mạo được IP. Cần cấu hình khi chạy sau reverse proxy.");
        }

        if (misconfigured > 0)
        {
            app.Logger.LogWarning(
                "ReverseProxy: bỏ qua {Count} mục không phải IP/CIDR hợp lệ. Phải có ít nhất một mục hợp lệ thì mới xử lý X-Forwarded-For.",
                misconfigured);
        }

        // CORS MUST run before CSRF/auth: the browser sends a preflight OPTIONS
        // for every cross-origin PATCH/PUT/POST/DELETE (custom headers such as
        // X-Correlation-ID, X-XSRF-TOKEN and Content-Type trigger it). If CORS is
        // registered after CsrfMiddleware, preflight/actual requests get
        // short-circuited with 403 *before* CORS headers are attached, and the
        // browser reports a misleading "No 'Access-Control-Allow-Origin' header"
        // CORS error on top of the real 403. UseCors also answers the preflight
        // itself (204 + CORS headers), so it must be first.
        app.UseCors("Frontend");
        app.UseStatusCodePages(async statusCodeContext =>
        {
            var httpContext = statusCodeContext.HttpContext;
            var status = httpContext.Response.StatusCode;
            var code = ApiProblem.CodeForStatus(status);
            await ApiProblem.WriteAsync(httpContext, status, code);
        });

        app.UseMiddleware<CorrelationIdMiddleware>();
        // Request logging phải đứng sau CorrelationId và trước CSRF/auth/rate-limit
        // để bao quát cả request bị từ chối sớm. Chỉ ghi path đã strip query string:
        // URL ký của media (/api/media/internal-*) chứa token xác thực không được
        // lọt vào log — lớp Filter.ByExcluding ở cấu hình Serilog phía trên cũng
        // chặn các dòng chứa path đó như một lớp phòng thủ thứ hai.
        app.UseSerilogRequestLogging(options =>
        {
            options.MessageTemplate =
                "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {ElapsedMs:F1} ms";
            options.EnrichDiagnosticContext = (diagnosticContext, httpContext) =>
            {
                diagnosticContext.Set("RequestPath", httpContext.Request.Path.Value ?? string.Empty);
                if (httpContext.Response.Headers.TryGetValue("X-Correlation-ID", out var correlationValues)
                    && correlationValues.Count > 0)
                {
                    diagnosticContext.Set("CorrelationId", correlationValues.ToString());
                }
            };
            options.GetLevel = (httpContext, elapsedMs, ex) =>
                ex is not null
                    ? Serilog.Events.LogEventLevel.Error
                    : httpContext.Response.StatusCode >= 500
                        ? Serilog.Events.LogEventLevel.Error
                        : httpContext.Response.StatusCode >= 400
                            ? Serilog.Events.LogEventLevel.Warning
                            : Serilog.Events.LogEventLevel.Information;
        });
        app.UseMiddleware<CsrfMiddleware>();
        app.UseMiddleware<SessionAuthenticationMiddleware>();
        app.UseMiddleware<IdentityRateLimitMiddleware>();

        app.UseAuthentication();

        // Đứng ngoài limiter để đo được cả request bị từ chối trước khi vào endpoint.
        app.Use(async (http, next) =>
        {
            if (!HttpMethods.IsPost(http.Request.Method)
                || !http.Request.Path.Equals("/api/admission/check-ins", StringComparison.OrdinalIgnoreCase))
            {
                await next();
                return;
            }

            var metrics = http.RequestServices.GetRequiredService<CheckInMetrics>();
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                await next();
            }
            catch
            {
                metrics.RecordHttpResponse(StatusCodes.Status500InternalServerError,
                    System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                throw;
            }

            metrics.RecordHttpResponse(http.Response.StatusCode,
                System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        });

        // Rate limiter ĐỨNG TRƯỚC authorization, cố ý.
        //
        // Nếu đặt sau UseAuthorization() thì request không có session / session hỏng bị
        // trả 401 trước khi policy của endpoint kịp chạy — tức một kẻ gọi ẩn danh gõi
        // booking API bao nhiêu lần cũng KHÔNG bị trừ ngân sách IP nào. Chỉ request đã
        // đăng nhập mới đếm, còn đúng nhóm cần bảo vệ (quét tài nguyên, spam) thì không.
        //
        // Hệ quả cần biết: request ẩn danh hết quota sẽ nhận 429 thay vì 401. Đây là
        // đánh đổi có chủ đích — IP budget chỉ có tác dụng nếu nó chạy trước lớp xác thực.
        //
        // SessionAuthenticationMiddleware đã chạy ở trên nên partition key theo actor vẫn
        // lấy được từ claims cho request đã đăng nhập; request ẩn danh rơi về
        // "actor:anon:{ip}", tức chỉ còn một chiều IP — đúng như mong muốn.
        app.UseRateLimiter();

        app.UseMiddleware<TicketboxImportMiddleware>();
        app.UseAuthorization();

        // Swagger UI — chỉ bật ở môi trường Development bằng mặc định; có thể ép
        // bật qua cấu hình "Swagger:Enabled".
        var swaggerEnabled = IsDevelopmentDeployment(app.Configuration, app.Environment)
            || app.Configuration.GetValue<bool>("Swagger:Enabled", false);
        if (swaggerEnabled)
        {
            app.UseSwagger();
            app.UseSwaggerUI(options =>
            {
                options.SwaggerEndpoint("/swagger/v1/swagger.json", "Ticketing Platform API v1");
                options.RoutePrefix = "swagger";
                options.DocumentTitle = "Ticketing Platform API — Swagger";
            });
        }

        app.MapControllers();
        app.MapInventoryEndpoints();

        // F1b bản tối giản: confirm hold nội bộ (chốt bán thủ công) trong lúc
        // nhánh Payment→Order đầy đủ chưa có. [Authorize] + audit log.
        app.MapBookingInternalEndpoints();
        app.MapBookingPublicEndpoints();
        app.MapPaymentEndpoints(app.Configuration);
        // Chỉ local + phải bật tay (Payment:SimulateWebhook:Enabled); Production không có route.
        app.MapSimulatedPayPalWebhookEndpoints(app.Configuration, app.Environment);
        app.MapTicketingEndpoints();
        app.MapAdmissionEndpoints();

        app.MapHub<NotificationHub>("/hubs/notifications");

        // Availability realtime (SignalR) — cạnh notifications, group namespace riêng
        // "availability:show:{showId}" (đề án refactor availability bước B.3).
        app.MapHub<AvailabilityHub>("/hubs/availability");

        app.Run();
    }

    internal static void ValidateRuntimeConfiguration(IConfiguration configuration, IHostEnvironment environment)
    {
        var errors = new List<string>();
        var tier = configuration["Deployment:Tier"]?.Trim();
        var isProductionTier = string.Equals(tier, "production", StringComparison.OrdinalIgnoreCase);
        if (configuration.GetValue<bool>("Payment:LoadTestStub:Enabled")
            && (!environment.IsDevelopment()
                || !string.Equals(tier, "development", StringComparison.OrdinalIgnoreCase)
                || configuration.GetValue<bool>("Payment:SimulateWebhook:Enabled")))
        {
            throw new InvalidOperationException(
                "Payment:LoadTestStub:Enabled requires ASPNETCORE_ENVIRONMENT=Development, Deployment:Tier=development, and Payment:SimulateWebhook:Enabled=false.");
        }
        var isDevelopment = IsDevelopmentDeployment(configuration, environment);
        if (isDevelopment) return;

        if (environment.IsDevelopment())
            errors.Add("ASPNETCORE_ENVIRONMENT must not be Development unless Deployment:Tier is development.");

        if (string.IsNullOrWhiteSpace(tier))
        {
            errors.Add(environment.IsProduction()
                ? "Deployment:Tier must be explicitly set to production when ASPNETCORE_ENVIRONMENT is Production."
                : "Deployment:Tier must be set outside Development.");
        }
        else if (environment.IsProduction() && !isProductionTier)
        {
            errors.Add("Deployment:Tier must be production when ASPNETCORE_ENVIRONMENT is Production.");
        }
        else if (tier.Equals("development", StringComparison.OrdinalIgnoreCase)
                 && !environment.IsDevelopment())
        {
            errors.Add("Deployment:Tier must not be development outside Development.");
        }
        else if (!tier.Equals("development", StringComparison.OrdinalIgnoreCase)
                 && !tier.Equals("staging", StringComparison.OrdinalIgnoreCase)
                 && !isProductionTier)
        {
            errors.Add("Deployment:Tier must be development, staging, or production.");
        }

        var gitSha = configuration["GIT_SHA"];
        if (string.IsNullOrWhiteSpace(gitSha)
            || gitSha.Equals("unknown", StringComparison.OrdinalIgnoreCase)
            || !(gitSha.Length is 40 or 64)
            || !gitSha.All(Uri.IsHexDigit))
            errors.Add("GIT_SHA must contain a known full 40- or 64-character commit SHA.");

        if (!configuration.GetValue<bool>("Identity:Mfa:Enabled", false))
            errors.Add("Identity:Mfa:Enabled must be true outside Development.");
        if (configuration.GetValue<bool>("Swagger:Enabled", false))
            errors.Add("Swagger:Enabled must be false outside Development.");
        if (configuration.GetValue<bool>("Outbox:DemoEvents:Enabled", false))
            errors.Add("Outbox:DemoEvents:Enabled must be false outside Development.");
        if (configuration.GetValue<bool>("Payment:SimulateWebhook:Enabled", false))
            errors.Add("Payment:SimulateWebhook:Enabled must be false outside Development.");

        // Staging can use provider sandbox endpoints, but still requires traceable builds
        // and the non-development security defaults above.
        if (!isProductionTier)
        {
            if (errors.Count > 0)
                throw new InvalidOperationException("Non-Development startup blocked: " + string.Join(" ", errors));
            return;
        }

        var trustedProxyCount = (configuration.GetSection("ReverseProxy:KnownProxies").Get<string[]>() ?? [])
            .Count(value => IPAddress.TryParse(value?.Trim(), out _));
        var trustedNetworkCount = (configuration.GetSection("ReverseProxy:KnownNetworks").Get<string[]>() ?? [])
            .Count(value => System.Net.IPNetwork.TryParse(value?.Trim(), out _));
        if (trustedProxyCount + trustedNetworkCount == 0)
            errors.Add("Production requires at least one valid ReverseProxy:KnownProxies or ReverseProxy:KnownNetworks entry so client IP rate limits cannot collapse to the proxy address.");

        void RequireSecret(string key, params string[] defaults)
        {
            var value = configuration[key];
            if (string.IsNullOrWhiteSpace(value)
                || value.Contains('<')
                || value.Contains('>')
                || defaults.Contains(value.Trim(), StringComparer.OrdinalIgnoreCase)
                || value.Equals("changeme", StringComparison.OrdinalIgnoreCase)
                || value.Equals("change-me", StringComparison.OrdinalIgnoreCase)
                || value.Equals("replace-me", StringComparison.OrdinalIgnoreCase))
                errors.Add($"{key} must be set to a non-default secret.");
        }

        var connectionString = configuration.GetConnectionString("Postgres");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            errors.Add("ConnectionStrings:Postgres is required.");
        }
        else
        {
            try
            {
                var postgres = new NpgsqlConnectionStringBuilder(connectionString);
                var password = postgres.Password ?? string.Empty;
                var username = postgres.Username ?? string.Empty;
                var host = postgres.Host ?? string.Empty;
                if (string.IsNullOrWhiteSpace(password)
                    || password.Equals("postgres", StringComparison.OrdinalIgnoreCase)
                    || password.Equals("ticketing", StringComparison.OrdinalIgnoreCase)
                    || password.Contains('<')
                    || password.Contains('>')
                    || password.Equals("changeme", StringComparison.OrdinalIgnoreCase)
                    || password.Equals("change-me", StringComparison.OrdinalIgnoreCase)
                    || username.Equals("postgres", StringComparison.OrdinalIgnoreCase)
                    || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                    || host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase)
                    || postgres.IncludeErrorDetail)
                    errors.Add("ConnectionStrings:Postgres contains development credentials or enables detailed errors.");
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException)
            {
                errors.Add("ConnectionStrings:Postgres is invalid.");
            }
        }

        RequireSecret("AuthServer:MachineClientSecret", "development-only-machine-secret");
        var qrOptions = configuration.GetSection(QrSigningOptions.SectionName).Get<QrSigningOptions>()
            ?? new QrSigningOptions();
        var qrConfigurationError = new QrKeyRing(Options.Create(qrOptions)).ConfigurationError;
        if (qrConfigurationError is not null)
            errors.Add($"Ticketing:Qr key ring is invalid: {qrConfigurationError}");

        if (string.Equals(configuration["Media:StorageProvider"], "MinIO", StringComparison.OrdinalIgnoreCase))
        {
            RequireSecret("Media:MinIO:AccessKey", "minioadmin");
            RequireSecret("Media:MinIO:SecretKey", "minioadmin");
        }
        if (configuration.GetValue<bool>("RabbitMq:Enabled", false))
        {
            if (string.Equals(configuration["RabbitMq:UserName"], "ticketing", StringComparison.OrdinalIgnoreCase))
                errors.Add("RabbitMq:UserName still uses the sample credential.");
            RequireSecret("RabbitMq:Password", "ticketing");
        }
        RequireSecret("Notification:Email:ApiKey");
        var vnpayEnabled = configuration.GetValue<bool>("Payment:Vnpay:Enabled", false);
        var allowPaymentSandbox = configuration.GetValue<bool>("Payment:AllowSandboxInProduction", false);
        if (vnpayEnabled)
        {
            RequireSecret("VNPay:TmnCode");
            RequireSecret("VNPay:HashSecret");
            if (!Uri.TryCreate(configuration["VNPay:BaseUrl"], UriKind.Absolute, out var vnpayBaseUrl)
                || vnpayBaseUrl.Scheme != Uri.UriSchemeHttps)
                errors.Add("Enabled VNPay requires an absolute HTTPS VNPay:BaseUrl.");
        }
        if (!string.IsNullOrWhiteSpace(configuration["PayPal:ClientId"]))
            RequireSecret("PayPal:ClientSecret");
        RequireSecret("PayPal:WebhookId");
        if (!Uri.TryCreate(configuration["PayPal:BaseUrl"], UriKind.Absolute, out var paypalBaseUrl)
            || paypalBaseUrl.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(paypalBaseUrl.UserInfo)
            || !string.IsNullOrEmpty(paypalBaseUrl.Query)
            || !string.IsNullOrEmpty(paypalBaseUrl.Fragment)
            || !(paypalBaseUrl.Host.Equals("paypal.com", StringComparison.OrdinalIgnoreCase)
                || paypalBaseUrl.Host.EndsWith(".paypal.com", StringComparison.OrdinalIgnoreCase)))
            errors.Add("PayPal:BaseUrl must be an HTTPS PayPal API URL.");
        if (configuration.GetValue<bool>("Migrations:ApplyOnStartup", false))
            errors.Add("Migrations:ApplyOnStartup must be false in production; run migrations as a release step.");

        if (!configuration.GetValue<bool>("Jwt:RequireHttpsMetadata", true))
            errors.Add("Jwt:RequireHttpsMetadata must be true.");
        if (configuration.GetValue<bool>("Notification:Email:SandboxMode", false))
            errors.Add("Notification:Email:SandboxMode must be false.");
        if (!Uri.TryCreate(configuration["Jwt:Authority"], UriKind.Absolute, out var jwtAuthority)
            || jwtAuthority.Scheme != Uri.UriSchemeHttps)
            errors.Add("Jwt:Authority must use HTTPS.");
        if (!Uri.TryCreate(configuration["AuthServer:Issuer"], UriKind.Absolute, out var authIssuer)
            || authIssuer.Scheme != Uri.UriSchemeHttps
            || authIssuer.IsLoopback)
            errors.Add("AuthServer:Issuer must use a public HTTPS URL.");
        var authRedirectUris = configuration.GetSection("AuthServer:AllowedRedirectUris").Get<string[]>() ?? [];
        if (authRedirectUris.Length == 0 || authRedirectUris.Any(value =>
                !Uri.TryCreate(value, UriKind.Absolute, out var uri)
                || uri.Scheme != Uri.UriSchemeHttps
                || uri.IsLoopback
                || !string.IsNullOrEmpty(uri.UserInfo)
                || !string.IsNullOrEmpty(uri.Fragment)
                || value.Contains('*')))
            errors.Add("AuthServer:AllowedRedirectUris must contain only exact public HTTPS URLs.");
        var allowedOrigins = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
        if (allowedOrigins.Length == 0 || allowedOrigins.Any(origin =>
                !Uri.TryCreate(origin, UriKind.Absolute, out var uri)
                || uri.Scheme != Uri.UriSchemeHttps
                || uri.IsLoopback))
            errors.Add("Cors:AllowedOrigins must contain only explicit public HTTPS origins.");
        if (!allowPaymentSandbox && ((vnpayEnabled
                && configuration["VNPay:BaseUrl"]?.Contains("sandbox", StringComparison.OrdinalIgnoreCase) == true)
            || configuration["PayPal:BaseUrl"]?.Contains("sandbox", StringComparison.OrdinalIgnoreCase) == true))
            errors.Add("Payment provider sandbox URLs require Payment:AllowSandboxInProduction=true in Production.");

        // BootstrapAdminService provisions a subject/email identity and has no password setting;
        // reject the shipped sample principal rather than implying its password can be checked.
        if (string.Equals(configuration["Identity:BootstrapAdminEmail"], "admin1@example.com", StringComparison.OrdinalIgnoreCase))
            errors.Add("Identity:BootstrapAdminEmail still uses the sample admin identity.");

        if (errors.Count > 0)
            throw new InvalidOperationException("Production startup blocked: " + string.Join(" ", errors));
    }

    private static bool IsDevelopmentDeployment(IConfiguration configuration, IHostEnvironment environment)
    {
        var tier = configuration["Deployment:Tier"]?.Trim();
        return environment.IsDevelopment()
            && (string.IsNullOrWhiteSpace(tier)
                || string.Equals(tier, "development", StringComparison.OrdinalIgnoreCase));
    }

    private static string[] GetOutboxEventTypes(IServiceProvider services, OutboxLane lane)
    {
        var moneyEvents = new HashSet<string>(StringComparer.Ordinal)
        {
            PaymentEventOutboxConsumer.PaymentConfirmed,
            PaymentEventOutboxConsumer.PaymentRefunded
        };
        var eventTypes = services.GetServices<OutboxConsumerRegistration>()
            .Select(registration => registration.EventType)
            .Where(eventType => lane == OutboxLane.Money
                ? moneyEvents.Contains(eventType)
                : !moneyEvents.Contains(eventType))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (lane == OutboxLane.Auxiliary
            && services.GetRequiredService<IConfiguration>().GetValue<bool>("Outbox:DemoEvents:Enabled", false))
            return [.. eventTypes, "demo.*"];
        return eventTypes;
    }

    private static async Task BootstrapPersistenceAsync(
        WebApplication app,
        bool force = false,
        bool seedIdentity = true)
    {
        if (!force && !app.Configuration.GetValue<bool>("Migrations:ApplyOnStartup", false))
        {
            return;
        }

        // Chỉ migrate khi có relational DB thật (Postgres). Trong chế độ InMemory
        // (test/dev không có connection string) các DbContext dùng InMemory provider
        // — relational methods (MigrateAsync) không được hỗ trợ, nên bỏ qua.
        await using var scope = app.Services.CreateAsyncScope();
        var cancellationToken = app.Lifetime.ApplicationStopping;

        var connectionString = app.Configuration.GetConnectionString("Postgres");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            var inMemoryAuthDb = scope.ServiceProvider.GetService<global::Ticketing.Identity.Infrastructure.Persistence.Auth.AuthDbContext>();
            if (inMemoryAuthDb is not null)
            {
                await inMemoryAuthDb.Database.EnsureCreatedAsync(cancellationToken);
                await SeedOpenIddictApplicationsAsync(scope.ServiceProvider, app.Configuration, cancellationToken);
            }
            return;
        }

        await using var migrationLock = await AcquirePersistenceMigrationLockAsync(
            connectionString,
            cancellationToken);

        // Schema identity + auth do EF migrations sở hữu (IdentityDbContext / AuthDbContext).
        // DDL consolidated lúc runtime đã bị loại bỏ: nó không theo kịp model và gây lệch
        // schema trên database trắng (xem migration 20261118100100_AddAspNetIdentityColumns).

        var identityDb = scope.ServiceProvider.GetService<IdentityDbContext>();
        if (identityDb is not null)
        {
            await MigrateDatabaseAsync(identityDb, cancellationToken);
        }

        var authDb = scope.ServiceProvider.GetService<global::Ticketing.Identity.Infrastructure.Persistence.Auth.AuthDbContext>();
        if (authDb is not null)
        {
            if (authDb.Database.IsRelational())
            {
                await MigrateDatabaseAsync(authDb, cancellationToken);
            }
            else
            {
                await authDb.Database.EnsureCreatedAsync(cancellationToken);
            }
            if (seedIdentity)
            {
                await SeedOpenIddictApplicationsAsync(scope.ServiceProvider, app.Configuration, cancellationToken);
            }
        }

        var notificationDb = scope.ServiceProvider.GetService<NotificationDbContext>();
        if (notificationDb is not null)
        {
            await MigrateDatabaseAsync(notificationDb, cancellationToken);
        }

        var mediaDb = scope.ServiceProvider.GetService<MediaDbContext>();
        if (mediaDb is not null)
        {
            await MigrateDatabaseAsync(mediaDb, cancellationToken);
        }

        // Inventory + MapDefinition: có migrations riêng nhưng trước đây bị thiếu trong
        // bootstrap -> container với DB sạch không có bảng inventory_units/buckets
        // (snapshot availability 500, holds fail). Migrate cùng lúc với các module khác.
        var inventoryDb = scope.ServiceProvider.GetService<InventoryDbContext>();
        if (inventoryDb is not null)
        {
            await MigrateDatabaseAsync(inventoryDb, cancellationToken);
        }

        var mapDefinitionDb = scope.ServiceProvider.GetService<MapDefinitionDbContext>();
        if (mapDefinitionDb is not null)
        {
            await MigrateDatabaseAsync(mapDefinitionDb, cancellationToken);
        }

        var catalogDb = scope.ServiceProvider.GetService<CatalogDbContext>();
        if (catalogDb is not null)
        {
            // Show-map migrations preflight and copy the exact assigned historical snapshot.
            // Never recreate missing historical maps from a mutable venue during startup.
            await MigrateDatabaseAsync(catalogDb, cancellationToken);
        }

        // Booking (VAN_HANH-002): trước đây bị bỏ sót trong bootstrap nên DB sạch
        // thiếu schema booking_* (holds/hold_items/booking_idempotency_records/orders...)
        // dù migration InitialBookingSchema đã tồn tại. Clean deploy giờ có đủ schema.
        // Booking chỉ dùng UUID mềm tham chiếu sang module khác nên migrate độc lập;
        // chạy sau các module chính để tránh thứ tự phụ thuộc không mong muốn.
        var bookingDb = scope.ServiceProvider.GetService<BookingDbContext>();
        if (bookingDb is not null)
        {
            await MigrateDatabaseAsync(bookingDb, cancellationToken);
        }

        var paymentDb = scope.ServiceProvider.GetService<PaymentDbContext>();
        if (paymentDb is not null)
        {
            await MigrateDatabaseAsync(paymentDb, cancellationToken);
        }

        // Ticketing: `tickets` có FK sang `order_items` của Booking, nên PHẢI migrate sau
        // Booking — container với DB sạch không có bảng order_items thì FK không tạo được.
        var ticketingDb = scope.ServiceProvider.GetService<TicketingDbContext>();
        if (ticketingDb is not null)
        {
            await MigrateDatabaseAsync(ticketingDb, cancellationToken);
        }

        // Admission (ADMISSION-001..003): `check_ins` có FK sang `tickets` của Ticketing nên
        // PHẢI migrate sau Ticketing. Rollback thì ngược lại: Admission trước, Ticketing sau.
        var admissionDb = scope.ServiceProvider.GetService<AdmissionDbContext>();
        if (admissionDb is not null)
        {
            await MigrateDatabaseAsync(admissionDb, cancellationToken);
        }

        await EnsureInboxOutboxTablesAsync(app.Configuration, cancellationToken);

        // Nhiều truy vấn trong module Identity dùng tên bảng không qualify (sessions,
        // organization_members, outbox_events...). Trước đây DDL consolidated đặt
        // search_path ở mức database; nay migration sở hữu schema nên đặt lại tường minh
        // (chỉ áp dụng cho kết nối mới, không phải DDL bảng).
        await using (var searchPathConn = new NpgsqlConnection(connectionString))
        {
            await searchPathConn.OpenAsync(cancellationToken);
            await using var setSearchPath = new NpgsqlCommand("""
                DO $$
                BEGIN
                    EXECUTE format('ALTER DATABASE %I SET search_path TO public, identity, auth', current_database());
                END $$;
                """, searchPathConn);
            await setSearchPath.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private static async Task<NpgsqlConnection> AcquirePersistenceMigrationLockAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        // A session advisory lock serializes migrations across app processes, including
        // migrations with CREATE/DROP INDEX CONCURRENTLY that cannot use a transaction.
        // Disable pooling so closing this dedicated session always releases the lock.
        var unpooledConnectionString = new NpgsqlConnectionStringBuilder(connectionString)
        {
            Pooling = false
        }.ConnectionString;
        var connection = new NpgsqlConnection(unpooledConnectionString);

        try
        {
            await connection.OpenAsync(cancellationToken);
            while (true)
            {
                await using var command = new NpgsqlCommand(
                    "SELECT pg_try_advisory_lock(hashtext('ticketing.persistence.bootstrap')::bigint);",
                    connection);
                if (await command.ExecuteScalarAsync(cancellationToken) is true)
                {
                    return connection;
                }

                await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken);
            }
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private static Task MigrateDatabaseAsync(
        DbContext db,
        CancellationToken cancellationToken,
        string? targetMigration = null)
    {
        // Concurrent index builds may take longer than the provider's 30 second default.
        db.Database.SetCommandTimeout(TimeSpan.FromMinutes(15));
        return db.Database.MigrateAsync(targetMigration, cancellationToken);
    }

    private static async Task SeedOpenIddictApplicationsAsync(
        IServiceProvider services,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        await OpenIddictSeedLock.WaitAsync(cancellationToken);
        try
        {
            var scopes = services.GetRequiredService<IOpenIddictScopeManager>();
            foreach (var descriptor in BuildOpenIddictScopeDescriptors())
            {
                if (await scopes.FindByNameAsync(descriptor.Name!, cancellationToken) is null)
                {
                    await scopes.CreateAsync(descriptor, cancellationToken);
                }
            }

            var manager = services.GetRequiredService<IOpenIddictApplicationManager>();
            foreach (var descriptor in BuildOpenIddictApplicationDescriptors(configuration))
            {
                await CreateIfMissingAsync(manager, descriptor, cancellationToken);
            }
        }
        finally
        {
            OpenIddictSeedLock.Release();
        }
    }

    internal static OpenIddictScopeDescriptor[] BuildOpenIddictScopeDescriptors() =>
    [
        new() { Name = OpenIddictConstants.Scopes.OpenId, DisplayName = "OpenID" },
        new() { Name = OpenIddictConstants.Scopes.Profile, DisplayName = "Profile" },
        new() { Name = OpenIddictConstants.Scopes.Email, DisplayName = "Email" },
        new() { Name = "ticketing-api", DisplayName = "Ticketing API", Resources = { "ticketing-api" } },
        new()
        {
            Name = NotificationPermissions.InternalSend,
            DisplayName = "Send internal SignalR notifications",
            Resources = { "ticketing-api" }
        }
    ];

    internal static OpenIddictApplicationDescriptor[] BuildOpenIddictApplicationDescriptors(IConfiguration configuration)
    {
        var bff = new OpenIddictApplicationDescriptor
        {
            ClientId = configuration["AuthServer:BffClientId"] ?? "ticketing-bff",
            ClientSecret = configuration["AuthServer:BffClientSecret"],
            ClientType = OpenIddictConstants.ClientTypes.Public,
            DisplayName = "Ticketing BFF",
            ConsentType = OpenIddictConstants.ConsentTypes.Explicit
        };
        var authServer = configuration.GetSection("AuthServer").Get<AuthServerOptions>() ?? new AuthServerOptions();
        bff.RedirectUris.UnionWith(authServer.AllowedRedirectUris.Select(value => new Uri(value, UriKind.Absolute)));
        bff.PostLogoutRedirectUris.UnionWith(authServer.AllowedPostLogoutRedirectUris.Select(value => new Uri(value, UriKind.Absolute)));
        bff.Permissions.UnionWith([
            OpenIddictConstants.Permissions.Endpoints.Authorization,
            OpenIddictConstants.Permissions.Endpoints.Token,
            OpenIddictConstants.Permissions.Endpoints.EndSession,
            OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode,
            OpenIddictConstants.Permissions.GrantTypes.RefreshToken,
            OpenIddictConstants.Permissions.ResponseTypes.Code,
            OpenIddictConstants.Permissions.Scopes.Email,
            OpenIddictConstants.Permissions.Scopes.Profile,
            OpenIddictConstants.Permissions.Prefixes.Scope + "ticketing-api"]);
        bff.Requirements.Add(OpenIddictConstants.Requirements.Features.ProofKeyForCodeExchange);

        var machine = new OpenIddictApplicationDescriptor
        {
            ClientId = "ticketing-machine-test",
            ClientSecret = configuration["AuthServer:MachineClientSecret"] ?? "development-only-machine-secret",
            ClientType = OpenIddictConstants.ClientTypes.Confidential,
            DisplayName = "Ticketing machine test client"
        };
        machine.Permissions.UnionWith([
            OpenIddictConstants.Permissions.Endpoints.Token,
            OpenIddictConstants.Permissions.GrantTypes.ClientCredentials,
            OpenIddictConstants.Permissions.Prefixes.Scope + "ticketing-api",
        ]);

        var pipeline = new OpenIddictApplicationDescriptor
        {
            ClientId = "ticketbox-pipeline",
            ClientType = OpenIddictConstants.ClientTypes.Public,
            ApplicationType = OpenIddictConstants.ApplicationTypes.Native,
            ConsentType = OpenIddictConstants.ConsentTypes.Explicit,
            DisplayName = "Vemoi Ticketbox Pipeline"
        };
        pipeline.RedirectUris.Add(new Uri("http://127.0.0.1:48763/callback"));
        pipeline.Permissions.UnionWith([
            OpenIddictConstants.Permissions.Endpoints.Authorization,
            OpenIddictConstants.Permissions.Endpoints.Token,
            OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode,
            OpenIddictConstants.Permissions.ResponseTypes.Code,
            OpenIddictConstants.Permissions.Prefixes.Scope + "ticketing-api"]);
        pipeline.Requirements.Add(OpenIddictConstants.Requirements.Features.ProofKeyForCodeExchange);
        var applications = new List<OpenIddictApplicationDescriptor> { bff, machine, pipeline };
        var notificationServiceSecret = configuration["AuthServer:NotificationServiceClientSecret"];
        if (!string.IsNullOrWhiteSpace(notificationServiceSecret))
        {
            var notificationService = new OpenIddictApplicationDescriptor
            {
                ClientId = "ticketing-notification-service",
                ClientSecret = notificationServiceSecret,
                ClientType = OpenIddictConstants.ClientTypes.Confidential,
                DisplayName = "Ticketing notification service"
            };
            notificationService.Permissions.UnionWith([
                OpenIddictConstants.Permissions.Endpoints.Token,
                OpenIddictConstants.Permissions.GrantTypes.ClientCredentials,
                OpenIddictConstants.Permissions.Prefixes.Scope + "ticketing-api",
                OpenIddictConstants.Permissions.Prefixes.Scope + NotificationPermissions.InternalSend]);
            applications.Add(notificationService);
        }

        return applications.ToArray();
    }

    private static async Task CreateIfMissingAsync(
        IOpenIddictApplicationManager manager,
        OpenIddictApplicationDescriptor descriptor,
        CancellationToken cancellationToken)
    {
        var existing = await manager.FindByClientIdAsync(descriptor.ClientId!, cancellationToken);
        if (existing is null)
        {
            await manager.CreateAsync(descriptor, cancellationToken);
            return;
        }

        await manager.UpdateAsync(existing, descriptor, cancellationToken);
    }

    internal static async Task<bool> CreateIfMissingAsync(
        string clientId,
        Func<string, ValueTask<object?>> findByClientId,
        Func<Task> create,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (await findByClientId(clientId) is not null)
        {
            return false;
        }

        await create();
        return true;
    }

    private static async Task EnsureInboxOutboxTablesAsync(
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        var connectionString = configuration.GetConnectionString("Postgres");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        const string lockSql = "SELECT pg_advisory_lock(hashtext('ticketing.inbox-outbox.ddl')::bigint);";
        const string unlockSql = "SELECT pg_advisory_unlock(hashtext('ticketing.inbox-outbox.ddl')::bigint);";
        await using (var lockCommand = new NpgsqlCommand(lockSql, connection))
            await lockCommand.ExecuteNonQueryAsync(cancellationToken);

        try
        {
        await using var command = new NpgsqlCommand(
            """
            CREATE TABLE IF NOT EXISTS outbox_messages (
                id uuid PRIMARY KEY,
                aggregate_type text NOT NULL,
                aggregate_id text NOT NULL,
                event_type text NOT NULL,
                payload_json jsonb NOT NULL,
                occurred_at timestamp with time zone NOT NULL DEFAULT now(),
                published_at timestamp with time zone,
                attempts integer NOT NULL DEFAULT 0,
                next_attempt_at timestamp with time zone NOT NULL DEFAULT now(),
                lease_until timestamp with time zone,
                last_error text,
                quarantined_at timestamp with time zone,
                quarantine_reason text,
                correlation_id text,
                dismissed_at timestamp with time zone
            );

            -- Upgrade cho DB đã tồn tại trước khi có cột lease/quarantine (idempotent).
            ALTER TABLE outbox_messages ADD COLUMN IF NOT EXISTS lease_until timestamp with time zone;
            ALTER TABLE outbox_messages ADD COLUMN IF NOT EXISTS quarantined_at timestamp with time zone;
            ALTER TABLE outbox_messages ADD COLUMN IF NOT EXISTS quarantine_reason text;
            ALTER TABLE outbox_messages ADD COLUMN IF NOT EXISTS correlation_id text;
            ALTER TABLE outbox_messages ADD COLUMN IF NOT EXISTS dismissed_at timestamp with time zone;

            CREATE INDEX IF NOT EXISTS outbox_messages_pending_idx
                ON outbox_messages (next_attempt_at)
                WHERE published_at IS NULL;

            CREATE INDEX IF NOT EXISTS outbox_messages_active_pending_idx
                ON outbox_messages (next_attempt_at)
                WHERE published_at IS NULL AND quarantined_at IS NULL;

            CREATE INDEX IF NOT EXISTS outbox_messages_oldest_pending_idx
                ON outbox_messages (occurred_at)
                WHERE published_at IS NULL AND quarantined_at IS NULL;

            CREATE INDEX IF NOT EXISTS outbox_messages_quarantine_idx
                ON outbox_messages (quarantined_at)
                WHERE published_at IS NULL AND quarantined_at IS NOT NULL AND dismissed_at IS NULL;

            CREATE INDEX IF NOT EXISTS outbox_messages_published_retention_idx
                ON outbox_messages (published_at, id)
                WHERE published_at IS NOT NULL AND quarantined_at IS NULL AND lease_until IS NULL AND dismissed_at IS NULL;

            CREATE TABLE IF NOT EXISTS outbox_admin_actions (
                id uuid PRIMARY KEY,
                message_id uuid NOT NULL,
                action text NOT NULL CHECK (action IN ('replay', 'dismiss')),
                actor text NOT NULL,
                reason text NOT NULL,
                at timestamp with time zone NOT NULL DEFAULT now()
            );
            CREATE INDEX IF NOT EXISTS outbox_admin_actions_message_idx
                ON outbox_admin_actions (message_id, at DESC);

            CREATE TABLE IF NOT EXISTS inbox_messages (
                consumer text NOT NULL,
                message_id text NOT NULL,
                processed_at timestamp with time zone DEFAULT now(),
                result_hash text,
                lease_until timestamp with time zone,
                claim_token uuid,
                CONSTRAINT inbox_messages_pk PRIMARY KEY (consumer, message_id)
            );

            ALTER TABLE inbox_messages ALTER COLUMN processed_at DROP NOT NULL;
            ALTER TABLE inbox_messages ADD COLUMN IF NOT EXISTS lease_until timestamp with time zone;
            ALTER TABLE inbox_messages ADD COLUMN IF NOT EXISTS claim_token uuid;

            -- Cutover chỉ áp dụng cho DB cũ (identity.outbox_events dạng legacy có retry_count).
            -- Trên DB mới, schema identity được tạo dạng consolidated (không có retry_count)
            -- nên phải bỏ qua, nếu không migration cutover sẽ chết trên cột không tồn tại.
            DO $$
            BEGIN
            IF EXISTS (
                SELECT 1 FROM information_schema.columns
                WHERE table_schema = 'identity' AND table_name = 'outbox_events' AND column_name = 'retry_count'
            ) THEN
            WITH moved AS (
                INSERT INTO outbox_messages (
                    id, aggregate_type, aggregate_id, event_type, payload_json,
                    occurred_at, published_at, attempts, next_attempt_at, last_error)
                SELECT
                    e.id,
                    'identity.user',
                    COALESCE(e.payload_json::jsonb ->> 'userId', e.id::text),
                    e.event_type,
                    e.payload_json::jsonb,
                    e.created_at,
                    NULL,
                    e.retry_count,
                    now(),
                    NULL
                FROM identity.outbox_events e
                WHERE e.status = 'pending'
                  AND e.event_type IN (
                    'identity.email_confirmation_requested',
                    'identity.password_reset_requested')
                  AND NOT EXISTS (
                    SELECT 1 FROM outbox_messages m WHERE m.id = e.id)
                RETURNING id
            )
            UPDATE identity.outbox_events e
            SET status = 'published',
                published_at = now()
            FROM moved
            WHERE e.id = moved.id;
            END IF;
            END $$;
            """,
            connection);

        await command.ExecuteNonQueryAsync(cancellationToken);
        }
        finally
        {
            await using var unlockCommand = new NpgsqlCommand(unlockSql, connection);
            await unlockCommand.ExecuteNonQueryAsync(CancellationToken.None);
        }
    }
}
