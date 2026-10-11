# IDENTITY-MIG-003 — OpenIddict server foundation

## Status

DONE on branch `identity-mig-003-openiddict-server`.

## Delivered

- OpenIddict server endpoints: authorization, token, revocation and logout.
- Authorization code, refresh token and client credentials flows; implicit and password are not enabled.
- Global PKCE enforcement and development-only generated certificates.
- Production startup fails when HTTPS issuer, signing/encryption certificate path or persistent Data Protection key path is missing.
- Readiness includes `auth-server-config-ready` without secret output.
- Idempotent seed for `ticketing-bff` and `ticketing-machine-test` with least-privilege permissions.
- Discovery/JWKS tests, production guard tests, readiness check, PKCE/grant negative assertions and least-permission seed descriptor assertions.

## Verification

- `dotnet build production/backend/src/Ticketing.Api/Ticketing.Api.csproj --nologo -v minimal`
- `dotnet test production/tests/Ticketing.Api.Tests.csproj --nologo --filter "FullyQualifiedName~OpenIddictServerFoundationTests" -v q`

No secrets or token values are written to logs or this report.
