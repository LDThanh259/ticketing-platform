# Production Backend

ASP.NET Core .NET 9 API scaffold for the ticketing platform.

Included baseline:

- Bearer authentication scaffold with required issuer/audience configuration.
- Role policies for customer, organizer and admin.
- Liveness and readiness health endpoints.
- Problem Details with correlation ID.
- Restrictive CORS allowlist.
- PostgreSQL readiness check using environment-provided connection string.
- Versioned SQL migrations under `Migrations/` (`dotnet run -- --migrate`).
- Outbox/inbox persistence with fake publisher, retry, backlog gauge, and `/api/v1/outbox/*` smoke endpoints.

## Migrations

```powershell
$env:ConnectionStrings__Postgres = "Host=localhost;Port=5432;Database=ticketing;Username=ticketing;Password=ticketing"
.\scripts\migrate.ps1
# or from production/backend:
dotnet run -- --migrate
```

Set `Migrations:ApplyOnStartup=true` to apply on process start (useful for integrated environments).

Required production follow-up:

- Replace local `appsettings.json` values with environment or secret-manager injection.
- Add domain modules for catalog, booking, payment and ticketing.
- Add real outbox/inbox delivery beyond foundation tables.
- Replace the offline bearer scaffold with `Microsoft.AspNetCore.Authentication.JwtBearer` net9 package so signature, issuer, audience and lifetime validation are enforced by the framework.
