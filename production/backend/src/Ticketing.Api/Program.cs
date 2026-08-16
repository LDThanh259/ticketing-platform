using Ticketing.Admission;
using Ticketing.Booking;
using Ticketing.Catalog;
using Ticketing.Identity;
using Ticketing.Identity.Infrastructure;
using Ticketing.Infrastructure;
using Ticketing.Infrastructure.Middleware;
using Ticketing.Inventory;
using Ticketing.MapDefinition;
using Ticketing.Notification;
using Ticketing.Notification.Api.Hubs;
using Ticketing.Payment;
using Ticketing.Ticketing;

namespace Ticketing.Api;

public class Program
{
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        // Core Controllers
        builder.Services.AddControllers(options => options.Filters.Add<BaseExceptionFilter>());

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

        // Hosted Services
        builder.Services.AddHostedService<OutboxWorker>();

        var app = builder.Build();

        // Global Middleware Pipeline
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
}
