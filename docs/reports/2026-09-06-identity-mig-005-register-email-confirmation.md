# IDENTITY-MIG-005 — Register and email confirmation

## Status

DONE on branch `identity-mig-005-register-email-confirmation`.

## Delivered

- Custom account API for register, confirm email and resend confirmation.
- Postgres path uses ASP.NET Identity `UserManager<ApplicationUser>` and default token providers with 24-hour email confirmation tokens.
- Register creates `auth.users` and `public.users` with the same UUID in one transaction; public user starts as `pending`.
- Default role assignment is capped to existing global `customer`; privileged roles are never assigned by registration.
- Confirmation events are written to `outbox_events`; public responses stay neutral for duplicate/resend paths.
- Account initiation endpoints are covered by the existing identity IP rate limit bucket.

## Verification

- `dotnet build production/backend/src/Ticketing.Api/Ticketing.Api.csproj --nologo -v minimal`
- `dotnet test production/tests/Ticketing.Api.Tests.csproj --nologo --filter "FullyQualifiedName~AccountRegistrationTests|FullyQualifiedName~BearerDualIssuerTests|FullyQualifiedName~OpenIddictServerFoundationTests" -v q`

No password values are logged or written to this report.
