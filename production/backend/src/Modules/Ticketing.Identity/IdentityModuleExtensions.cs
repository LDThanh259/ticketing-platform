using Microsoft.AspNetCore.Authorization;
using Ticketing.Identity.Application;
using Ticketing.Identity.Domain;
using Ticketing.Identity.Infrastructure;

namespace Ticketing.Identity;

public static class IdentityModuleExtensions
{
    /// <summary>
    /// Registers all Identity module services:
    ///   Application: SessionService
    ///   Infrastructure: ISessionStore (InMemory or Postgres), IOrgAuthorizationService
    ///   Domain: OrgMemberHandler authorization policy
    ///   Auth: Bearer token handler, JWT options, Auth options
    /// </summary>
    public static IServiceCollection AddIdentityModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // Config POCOs
        var jwt = configuration.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
        jwt.Validate();
        services.AddSingleton(jwt);
        services.AddSingleton(configuration.GetSection("Auth").Get<AuthOptions>() ?? new AuthOptions());

        // Authentication
        services.AddAuthentication("Bearer")
            .AddScheme<BearerTokenAuthenticationOptions, BearerTokenAuthenticationHandler>(
                "Bearer",
                options =>
                {
                    options.Authority = jwt.Authority;
                    options.Audience = jwt.Audience;
                    options.RequireHttpsMetadata = jwt.RequireHttpsMetadata;
                });

        // Authorization policies
        services.AddAuthorization(options =>
        {
            options.AddPolicy("Customer", policy => policy.RequireRole("customer"));
            options.AddPolicy("Organizer", policy => policy.RequireRole("organizer"));
            options.AddPolicy("Admin", policy => policy.RequireRole("admin"));
            options.AddPolicy("OrgMember", policy => policy.Requirements.Add(new OrgMemberRequirement()));
        });
        services.AddSingleton<IAuthorizationHandler, OrgMemberHandler>();

        // Infrastructure
        var postgresConnection = configuration.GetConnectionString("Postgres");
        if (string.IsNullOrWhiteSpace(postgresConnection))
        {
            services.AddSingleton<ISessionStore, InMemorySessionStore>();
        }
        else
        {
            services.AddSingleton<ISessionStore, PostgresSessionStore>();
        }

        services.AddSingleton<IOrgAuthorizationService, OrgAuthorizationService>();

        // Session OIDC HTTP client
        services.AddHttpClient("oidc", client =>
        {
            client.BaseAddress = new Uri(jwt.Authority);
            client.DefaultRequestHeaders.Accept.Add(
                new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
        });

        // Application services
        services.AddSingleton<SessionService>();

        // Data protection (needed by SessionStore and OIDC state codec)
        services.AddDataProtection();

        return services;
    }
}
