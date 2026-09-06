# Keycloak 26 extension: Ticket AMR protocol mapper

Emits the OIDC `amr` claim on tokens based on the executions Keycloak records
in the user-session note `authenticators-completed`.

## Why

Verified on Keycloak 26.0 (2026-09-06):

- Login with password **only**: `amr` absent / `["pwd"]` — no MFA proof.
- Login with password **+ OTP** (default "Browser - Conditional OTP" flow): the
  built-in `oidc-amr-mapper` still emits `amr=[]` because it parses an older
  note format, while the stored note is a JSON map `executionId -> epoch`.
- This mapper resolves each executed `executionId` through the realm
  authentication flow tree back to its provider and emits the matching amr
  values (`pwd`, `otp`, `webauthn`). Sessions that never ran an OTP/WebAuthn
  step carry no MFA method in `amr`, so the API-side `PrivilegedMfa` policy
  (Identity:Mfa, default `MfaAmrValues: [mfa, otp, webauthn]`) denies them.

Result on a genuine OTP login: `amr=["pwd","otp"]` in both access and ID token.
Customer (password only): `amr=["pwd"]`.

## Build

```
pwsh infra/keycloak/extensions/ticket-mfa-amr-mapper/build.ps1
```

Requires JDK 17+ (`javac`/`jar`) and Docker (used to copy the Keycloak runtime
jars from `quay.io/keycloak/keycloak:26.0`). Output:
`infra/keycloak/providers/ticket-mfa.jar`.

## Deploy

- `infra/docker/docker-compose.keycloak.yml` mounts `../keycloak/providers` to
  `/opt/keycloak/providers`, so the mapper is loaded at Keycloak startup
  (build the jar **before** starting Keycloak).
- `infra/keycloak/realm-export.json` attaches the mapper
  (`protocolMapper: "ticket-mfa-amr-mapper"`) to client `ticketing-spa` with
  `access.token.claim`/`id.token.claim` enabled, and `admin1` has the required
  action `CONFIGURE_TOTP` (privileged users must enroll an authenticator before
  they can finish login).

## Verify (quick)

1. `docker compose -f infra/docker/docker-compose.keycloak.yml up -d`
2. Login `admin1` (Admin@1234) without OTP → Keycloak blocks at CONFIGURE_TOTP.
3. After enrolling OTP, log in with password + OTP → decode the access token:
   `amr` contains `otp`.
4. Login `testuser` (Test@1234, no OTP) → `amr` does not contain `otp`.
