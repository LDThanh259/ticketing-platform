using System.Diagnostics;
using System.Security.Claims;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.HttpOverrides;
using Ticketing.Api;
using Ticketing.Api.Middleware;
using Ticketing.Api.Modules.Identity;
using Ticketing.Api.Modules.Catalog;
using Ticketing.Api.Modules.MapDefinition;
using Ticketing.Api.Modules.Inventory;
using Ticketing.Api.Modules.Booking;
using Ticketing.Api.Modules.Payment;
using Ticketing.Api.Modules.Ticketing;
using Ticketing.Api.Modules.Admission;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<Ticketing.Api.Migrations.MigrationRunner>();

builder.Services.AddProblemDetails(options =>
{
    options.CustomizeProblemDetails = context =>
    {
        var status = context.ProblemDetails.Status ?? context.HttpContext.Response.StatusCode;
        context.ProblemDetails.Title ??= Microsoft.AspNetCore.WebUtilities.ReasonPhrases.GetReasonPhrase(status);
        context.ProblemDetails.Extensions["code"] = ApiProblem.CodeForStatus(status);
        context.ProblemDetails.Extensions["correlationId"] =
            context.HttpContext.TraceIdentifier;
    };
});

var jwt = builder.Configuration.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
jwt.Validate();

builder.Services.AddSingleton(jwt);
builder.Services.AddAuthentication("Bearer")
    .AddScheme<BearerTokenAuthenticationOptions, BearerTokenAuthenticationHandler>(
        "Bearer",
        options =>
        {
            options.Authority = jwt.Authority;
            options.Audience = jwt.Audience;
            options.RequireHttpsMetadata = jwt.RequireHttpsMetadata;
        });

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("Customer", policy => policy.RequireRole("customer"));
    options.AddPolicy("Organizer", policy => policy.RequireRole("organizer"));
    options.AddPolicy("Admin", policy => policy.RequireRole("admin"));
    // Organization membership policy — checks route "orgId" against OrgAuthorizationService
    options.AddPolicy("OrgMember", policy => policy.Requirements.Add(new Ticketing.Api.Services.OrgMemberRequirement()));
});

builder.Services.AddCors(options =>
{
    options.AddPolicy("Frontend", policy =>
    {
        var origins = builder.Configuration
            .GetSection("Cors:AllowedOrigins")
            .Get<string[]>() ?? [];

        if (origins.Length == 0)
        {
            policy.WithOrigins("http://localhost:5173");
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

builder.Services.AddHealthChecks().AddCheck<PostgresReadinessCheck>("postgres-config-ready");
builder.Services.AddHostedService<OutboxWorker>();
builder.Services.AddControllers();

// Register outbox/inbox persistence
var postgresConnection = builder.Configuration.GetConnectionString("Postgres");
if (string.IsNullOrWhiteSpace(postgresConnection))
{
    builder.Services.AddSingleton<Ticketing.Api.Outbox.IOutboxRepository, Ticketing.Api.Outbox.InMemoryOutboxRepository>();
    builder.Services.AddSingleton<Ticketing.Api.Inbox.IInboxRepository, Ticketing.Api.Inbox.InMemoryInboxRepository>();
    builder.Services.AddSingleton<Ticketing.Api.Services.ISessionStore, Ticketing.Api.Services.InMemorySessionStore>();
}
else
{
    builder.Services.AddSingleton<Ticketing.Api.Outbox.IOutboxRepository, Ticketing.Api.Outbox.PostgresOutboxRepository>();
    builder.Services.AddSingleton<Ticketing.Api.Inbox.IInboxRepository, Ticketing.Api.Inbox.PostgresInboxRepository>();
    builder.Services.AddSingleton<Ticketing.Api.Services.ISessionStore, Ticketing.Api.Services.PostgresSessionStore>();
}

builder.Services.AddSingleton<Ticketing.Api.Outbox.IOutboxPublisher, Ticketing.Api.Outbox.FakeOutboxPublisher>();

builder.Services.AddDataProtection();
builder.Services.AddSingleton(builder.Configuration.GetSection("Auth").Get<AuthOptions>() ?? new AuthOptions());
builder.Services.AddSingleton<Ticketing.Api.Services.IOrgAuthorizationService, Ticketing.Api.Services.OrgAuthorizationService>();
// Register org member authorization handler
builder.Services.AddSingleton<Microsoft.AspNetCore.Authorization.IAuthorizationHandler, Ticketing.Api.Services.OrgMemberHandler>();

// Session service and HTTP client for OIDC endpoints
builder.Services.AddHttpClient("oidc", client =>
{
    client.BaseAddress = new Uri(jwt.Authority);
    client.DefaultRequestHeaders.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
});
builder.Services.AddSingleton<Ticketing.Api.Services.SessionService>();

builder.Logging.AddJsonConsole();

var app = builder.Build();

if (args.Contains("--migrate", StringComparer.OrdinalIgnoreCase))
{
    var runner = app.Services.GetRequiredService<Ticketing.Api.Migrations.MigrationRunner>();
    await runner.ApplyAsync();
    return;
}

if (builder.Configuration.GetValue("Migrations:ApplyOnStartup", false))
{
    var runner = app.Services.GetRequiredService<Ticketing.Api.Migrations.MigrationRunner>();
    await runner.ApplyAsync();
}

app.UseForwardedHeaders(new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
});

app.UseExceptionHandler(errorApp =>
{
    errorApp.Run(async context =>
    {
        var exception = context.Features.Get<IExceptionHandlerFeature>()?.Error;
        app.Logger.LogError(exception, "Unhandled request error. CorrelationId={CorrelationId}", context.TraceIdentifier);
        await ApiProblem.WriteAsync(context, StatusCodes.Status500InternalServerError, "internal_error", "An unexpected error occurred.");
    });
});

// CORS must run before the CSRF/session middleware: preflight OPTIONS for
// cross-origin PATCH/PUT/POST/DELETE is answered by UseCors itself, and CORS
// headers must be attached before any middleware can short-circuit with 403.
app.UseCors("Frontend");
app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<SessionAuthenticationMiddleware>();
app.UseMiddleware<CsrfMiddleware>();

app.UseStatusCodePages(async statusCodeContext =>
{
    var status = statusCodeContext.HttpContext.Response.StatusCode;
    await ApiProblem.WriteAsync(statusCodeContext.HttpContext, status, ApiProblem.CodeForStatus(status));
});
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.MapGet("/api/me", (ClaimsPrincipal user, IConfiguration config) =>
{
    var payload = new
    {
        subject = user.FindFirstValue("sub"),
        userName = user.FindFirstValue("preferred_username"),
        roles = user.FindAll("roles").Select(c => c.Value).ToArray()
    };

    if (config.GetValue<bool>("ManualJsonFormatting", false))
    {
        var json = System.Text.Json.JsonSerializer.Serialize(payload);
        return Results.Content(json, "application/json");
    }

    return Results.Ok(payload);
})
.RequireAuthorization();

app.MapGet("/api/organizer/ping", (IConfiguration config) =>
{
    var payload = new { status = "ok" };
    if (config.GetValue<bool>("ManualJsonFormatting", false))
    {
        var json = System.Text.Json.JsonSerializer.Serialize(payload);
        return Results.Content(json, "application/json");
    }

    return Results.Ok(payload);
})
.RequireAuthorization("Organizer");

app.Run();

public partial class Program;
