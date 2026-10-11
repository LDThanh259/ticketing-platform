# IDENTITY-MIG-006 — Forgot/reset/change password and lockout

## Status

DONE on branch `identity-mig-006-password-lockout`.

## Delivered

- Account API now includes forgot password, reset password and change password.
- Password reset uses ASP.NET Identity token providers on the Postgres path; reset token TTL is 60 minutes.
- Password policy and lockout are configured: 5 failed attempts locks the account for 15 minutes.
- Forgot password returns neutral accepted responses and only enqueues reset mail for confirmed active accounts.
- Reset/change password revoke existing sessions and write synchronous audit entries without password or token values.
- Tests cover neutral forgot, reset success, replay, expired token, weak password and change-password session revoke.

## Verification

- `dotnet build production/backend/src/Ticketing.Api/Ticketing.Api.csproj --nologo -v minimal`
- `dotnet test production/tests/Ticketing.Api.Tests.csproj --nologo --filter "FullyQualifiedName~AccountRegistrationTests|FullyQualifiedName~SessionServiceLifecycleTests" -v q`

No password or token values are written to logs or this report.
