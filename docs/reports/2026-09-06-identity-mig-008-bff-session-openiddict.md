# IDENTITY-MIG-008 — BFF session uses local OpenIddict issuer

## Status

DONE on branch `identity-mig-008-bff-session-openiddict`.

## Delivered

- `/auth/login` now redirects to the local OpenIddict authorization endpoint with `ticketing-bff`, PKCE, and the `ticketing-api` scope.
- `SessionService` resolves token, revocation, and optional introspection endpoints from OpenID discovery metadata instead of Keycloak protocol paths.
- Authorization-code exchange, refresh, and revoke use the confidential BFF client secret while keeping tokens server-side and preserving the `ticketing_session` contract.
- Logout clears `ticketing_session`, `ticketing_auth`, login state, and CSRF cookies.
- Session authentication strength remains provider-neutral (`oidc`/`guest`), and guest refresh remains compatible.

## Verification

- `dotnet build production/backend/src/Ticketing.Api/Ticketing.Api.csproj --nologo -v q`
- `dotnet test production/tests/Ticketing.Api.Tests.csproj --nologo --filter "FullyQualifiedName~SessionService|FullyQualifiedName~AuthenticationStrength|FullyQualifiedName~OpenIddict|FullyQualifiedName~SessionLifecycle" -v q`

## Notes

Legacy Keycloak bearer validation remains in place for dual issuer cutover; removing it is out of scope for MIG-008.
