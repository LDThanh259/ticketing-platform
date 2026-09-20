# MFA claims qua OpenIddict/BFF

Ngày: 2026-09-20

## Nguyên nhân gốc

Local `ticketing_auth` dùng `sub` là internal user id, nhưng BFF provisioning dùng OIDC `sub` như external subject. OpenIddict đã phát hành internal id trực tiếp; vì vậy callback tạo/ánh xạ sang user khác và permission RBAC không còn. Ngoài ra, việc phục hồi claim từ access token có thể nâng một ID token yếu thành session mạnh khi hai token mâu thuẫn.

## Claim flow

Trước sửa:

`/api/v1/account/login` → `/api/v1/account/login/mfa` → `ticketing_auth` giữ `acr/amr` → `/auth/login` PKCE → `/connect/authorize` → code/token → `/auth/callback` → `ticketing_session` → `/api/v1/session`/authorization.

Điểm hỏng là subject mapping và claim destination/khôi phục không có contract rõ ràng giữa ID token và access token.

Sau sửa:

1. Password + OTP tạo local principal với `sub` internal, `external_subject` server-derived từ account email, `auth_strength=mfa`, `amr=pwd,otp`, `acr=phr`.
2. `/connect/authorize` chỉ đọc principal đã xác thực bằng `ticketing_auth`; phát hành OIDC `sub=external_subject`, `internal_user_id`, `auth_strength`, `acr`, mọi giá trị `amr`, roles và email vào access token + ID token bằng claim destinations.
3. `/auth/callback` đổi code qua BFF; session lưu token server-side và browser chỉ giữ opaque `ticketing_session`.
4. `SessionService` giữ nhiều `amr`, giữ `acr/auth_strength/sub` và chỉ dùng access token làm fallback khi ID token không có bất kỳ bằng chứng MFA nào; token mâu thuẫn không được nâng quyền.
5. `/api/v1/session` trả `isMfa`, `acr`, `amr`, auth strength, roles và permissions. `PrivilegedMfa` vẫn fail-closed khi thiếu `acr=phr` hoặc `amr=mfa|otp|webauthn`.

Client không thể tự gửi claim MFA: local flow lấy claim từ account service/server principal; BFF cookie là opaque server-side; bearer token vẫn phải qua issuer/signature/audience validation.

## Files changed

- `production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs`
- `production/backend/src/Modules/Ticketing.Identity/Api/OpenIddictController.cs`
- `production/backend/src/Modules/Ticketing.Identity/Application/SessionService.cs`
- `production/backend/src/Modules/Ticketing.Identity/Api/SessionController.cs`
- `production/backend/src/Modules/Ticketing.Identity/IdentityModuleExtensions.cs`
- `production/backend/src/Ticketing.Api/Program.cs`
- `production/backend/appsettings.json`
- `production/docker-compose.yml`
- `production/tests/OpenIddictClaimsMfaTests.cs`

`Program.cs`/InMemory OpenIddict bootstrap có lock seed để test hosts chạy song song không tạo trùng scope/concurrency; production vẫn dùng PostgreSQL.

## Verification

- Backend full: `381 passed, 0 failed, 0 skipped`.
- MFA/OpenIddict focused: `40 passed` trước khi mở rộng assertion; flow tests hiện tại `3 passed`.
- Frontend auth/session suite: `13 test files, 146 passed`.
- `npm run build`: passed.
- `git diff --check`: passed.
- `/health/live` local Docker: HTTP 200.
- Integration flow kiểm chứng password-only `403`, password + OTP `200`, `acr=phr`, nhiều `amr`, logout/login MFA lại `200`, session thiếu bằng chứng `403`, forged bearer `401`, RBAC vẫn giữ permission.

Manual browser login bằng tài khoản admin local chưa thực hiện trong lần chạy này vì không có credential admin/OTP được cung cấp trong workspace; flow tương đương đã được chạy bằng integration test qua toàn bộ code/token/session boundary.

## MFA configuration

MFA đã bật mặc định:

```yaml
Identity__Mfa__Enabled: "true"
```

`appsettings.json` khai báo `Enabled=true`, `VerifiedAcrValues=[phr]`, `MfaAmrValues=[mfa, otp, webauthn]`. Docker cho phép override `IDENTITY_MFA_ENABLED`, mặc định là `true`; test/local chỉ override `Identity:Mfa:Enabled=false` trong test riêng, không thay đổi production default.

## Known limitations

- Manual smoke với credential admin thật và kiểm tra DevTools/browser cookie chưa chạy; cần thực hiện trước go-live/staging.
- WebAuthn chưa phải local MFA method trong MVP; policy đã hỗ trợ claim `webauthn` từ issuer hợp lệ.
