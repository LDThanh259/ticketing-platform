using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using System.IO;
using System.Security.Cryptography.X509Certificates;
using Ticketing.Identity.Application;
using Ticketing.Identity.Domain;
using Ticketing.Identity.Infrastructure;
using Ticketing.Identity.Infrastructure.Persistence;
using Ticketing.Identity.Infrastructure.Persistence.Auth;
using Ticketing.Infrastructure.Auditing;

namespace Ticketing.Identity;

public static class IdentityModuleExtensions
{
    /// <summary>
    /// Registers all Identity module services:
    ///   Application: SessionService
    ///   Infrastructure: ISessionStore (InMemory or Postgres), IUserProvisioningService, IOrgAuthorizationService
    ///   Domain: OrgMemberHandler authorization policy
    ///   Auth: JWT bearer validation via JwtBearer (issuer, audience, JWKS signature, expiry)
    /// </summary>
    public static IServiceCollection AddIdentityModule(
        this IServiceCollection services,
        IConfiguration configuration,
        string environmentName = "Production")
    {
        // Config POCOs
        var jwt = configuration.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
        jwt.Validate();
        services.AddSingleton(jwt);
        services.AddSingleton(configuration.GetSection("Auth").Get<AuthOptions>() ?? new AuthOptions());

        var authServer = configuration.GetSection("AuthServer").Get<AuthServerOptions>() ?? new AuthServerOptions();
        if (!Uri.TryCreate(authServer.Issuer, UriKind.Absolute, out var issuer))
        {
            throw new InvalidOperationException("AuthServer:Issuer must be an absolute URI.");
        }

        var isDevelopment = string.Equals(environmentName, "Development", StringComparison.OrdinalIgnoreCase);
        if (!isDevelopment && issuer.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException("AuthServer:Issuer must use HTTPS outside Development.");
        }

        if (!isDevelopment && string.IsNullOrWhiteSpace(authServer.DataProtectionKeyPath))
        {
            throw new InvalidOperationException("AuthServer:DataProtectionKeyPath is required outside Development.");
        }

        services.AddSingleton(authServer);
        services.AddHealthChecks()
            .AddCheck<AuthServerReadinessCheck>("auth-server-config-ready");
        services.AddOpenIddict()
            .AddServer(options =>
            {
                options.SetIssuer(issuer)
                    .SetAuthorizationEndpointUris("/connect/authorize")
                    .SetTokenEndpointUris("/connect/token")
                    .SetRevocationEndpointUris("/connect/revocation")
                    .SetLogoutEndpointUris("/connect/logout")
                    .AllowAuthorizationCodeFlow()
                    .AllowRefreshTokenFlow()
                    .AllowClientCredentialsFlow()
                    .RequireProofKeyForCodeExchange();

                if (isDevelopment)
                {
                    options.AddDevelopmentEncryptionCertificate()
                        .AddDevelopmentSigningCertificate();
                }
                else
                {
                    if (string.IsNullOrWhiteSpace(authServer.SigningCertificatePath))
                    {
                        throw new InvalidOperationException("AuthServer:SigningCertificatePath is required outside Development.");
                    }

                    var certificate = X509CertificateLoader.LoadPkcs12FromFile(
                        authServer.SigningCertificatePath,
                        authServer.SigningCertificatePassword,
                        X509KeyStorageFlags.MachineKeySet | X509KeyStorageFlags.EphemeralKeySet);
                    options.AddEncryptionCertificate(certificate)
                        .AddSigningCertificate(certificate);
                }

                var aspNetCore = options.UseAspNetCore();
                if (isDevelopment)
                {
                    aspNetCore.DisableTransportSecurityRequirement();
                }
            });

        // Identity options — bind sớm một lần cho guard + các nhánh dùng chung.
        var identityOptions = configuration.GetSection("Identity").Get<TicketingIdentityOptions>() ?? new TicketingIdentityOptions();
        if (!identityOptions.RequireValidJwt)
        {
            throw new InvalidOperationException(
                "Identity:RequireValidJwt=false is not supported; JWT validation is mandatory (Phase 1).");
        }

        services.AddSingleton(identityOptions);

        // MFA policy options (IDENTITY-042) — "Identity:Mfa". Bound sớm một lần
        // để policy handler + startup guard dùng chung.
        var mfaOptions = configuration.GetSection("Identity:Mfa").Get<MfaOptions>() ?? new MfaOptions();
        services.AddSingleton(mfaOptions);

        // Authentication: real JWT/OIDC validation. A token that fails issuer,
        // audience, signature (JWKS) or lifetime checks is rejected with 401 —
        // there is no scaffold fallback that fabricates an identity.
        services.AddAuthentication("Bearer")
            .AddJwtBearer("Bearer", options =>
            {
                options.Authority = jwt.Authority;
                options.Audience = jwt.Audience;
                options.RequireHttpsMetadata = jwt.RequireHttpsMetadata;
                options.MapInboundClaims = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = jwt.Authority,
                    ValidateAudience = true,
                    ValidAudience = jwt.Audience,
                    ValidateIssuerSigningKey = true,
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = "preferred_username",
                    RoleClaimType = "roles"
                };
            });

