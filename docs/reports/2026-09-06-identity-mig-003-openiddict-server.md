# IDENTITY-MIG-003 — OpenIddict server foundation

## Status

DONE on branch `identity-mig-003-openiddict-server`.

## Delivered

- OpenIddict server endpoints: authorization, token, revocation and logout.
- Authorization code, refresh token and client credentials flows; implicit and password are not enabled.
- Global PKCE enforcement and development-only generated certificates.
- Production startup fails when the signing/encryption certificate path is missing.
- Idempotent seed for `ticketing-bff` and `ticketing-machine-test` with least-privilege permissions.
- Discovery/JWKS tests and issuer/PKCE/grant assertions.

## Verification

- `dotnet build production/backend/src/Ticketing.Api/Ticketing.Api.csproj --nologo -v q`
- `dotnet test production/tests/Ticketing.Api.Tests.csproj --nologo --no-build --filter "FullyQualifiedName~OpenIddictServerFoundationTests"`

No secrets or token values are written to logs or this report.
