using Microsoft.EntityFrameworkCore;
using Npgsql;
using Ticketing.Admission;
using Ticketing.Booking;
using Ticketing.Catalog;
using Ticketing.Identity;
using Ticketing.Identity.Infrastructure;
using Ticketing.Identity.Infrastructure.Persistence;
using Ticketing.Infrastructure;
using Ticketing.Infrastructure.Middleware;
using Ticketing.Inventory;
using Ticketing.MapDefinition;
using Ticketing.Media;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Media.Infrastructure.Persistence;
using Ticketing.Notification;
using Ticketing.Notification.Api.Hubs;
using Ticketing.Notification.Infrastructure.Persistence;
using Ticketing.Payment;
using Ticketing.Ticketing;

namespace Ticketing.Api;

public class Program
{
    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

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

        // Register Independent Modules
        builder.Services.AddIdentityModule(builder.Configuration);
        builder.Services.AddNotificationModule(builder.Configuration);
        builder.Services.AddCatalogModule(builder.Configuration);
        builder.Services.AddMapDefinitionModule(builder.Configuration);
        builder.Services.AddInventoryModule(builder.Configuration);
        builder.Services.AddBookingModule(builder.Configuration);
        builder.Services.AddPaymentModule(builder.Configuration);
        builder.Services.AddTicketingModule(builder.Configuration);
        builder.Services.AddAdmissionModule(builder.Configuration);
        builder.Services.AddMediaModule(builder.Configuration);

        // Hosted Services
        builder.Services.AddHostedService<OutboxWorker>();

        var app = builder.Build();

        await BootstrapPersistenceAsync(app);

        // Global Middleware Pipeline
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
        app.UseMiddleware<CsrfMiddleware>();
        app.UseMiddleware<SessionAuthenticationMiddleware>();
        app.UseMiddleware<IdentityRateLimitMiddleware>();

        app.UseAuthentication();
        app.UseAuthorization();

        app.MapControllers();
        app.MapHub<NotificationHub>("/hubs/notifications");

        app.Run();
    }

    private static async Task BootstrapPersistenceAsync(WebApplication app)
    {
        if (!app.Configuration.GetValue<bool>("Migrations:ApplyOnStartup", false))
        {
            return;
        }

        // Chỉ migrate khi có relational DB thật (Postgres). Trong chế độ InMemory
        // (test/dev không có connection string) các DbContext dùng InMemory provider
        // — relational methods (MigrateAsync) không được hỗ trợ, nên bỏ qua.
        var connectionString = app.Configuration.GetConnectionString("Postgres");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        await using var scope = app.Services.CreateAsyncScope();
        var cancellationToken = app.Lifetime.ApplicationStopping;

        var identityDb = scope.ServiceProvider.GetService<IdentityDbContext>();
        if (identityDb is not null)
        {
            await identityDb.Database.MigrateAsync(cancellationToken);
        }

        var notificationDb = scope.ServiceProvider.GetService<NotificationDbContext>();
        if (notificationDb is not null)
        {
            await notificationDb.Database.MigrateAsync(cancellationToken);
        }

        var mediaDb = scope.ServiceProvider.GetService<MediaDbContext>();
        if (mediaDb is not null)
        {
            await mediaDb.Database.MigrateAsync(cancellationToken);
        }

        var catalogDb = scope.ServiceProvider.GetService<CatalogDbContext>();
        if (catalogDb is not null)
        {
            await catalogDb.Database.MigrateAsync(cancellationToken);
        }

        await EnsureInboxOutboxTablesAsync(app.Configuration, cancellationToken);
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
                last_error text
            );

            CREATE INDEX IF NOT EXISTS outbox_messages_pending_idx
                ON outbox_messages (next_attempt_at)
                WHERE published_at IS NULL;

            CREATE TABLE IF NOT EXISTS inbox_messages (
                consumer text NOT NULL,
                message_id text NOT NULL,
                processed_at timestamp with time zone NOT NULL DEFAULT now(),
                result_hash text,
                CONSTRAINT inbox_messages_pk PRIMARY KEY (consumer, message_id)
            );
            """,
            connection);

        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