        // Authorization policies
        services.AddAuthorization(options =>
        {
            options.AddPolicy("Customer", policy => policy.RequireRole("customer"));
            options.AddPolicy("Organizer", policy => policy.RequireRole("organizer"));
            options.AddPolicy("Admin", policy => policy.RequireRole("admin"));
            options.AddPolicy("OrgMember", policy => policy.Requirements.Add(new OrgMemberRequirement()));
            options.AddPolicy("RequirePermission", policy => policy.Requirements.Add(new PermissionRequirement()));
            // IDENTITY-042: endpoint đặc quyền yêu cầu phiên xác thực MẠNH (MFA).
            // Bằng chứng acr/amr chỉ đọc từ token do server validate (session BFF
            // hoặc bearer JWT đã kiểm chữ ký) — handler không bao giờ tin client.
            options.AddPolicy("PrivilegedMfa", policy => policy.Requirements.Add(new PrivilegedMfaRequirement()));
        });
        services.AddSingleton<IAuthorizationHandler, OrgMemberHandler>();
        services.AddSingleton<IAuthorizationHandler, PermissionAuthorizationHandler>();
        services.AddSingleton<IAuthorizationHandler, PrivilegedMfaAuthorizationHandler>();

        // Infrastructure
        var postgresConnection = configuration.GetConnectionString("Postgres");
        if (string.IsNullOrWhiteSpace(postgresConnection))
        {
            services.AddSingleton<ISessionStore, InMemorySessionStore>();
            services.AddSingleton<IUserProvisioningService>(sp => new InMemoryUserProvisioningService(sp.GetRequiredService<InMemoryUserStore>()));
            services.AddSingleton<IUserStatusService>(sp => new InMemoryUserStatusService(sp.GetRequiredService<InMemoryUserStore>()));
            services.AddSingleton<InMemoryRbacStore>();
            services.AddSingleton<InMemoryUserStore>();
            services.AddSingleton<IAuditLogService, InMemoryAuditLogService>();
            services.AddSingleton<IOrgAuthorizationService, InMemoryOrgAuthorizationService>();
            services.AddSingleton<IRoleService, InMemoryRoleService>();
            services.AddSingleton<IPermissionService, InMemoryPermissionService>();
            services.AddSingleton<IUserRoleService>(sp => new InMemoryUserRoleService(
                sp.GetRequiredService<InMemoryRbacStore>(),
                new Lazy<IPermissionCache>(() => sp.GetRequiredService<IPermissionCache>()),
                sp.GetRequiredService<IAuditLogService>()));
            services.AddSingleton<IUserPermissionService>(sp => new InMemoryUserPermissionService(
                sp.GetRequiredService<InMemoryRbacStore>(),
                new Lazy<IPermissionCache>(() => sp.GetRequiredService<IPermissionCache>()),
                sp.GetRequiredService<IAuditLogService>()));
            services.AddSingleton<IUserAdminService>(sp => new InMemoryUserAdminService(
                sp.GetRequiredService<InMemoryUserStore>(),
                sp.GetRequiredService<ISessionStore>(),
                new Lazy<IPermissionCache>(() => sp.GetRequiredService<IPermissionCache>()),
                sp.GetRequiredService<IAuditLogService>()));
            services.AddSingleton<ICutoverStateStore, InMemoryCutoverStateStore>();
            services.AddSingleton<IIdentitySeeder>(sp => new InMemoryIdentitySeeder(
                sp.GetRequiredService<InMemoryRbacStore>(),
                sp.GetRequiredService<IRoleService>(),
                sp.GetRequiredService<IPermissionService>()));
            services.AddSingleton<IBootstrapAdminService>(sp => new InMemoryBootstrapAdminService(
                sp.GetRequiredService<InMemoryRbacStore>(),
                sp.GetRequiredService<InMemoryUserStore>(),
                sp.GetRequiredService<IUserRoleService>(),
                identityOptions));
            services.AddSingleton<ILegacySessionInvalidationJob>(sp => new InMemoryLegacySessionInvalidationJob(
                sp.GetRequiredService<InMemorySessionStore>(),
                sp.GetRequiredService<ICutoverStateStore>(),
                identityOptions));
        }
        else
        {
            services.AddSingleton<ISessionStore, PostgresSessionStore>();
            services.AddSingleton<IAuditLogWriter>(sp => new IdentityAuditLogWriter(postgresConnection));
            services.AddSingleton<IAuditLogService>(sp => new PostgresAuditLogService(
                sp.GetRequiredService<IAuditLogWriter>(),
                postgresConnection));
            services.AddSingleton<IUserProvisioningService, PostgresUserProvisioningService>();
            services.AddSingleton<IUserStatusService, PostgresUserStatusService>();
            services.AddSingleton<IOrgAuthorizationService, PostgresOrgAuthorizationService>();
            services.AddSingleton<IRoleService, PostgresRoleService>();
            services.AddSingleton<IPermissionService, PostgresPermissionService>();
            services.AddSingleton<IUserRoleService>(sp => new PostgresUserRoleService(
                configuration,
                new Lazy<IPermissionCache>(() => sp.GetRequiredService<IPermissionCache>()),
                sp.GetRequiredService<IAuditLogService>()));
            services.AddSingleton<IUserPermissionService>(sp => new PostgresUserPermissionService(
                configuration,
                new Lazy<IPermissionCache>(() => sp.GetRequiredService<IPermissionCache>()),
                sp.GetRequiredService<IAuditLogService>()));
            services.AddSingleton<IUserAdminService>(sp => new PostgresUserAdminService(
                configuration,
                sp.GetRequiredService<ISessionStore>(),
                new Lazy<IPermissionCache>(() => sp.GetRequiredService<IPermissionCache>()),
                sp.GetRequiredService<IAuditLogService>()));
            services.AddDbContext<IdentityDbContext>(db => db.UseNpgsql(postgresConnection));
            services.AddDbContext<AuthDbContext>(db =>
            {
                db.UseNpgsql(postgresConnection);
                db.UseOpenIddict<Guid>();
            });
            services.AddOpenIddict()
                .AddCore(options => options.UseEntityFrameworkCore()
                    .UseDbContext<AuthDbContext>());
            services.AddSingleton<ICutoverStateStore, PostgresCutoverStateStore>();
            services.AddSingleton<IIdentitySeeder, PostgresIdentitySeeder>();
            services.AddSingleton<IBootstrapAdminService>(sp => new PostgresBootstrapAdminService(configuration, identityOptions));
            services.AddSingleton<ILegacySessionInvalidationJob>(sp => new PostgresLegacySessionInvalidationJob(
                configuration,
                sp.GetRequiredService<ICutoverStateStore>(),
                identityOptions));
            services.AddHostedService<IdentityBootstrapWorker>();
        }

