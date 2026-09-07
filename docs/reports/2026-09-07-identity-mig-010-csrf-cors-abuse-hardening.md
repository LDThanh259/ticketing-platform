# IDENTITY-MIG-010 — CSRF, CORS and account abuse hardening

## Status

DONE on branch `identity-mig-010-csrf-cors-abuse`.

## Delivered

- Removed the broad `/auth*` CSRF exemption; `POST /auth/logout` now requires the double-submit CSRF contract.
- Kept only intentional non-browser protocol exemptions for OpenIddict token/revocation endpoints.
- `XSRF-TOKEN` is now issued with `Path=/`.
- `POST /api/v1/session/refresh` now follows the same CSRF mutation contract.
- Account mutations are rate limited separately by IP and hashed account/challenge/actor keys.
- Existing problem+json response shape is preserved for CSRF, forbidden, unauthorized, and rate-limit failures.
- WebApplicationFactory security tests now use in-memory identity where the test does not need PostgreSQL.

## Verification

- `dotnet build production/backend/src/Ticketing.Api/Ticketing.Api.csproj --nologo -v q`
- `dotnet test production/tests/Ticketing.Api.Tests.csproj --nologo --filter "FullyQualifiedName~CsrfMiddlewareTests|FullyQualifiedName~RateLimitTests|FullyQualifiedName~SessionLifecycleTests|FullyQualifiedName~AccountRegistrationTests|FullyQualifiedName~ProblemDetailsContractTests|FullyQualifiedName~OrgAuthorizationTests" -v q`
- `dotnet test production/tests/Ticketing.Api.Tests.csproj --nologo -v q`

## Notes

The implementation keeps the existing double-submit middleware instead of replacing it with framework antiforgery, per MIG-010 scope.
