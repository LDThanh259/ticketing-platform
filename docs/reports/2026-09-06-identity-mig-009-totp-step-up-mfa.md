# IDENTITY-MIG-009 — TOTP, recovery codes and step-up MFA

## Status

DONE on branch `identity-mig-009-totp-step-up`.

## Delivered

- Account MFA endpoints for setup, confirm, login verification, disable, and recovery-code regeneration.
- TOTP setup uses ASP.NET Identity authenticator keys in the production path and returns an `otpauth://` URI for QR rendering.
- Confirming TOTP enables 2FA and returns recovery codes once.
- Login now returns an opaque, short-lived MFA challenge when 2FA is enabled; successful TOTP or recovery-code verification signs in with server-owned `acr/amr` evidence.
- Recovery codes are single-use; disable/regenerate requires strong-auth evidence from the current principal.
- OpenIddict authorization carries `acr/amr` from the `ticketing_auth` cookie into issued tokens for BFF sessions.

## Verification

- `dotnet build production/backend/src/Ticketing.Api/Ticketing.Api.csproj --nologo -v q`
- `dotnet test production/tests/Ticketing.Api.Tests.csproj --nologo --filter "FullyQualifiedName~AccountRegistrationTests|FullyQualifiedName~AuthenticationStrength|FullyQualifiedName~MfaPrivilegedPolicy|FullyQualifiedName~OpenIddictServerFoundation" -v q`

## Notes

WebAuthn/passkeys and SMS OTP remain out of scope for MIG-009.