        // Permission decision: cache 2 lớp (role snapshot theo permission_version +
        // user permission set có invalidation) → Bước A gom / Bước B quyết định.
        // (TicketingIdentityOptions đã được đăng ký ở đầu AddIdentityModule.)
        services.AddSingleton<IPermissionCache>(sp => new TwoLayerPermissionCache(
            sp.GetRequiredService<IRoleService>(),
            sp.GetRequiredService<IUserRoleService>(),
            sp.GetRequiredService<IUserPermissionService>(),
            sp.GetRequiredService<TicketingIdentityOptions>(),
            sp.GetService<Ticketing.Infrastructure.Caching.ICacheStore>(),
            sp.GetService<Ticketing.Infrastructure.Caching.IKeyedLockProvider>()));
        services.AddSingleton<IAuthorizationDecisionService, AuthorizationDecisionService>();

        // Session OIDC HTTP client
        services.AddHttpClient("oidc", client =>
        {
            client.BaseAddress = new Uri(jwt.Authority.TrimEnd('/') + "/");
            client.DefaultRequestHeaders.Accept.Add(
                new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
        });

        // Application services
        services.AddSingleton<SessionService>();

        // Data protection (needed by SessionStore and OIDC state codec)
        var dataProtection = services.AddDataProtection();
        if (!isDevelopment)
        {
            dataProtection.PersistKeysToFileSystem(new DirectoryInfo(authServer.DataProtectionKeyPath!));
        }

        return services;
    }
}
