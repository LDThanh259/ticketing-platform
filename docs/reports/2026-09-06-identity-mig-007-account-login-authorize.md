# IDENTITY-MIG-007 — Account login cookie and OpenIddict authorize flow

## Status

DONE on branch `identity-mig-007-account-login-authorize`.

## Delivered

- Custom credential login endpoint creates the `ticketing_auth` auth-server cookie.
- Login validates confirmed active account and password through the account service.
- `continueUrl` accepts only relative URLs to prevent open redirect.
- OpenIddict authorization/logout endpoint passthrough is enabled.
- `/connect/authorize` signs authenticated `ticketing_auth` principals into OpenIddict so first-party consent is skipped and an authorization code can be issued by OpenIddict.
- `/connect/logout` clears `ticketing_auth` idempotently.

## Verification

- `dotnet build production/backend/src/Ticketing.Api/Ticketing.Api.csproj --nologo -v minimal`
- `dotnet test production/tests/Ticketing.Api.Tests.csproj --nologo --filter "FullyQualifiedName~AccountRegistrationTests|FullyQualifiedName~OpenIddictServerFoundationTests" -v q`

`ticketing_session` callback remains out of scope for MIG-008.
