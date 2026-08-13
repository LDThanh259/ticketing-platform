using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.Authority = builder.Configuration["Jwt:Authority"] ?? "http://localhost:8080/realms/ticket-dev";
        options.Audience = builder.Configuration["Jwt:Audience"] ?? "ticketing-api";
        options.RequireHttpsMetadata = false; // Dev environment only

        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = "http://localhost:8080/realms/ticket-dev",
            ValidateAudience = true,
            ValidAudience = "ticketing-api",
            ValidateLifetime = true,
            RoleClaimType = ClaimTypes.Role
        };
    });

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("CustomerOnly", policy => policy.RequireRole("customer"));
    options.AddPolicy("OrganizerOnly", policy => policy.RequireRole("organizer"));
    options.AddPolicy("AdminOnly", policy => policy.RequireRole("admin"));
});

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/api/public", () => Results.Ok(new { message = "Public endpoint accessible without authentication" }));

app.MapGet("/api/customer", () => Results.Ok(new { message = "Welcome Customer!" }))
   .RequireAuthorization("CustomerOnly");

app.MapGet("/api/organizer", () => Results.Ok(new { message = "Welcome Organizer!" }))
   .RequireAuthorization("OrganizerOnly");

app.MapGet("/api/admin", () => Results.Ok(new { message = "Welcome Admin!" }))
   .RequireAuthorization("AdminOnly");

app.Run();
