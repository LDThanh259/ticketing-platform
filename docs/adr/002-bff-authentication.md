# ADR-002: Keycloak, JWT và browser token handling

**Trạng thái:** Superseded in part by [ADR-011](011-aspnet-identity-openiddict-auth-contract.md)

## Context

Browser SPA cần OIDC, refresh/revoke và gọi API an toàn. API bắt buộc nhận JWT access token; Google login là tùy chọn. Token dài hạn trong browser-readable storage làm tăng tác động XSS.

## Decision

Chọn Keycloak làm Identity Provider. React SPA dùng Authorization Code Flow with PKCE. Keycloak phát JWT access token; ASP.NET Core API xác minh token và resource permissions. Google được cấu hình tùy chọn qua Keycloak identity brokering.

Không lưu access/refresh token trong `localStorage`/`sessionStorage`. Sprint 0 chốt token-handler: ưu tiên BFF giữ refresh token server-side và secure HttpOnly session cookie; nếu không dùng BFF phải chứng minh lifecycle/rotation an toàn tương đương.

**Cập nhật 2026-09-06:** [ADR-011](011-aspnet-identity-openiddict-auth-contract.md) thay thế quyết định Keycloak issuer/provider bằng ASP.NET Core Identity + OpenIddict và chốt BFF token handler. Phần còn hiệu lực của ADR này là: SPA dùng authorization code + PKCE, browser không lưu access/refresh token trong Web Storage, API validate JWT chuẩn cho machine/API clients, và BFF session cookie là hướng browser chính.

## Consequences

- JWT contract chuẩn hóa API/service authorization.
- Keycloak thêm một operational dependency cần HA, backup, upgrade và monitoring.
- BFF giảm token exposure nhưng cần server-side session store, CSRF và session scaling/revocation.
- Native/mobile client tương lai dùng flow riêng, không ép qua web cookie.

## Alternatives

- Duende IdentityServer: không chọn cho MVP do licensing/operational decision; không phải sản phẩm được Microsoft hỗ trợ trực tiếp.
- SPA tự phát JWT hoặc password grant: rejected.
- Access/refresh token trong localStorage: rejected.

## Validation

Keycloak realm/client setup, Google broker, issuer/audience/claims, key rotation, BFF/token handler, multi-domain topology, session revoke/logout và load cost.
