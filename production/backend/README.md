# Production Backend

ASP.NET Core .NET 9 API scaffold for the ticketing platform.

Included baseline:

- Bearer authentication scaffold with required issuer/audience configuration.
- Role policies for customer, organizer and admin.
- Liveness and readiness health endpoints.
- Problem Details with correlation ID.
- Restrictive CORS allowlist.
- PostgreSQL readiness check using environment-provided connection string.
- Disabled-by-default outbox worker skeleton.

Required production follow-up:

- Replace local `appsettings.json` values with environment or secret-manager injection.
- Add migrations and domain modules for catalog, booking, payment and ticketing.
- Add real outbox/inbox persistence and delivery.
- Replace the offline bearer scaffold with `Microsoft.AspNetCore.Authentication.JwtBearer` net9 package so signature, issuer, audience and lifetime validation are enforced by the framework.
