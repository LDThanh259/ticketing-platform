using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using OpenIddict.Validation.AspNetCore;
using System.Security.Claims;
using System.IdentityModel.Tokens.Jwt;
using System.IO;
using System.Security.Cryptography.X509Certificates;
using Ticketing.Core.Contracts;
using Ticketing.Core.Resources;
using Ticketing.Identity.Application;
using Ticketing.Identity.Application.Import;
using Ticketing.Identity.Domain;
using Ticketing.Identity.Infrastructure;
using Ticketing.Identity.Infrastructure.Import;
using Ticketing.Identity.Infrastructure.Persistence;
using Ticketing.Identity.Infrastructure.Persistence.Auth;
using Ticketing.Infrastructure.Auditing;
using Ticketing.Infrastructure.Outbox;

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

        authServer.ValidateRedirectUris(isDevelopment);
        services.AddSingleton(authServer);
        services.AddHealthChecks()
            .AddCheck<AuthServerReadinessCheck>("auth-server-config-ready", tags: new[] { "readiness" });
        services.AddOpenIddict()
            .AddServer(options =>
            {
                options.SetIssuer(issuer)
                    .SetAuthorizationEndpointUris("/connect/authorize")
                    .SetTokenEndpointUris("/connect/token")
                    .SetRevocationEndpointUris("/connect/revocation")
                    // OpenIddict 6.0: "logout" endpoint đổi tên thành end-session
                    .SetEndSessionEndpointUris("/connect/logout")
                    .SetAccessTokenLifetime(TimeSpan.FromMinutes(10))
                    .SetRefreshTokenLifetime(TimeSpan.FromDays(14))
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

                    // IDENTITY-MIG-013 — key rotation overlap. OpenIddict ký token mới
                    // bằng signing credential có NotAfter xa nhất (xem tài liệu OpenIddict);
                    // JWKS expose cả old+new nên token cũ vẫn được chấp nhận tới hết TTL.
                    // Ops phải đảm bảo certificate MỚI có NotAfter xa hơn certificate cũ.
                    // Encryption đăng ký cả hai để vẫn giải mã được dữ liệu ký bằng key cũ.
                    if (!string.IsNullOrWhiteSpace(authServer.PreviousSigningCertificatePath))
                    {
                        var previousCertificate = X509CertificateLoader.LoadPkcs12FromFile(
                            authServer.PreviousSigningCertificatePath,
                            authServer.PreviousSigningCertificatePassword,
                            X509KeyStorageFlags.MachineKeySet | X509KeyStorageFlags.EphemeralKeySet);
                        options.AddEncryptionCertificate(previousCertificate)
                            .AddSigningCertificate(previousCertificate);
                    }

                    var certificate = X509CertificateLoader.LoadPkcs12FromFile(
                        authServer.SigningCertificatePath,
                        authServer.SigningCertificatePassword,
                        X509KeyStorageFlags.MachineKeySet | X509KeyStorageFlags.EphemeralKeySet);
                    options.AddEncryptionCertificate(certificate)
                        .AddSigningCertificate(certificate);
                }

                var aspNetCore = options.UseAspNetCore();
                aspNetCore.EnableAuthorizationEndpointPassthrough()
                    .EnableEndSessionEndpointPassthrough();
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

        services.AddOpenIddict()
            .AddValidation(options =>
            {
                options.UseLocalServer();
                options.UseAspNetCore();
            });

        // Authentication: "Bearer" remains the default, but only routes to a
        // concrete issuer scheme. Unknown issuers fail closed in the selected handler.
        services.AddAuthentication("Bearer")
            .AddPolicyScheme("Bearer", "Bearer", options =>
            {
                options.ForwardDefaultSelector = context => SelectBearerScheme(
                    context.Request.Headers.Authorization.ToString(),
                    jwt.Authority,
                    authServer.Issuer,
                    authServer.BearerMode);
            })
            .AddJwtBearer("KeycloakBearer", options =>
            {
                options.Authority = jwt.Authority;
                options.Audience = jwt.Audience;
                options.RequireHttpsMetadata = jwt.RequireHttpsMetadata;
                options.MapInboundClaims = false;
                options.TokenValidationParameters = BuildBearerTokenValidationParameters(jwt.Authority, jwt.Audience);
                options.Events = new JwtBearerEvents
                {
                    OnTokenValidated = context =>
                    {
                        NormalizeBearerClaims(context.Principal);
                        return Task.CompletedTask;
                    }
                };
            })
            .AddCookie("ticketing_auth", options =>
            {
                options.Cookie.Name = "ticketing_auth";
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.SecurePolicy = isDevelopment ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
                options.LoginPath = "/auth";
                options.ReturnUrlParameter = "redirect";
                options.ExpireTimeSpan = TimeSpan.FromMinutes(30);
                options.SlidingExpiration = true;
                options.Events = new CookieAuthenticationEvents
                {
                    OnValidatePrincipal = async context =>
                    {
                        var principal = context.Principal;
                        var userIdValue = principal?.FindFirstValue("sub");
                        var ticketStamp = principal?.FindFirstValue("security_stamp");
                        if (!Guid.TryParse(userIdValue, out var userId) || string.IsNullOrWhiteSpace(ticketStamp))
                        {
                            context.RejectPrincipal();
                            return;
                        }

                        var accounts = context.HttpContext.RequestServices.GetRequiredService<IAccountService>();
                        var currentStamp = await accounts.GetSecurityStampAsync(
                            userId,
                            context.HttpContext.RequestAborted);
                        if (!string.Equals(ticketStamp, currentStamp, StringComparison.Ordinal))
                        {
                            context.RejectPrincipal();
                        }
                    }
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
            options.AddPolicy("NotificationInternalSend", policy => policy
                .RequireAuthenticatedUser()
                .RequireAssertion(context => context.User.FindAll("scope")
                    .SelectMany(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    .Contains(NotificationPermissions.InternalSend, StringComparer.Ordinal)));
            // IDENTITY-042: endpoint đặc quyền yêu cầu phiên xác thực MẠNH (MFA).
            // Bằng chứng acr/amr chỉ đọc từ token do server validate (session BFF
            // hoặc bearer JWT đã kiểm chữ ký) — handler không bao giờ tin client.
            options.AddPolicy("PrivilegedMfa", policy => policy.Requirements.Add(new PrivilegedMfaRequirement()));
        });
        services.AddSingleton<IAuthorizationHandler, OrgMemberHandler>();
        services.AddSingleton<IAuthorizationHandler, PermissionAuthorizationHandler>();
        services.AddSingleton<IAuthorizationHandler, PrivilegedMfaAuthorizationHandler>();
        services.AddSingleton<MfaChallengeStore>();

        var postgresConnection = configuration.GetConnectionString("Postgres");
        if (string.IsNullOrWhiteSpace(postgresConnection))
        {
            services.AddDbContext<AuthDbContext>(db =>
            {
                db.UseInMemoryDatabase("auth_inmemory");
                db.UseOpenIddict<Guid>();
            });
            services.AddOpenIddict()
                .AddCore(options => options.UseEntityFrameworkCore()
                    .UseDbContext<AuthDbContext>()
                    .ReplaceDefaultEntities<Guid>());

            services.AddSingleton<ISessionStore, InMemorySessionStore>();
            services.AddSingleton<IUserProvisioningService>(sp => new InMemoryUserProvisioningService(sp.GetRequiredService<InMemoryUserStore>()));
            services.AddSingleton<IUserStatusService>(sp => new InMemoryUserStatusService(sp.GetRequiredService<InMemoryUserStore>()));
            services.AddSingleton<InMemoryRbacStore>();
            services.AddSingleton<InMemoryUserStore>();
            services.AddSingleton<IAuditLogService, InMemoryAuditLogService>();
            services.AddSingleton<IOrgAuthorizationService, InMemoryOrgAuthorizationService>();
            services.AddSingleton<IOrganizationMembershipService, InMemoryOrganizationMembershipService>();
            services.AddSingleton<IOrganizationLifecycleService, InMemoryOrganizationLifecycleService>();
            services.AddSingleton<IRoleService, InMemoryRoleService>();
            services.AddSingleton<IPermissionService>(sp => new InMemoryPermissionService(
                sp.GetRequiredService<InMemoryRbacStore>(),
                new Lazy<IPermissionCache>(() => sp.GetRequiredService<IPermissionCache>())));
            services.AddSingleton<IUserRoleService>(sp => new InMemoryUserRoleService(
                sp.GetRequiredService<InMemoryRbacStore>(),
                new Lazy<IPermissionCache>(() => sp.GetRequiredService<IPermissionCache>()),
                sp.GetRequiredService<IAuditLogService>(),
                sp.GetRequiredService<InMemoryUserStore>()));
            services.AddSingleton<IUserPermissionService>(sp => new InMemoryUserPermissionService(
                sp.GetRequiredService<InMemoryRbacStore>(),
                new Lazy<IPermissionCache>(() => sp.GetRequiredService<IPermissionCache>()),
                sp.GetRequiredService<IAuditLogService>(),
                sp.GetRequiredService<InMemoryUserStore>()));
            services.AddSingleton<IUserAdminService>(sp => new InMemoryUserAdminService(
                sp.GetRequiredService<InMemoryUserStore>(),
                sp.GetRequiredService<ISessionStore>(),
                new Lazy<IPermissionCache>(() => sp.GetRequiredService<IPermissionCache>()),
                sp.GetRequiredService<IAuditLogService>(),
                sp.GetService<IOutboxRepository>()));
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
            services.AddSingleton<IAccountService>(sp => new InMemoryAccountService(
                sp.GetRequiredService<InMemoryUserStore>(),
                sp.GetRequiredService<InMemoryRbacStore>(),
                sp.GetRequiredService<IUserRoleService>(),
                sp.GetRequiredService<ISessionStore>(),
                sp.GetRequiredService<IAuditLogService>(),
                sp.GetRequiredService<MfaOptions>()));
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
            services.AddSingleton<IOrganizationMembershipService, PostgresOrganizationMembershipService>();
            services.AddSingleton<IOrganizationLifecycleService, PostgresOrganizationLifecycleService>();
            services.AddSingleton<IRoleService, PostgresRoleService>();
            services.AddSingleton<IPermissionService>(sp => new PostgresPermissionService(
                configuration,
                new Lazy<IPermissionCache>(() => sp.GetRequiredService<IPermissionCache>())));
            services.AddSingleton<IUserRoleService>(sp => new PostgresUserRoleService(
                configuration,
                new Lazy<IPermissionCache>(() => sp.GetRequiredService<IPermissionCache>()),
                sp.GetRequiredService<IAuditLogService>()));
            services.AddSingleton<IUserPermissionService>(sp => new PostgresUserPermissionService(
                configuration,
                new Lazy<IPermissionCache>(() => sp.GetRequiredService<IPermissionCache>()),
                sp.GetRequiredService<IAuditLogService>()));
            services.AddScoped<IUserAdminService>(sp => new PostgresUserAdminService(
                configuration,
                sp.GetRequiredService<ISessionStore>(),
                new Lazy<IPermissionCache>(() => sp.GetRequiredService<IPermissionCache>()),
                sp.GetRequiredService<IAuditLogService>(),
                sp.GetRequiredService<UserManager<ApplicationUser>>(),
                sp.GetRequiredService<AuthDbContext>(),
                sp.GetRequiredService<IOutboxRepository>()));
            services.AddDbContext<IdentityDbContext>(db =>
            {
                db.UseNpgsql(postgresConnection, o => o.MigrationsHistoryTable("__EFMigrationsHistory", "identity"));
                db.ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
            });
            services.AddDbContext<AuthDbContext>(db =>
            {
                db.UseNpgsql(postgresConnection, o => o.MigrationsHistoryTable("__EFMigrationsHistory", "identity"));
                db.UseOpenIddict<Guid>();
                db.ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
            });
            services.AddIdentityCore<ApplicationUser>(options =>
                {
                    options.SignIn.RequireConfirmedEmail = true;
                    options.Password.RequiredLength = 8;
                    options.Password.RequireDigit = true;
                    options.Password.RequireNonAlphanumeric = true;
                    options.Password.RequireUppercase = false;
                    options.Password.RequireLowercase = false;
                    options.Lockout.AllowedForNewUsers = true;
                    options.Lockout.MaxFailedAccessAttempts = 5;
                    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                    options.Tokens.EmailConfirmationTokenProvider = TokenOptions.DefaultEmailProvider;
                })
                .AddEntityFrameworkStores<AuthDbContext>()
                .AddDefaultTokenProviders();
            services.Configure<DataProtectionTokenProviderOptions>(options =>
                options.TokenLifespan = TimeSpan.FromHours(24));
            services.AddScoped<IAccountService, AccountService>();
            services.AddOpenIddict()
                .AddCore(options => options.UseEntityFrameworkCore()
                    .UseDbContext<AuthDbContext>()
                    // AuthDbContext + migrations dùng entity OpenIddict key Guid
                    // (UseOpenIddict<Guid>). Bắt buộc ReplaceDefaultEntities để store
                    // resolve đúng DbSet<OpenIddict...<Guid>> — nếu thiếu, seed app
                    // trên DB sạch crash "Cannot create a DbSet ... not included in the model".
                    .ReplaceDefaultEntities<Guid>());
            services.AddSingleton<ICutoverStateStore, PostgresCutoverStateStore>();
            services.AddSingleton<IIdentitySeeder, PostgresIdentitySeeder>();
            services.AddSingleton<IBootstrapAdminService>(sp => new PostgresBootstrapAdminService(configuration, identityOptions, sp.GetRequiredService<IServiceScopeFactory>()));
            services.AddSingleton<ILegacySessionInvalidationJob>(sp => new PostgresLegacySessionInvalidationJob(
                configuration,
                sp.GetRequiredService<ICutoverStateStore>(),
                identityOptions));
            services.AddHostedService<IdentityBootstrapWorker>();

            // IDENTITY-MIG-012 — Keycloak user import + forced-reset campaign.
            // Chỉ đăng ký ở nhánh Postgres; worker chạy một lần khi FilePath được cấu hình.
            var importOptions = configuration.GetSection("Identity:KeycloakImport").Get<KeycloakImportOptions>()
                ?? new KeycloakImportOptions();
            services.AddSingleton(importOptions);
            services.AddScoped<IKeycloakUserImportStore, PostgresKeycloakUserImportStore>();
            services.AddScoped<IKeycloakUserResetTokenGenerator, UserManagerKeycloakResetTokenGenerator>();
            services.AddScoped<IKeycloakUserImportService, KeycloakUserImportService>();
            if (importOptions.IsEnabled)
            {
                services.AddHostedService<KeycloakImportWorker>();
            }

            // IDENTITY-MIG-013 — cleanup OpenIddict token/authorization hết hạn theo batch.
            var cleanupOptions = configuration.GetSection("Identity:TokenCleanup").Get<TokenCleanupOptions>()
                ?? new TokenCleanupOptions();
            services.AddSingleton(cleanupOptions);
            if (cleanupOptions.IsEnabled)
            {
                services.AddHostedService<OpenIddictTokenCleanupWorker>();
            }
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
        services.AddSingleton<IOrganizationStaffDirectory, OrganizationStaffDirectory>();
        // Cùng một hiện thực, qua contract của shared kernel, để module không tham chiếu
        // Identity vẫn hỏi được quyền org-scoped.
        services.AddSingleton<IOrgPermissionEvaluator>(
            sp => (AuthorizationDecisionService)sp.GetRequiredService<IAuthorizationDecisionService>());

        // Session OIDC HTTP client
        services.AddHttpClient("oidc", client =>
        {
            client.BaseAddress = new Uri((authServer.InternalIssuer ?? authServer.Issuer).TrimEnd('/') + "/");
            client.DefaultRequestHeaders.Accept.Add(
                new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
        });

        // Application services
        services.AddSingleton<SessionService>();

        // Data protection (needed by SessionStore and OIDC state codec)
        var dataProtection = services.AddDataProtection();
        // IDENTITY-MIG-013: app name cố định để mọi replica dùng chung key ring
        // (mặc định là content root — khác nhau giữa replica nếu không set).
        dataProtection.SetApplicationName("ticketing-platform");
        if (!string.IsNullOrWhiteSpace(authServer.DataProtectionKeyPath))
        {
            dataProtection.PersistKeysToFileSystem(new DirectoryInfo(authServer.DataProtectionKeyPath!));
        }

        return services;
    }

    internal static string SelectBearerScheme(
        string? authorization,
        string keycloakIssuer,
        string openIddictIssuer,
        string mode)
    {
        var normalizedMode = mode.Trim();
        if (string.Equals(normalizedMode, "Keycloak", StringComparison.OrdinalIgnoreCase))
        {
            return "KeycloakBearer";
        }

        if (string.Equals(normalizedMode, "OpenIddict", StringComparison.OrdinalIgnoreCase))
        {
            return OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme;
        }

        // The local server issues encrypted access tokens. Only its validation
        // handler can decrypt a compact JWE and authenticate its issuer.
        if (authorization?.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) == true
            && authorization.Count(c => c == '.') == 4)
            return OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme;

        var issuer = TryReadIssuer(authorization);
        return SameIssuer(issuer, openIddictIssuer)
            ? OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme
            : "KeycloakBearer";
    }

    internal static TokenValidationParameters BuildBearerTokenValidationParameters(string issuer, string audience) => new()
    {
        ValidateIssuer = true,
        ValidIssuer = issuer,
        ValidateAudience = true,
        ValidAudience = audience,
        ValidateIssuerSigningKey = true,
        ValidateLifetime = true,
        ClockSkew = TimeSpan.FromSeconds(30),
        NameClaimType = "preferred_username",
        RoleClaimType = "roles"
    };

    internal static void NormalizeBearerClaims(ClaimsPrincipal? principal)
    {
        if (principal?.Identity is not ClaimsIdentity identity || !identity.IsAuthenticated)
        {
            return;
        }

        foreach (var role in principal.FindAll(ClaimTypes.Role).Select(c => c.Value).ToArray())
        {
            if (!principal.HasClaim("roles", role))
            {
                identity.AddClaim(new Claim("roles", role));
            }
        }

        var clientId = principal.FindFirst("client_id")?.Value
            ?? principal.FindFirst("azp")?.Value;
        if (principal.FindFirst("sub") is null && !string.IsNullOrWhiteSpace(clientId))
        {
            identity.AddClaim(new Claim("sub", clientId));
        }

        if (principal.FindFirst("auth_strength") is null)
        {
            identity.AddClaim(new Claim("auth_strength", string.IsNullOrWhiteSpace(clientId) ? "bearer" : "client_credentials"));
        }
    }

    private static string? TryReadIssuer(string? authorization)
    {
        const string prefix = "Bearer ";
        if (string.IsNullOrWhiteSpace(authorization)
            || !authorization.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var token = authorization[prefix.Length..].Trim();
        return new JwtSecurityTokenHandler().CanReadToken(token)
            ? new JwtSecurityTokenHandler().ReadJwtToken(token).Issuer
            : null;
    }

    private static bool SameIssuer(string? left, string right)
    {
        static string Normalize(string value) => value.TrimEnd('/');
        return !string.IsNullOrWhiteSpace(left)
            && string.Equals(Normalize(left), Normalize(right), StringComparison.Ordinal);
    }
}
