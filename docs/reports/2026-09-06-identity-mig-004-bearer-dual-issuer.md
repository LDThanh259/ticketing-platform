# IDENTITY-MIG-004 — Bearer validation and dual issuer

## Status

DONE on branch `identity-mig-004-bearer-dual-issuer`.

## Delivered

- Default `Bearer` scheme routes to explicit `KeycloakBearer` or local OpenIddict validation.
- Dual mode selects by token issuer; single issuer modes force `Keycloak` or `OpenIddict`.
- Keycloak validation parameters remain issuer/audience/signature/lifetime strict.
- Bearer claim normalization adds canonical `roles`, `sub` for client credentials and `auth_strength` without merging issuer claims.

## Verification

- `dotnet build production/backend/src/Ticketing.Api/Ticketing.Api.csproj --nologo -v minimal`
- `dotnet test production/tests/Ticketing.Api.Tests.csproj --nologo --filter "FullyQualifiedName~BearerDualIssuerTests|FullyQualifiedName~OpenIddictServerFoundationTests" -v q`
- `dotnet test production/tests/Ticketing.Api.Tests.csproj --nologo --filter "FullyQualifiedName~MfaPrivilegedPolicyTests|FullyQualifiedName~AuthenticationStrengthTests|FullyQualifiedName~SessionService" -v q`

No secrets or token values are written to logs or this report.
