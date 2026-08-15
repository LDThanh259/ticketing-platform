namespace Ticketing.Notification;

/// <summary>
/// Composition root extension for the Notification module.
/// Module dependency: Notification -> Core, Infrastructure
///
/// Layer structure:
///   Api/           - Controllers, Request/Response DTOs
///   Application/   - Use cases, email/sms dispatch handlers
///   Domain/        - Notification templates, dispatch rules
///   Infrastructure - SMTP/Twilio/SendGrid adapters, DB persistence
/// </summary>
public static class NotificationModuleExtensions
{
    public static IServiceCollection AddNotificationModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // Register notification services here as email/SMS features are implemented.
        return services;
    }
}
