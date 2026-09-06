# Technology stack đã chọn

**Trạng thái:** Accepted  
**Ngày quyết định:** 2026-08-13  
**Phạm vi:** MVP production; code MVC hiện tại vẫn là PoC

## Stack chính

| Lớp | Công nghệ | Quyết định |
|---|---|---|
| Database | PostgreSQL | Source of truth cho catalog, inventory, hold, order, payment, ticket và check-in |
| Backend | ASP.NET Core trên .NET 9 | API-first modular monolith, background workers và integration adapters |
| Frontend | React + TypeScript | SPA-first; route/module code splitting |
| Identity Provider | Keycloak | OIDC/OAuth authorization server, local account và identity brokering |
| API authentication | JWT Bearer access token | Bắt buộc cho protected API; validate signature, issuer, audience, expiry |
| Social login | Google qua OIDC/OAuth | Optional, cấu hình qua Keycloak identity brokering |
| Map engine | Konva.js baseline | Dùng trong React qua adapter/package `map-engine`; tiếp tục benchmark 1k/10k/50k seats |
| Payment | VNPAY | Provider đầu tiên của MVP |
| Currency | VND | Currency duy nhất trong MVP |

## Quy tắc authentication

- JWT ở đây là **access token chuẩn do Keycloak phát hành**, không phải token tự ghép từ username/password trong backend.
- SPA dùng Authorization Code Flow with PKCE để đăng nhập qua Keycloak.
- Access token chỉ giữ trong memory của SPA; không lưu vào `localStorage` hoặc `sessionStorage`.
- Refresh token không được để JavaScript lưu dài hạn. Sprint 0 phải chốt một trong hai cách triển khai an toàn:
  - BFF/token handler giữ refresh token phía server và cấp secure HttpOnly session cookie; hoặc
  - Keycloak session + silent re-authentication/rotation phù hợp threat model, không dùng implicit flow.
- ASP.NET Core API dùng JWT Bearer authentication và validate tối thiểu `iss`, `aud`, `exp`, signature; authorization tiếp tục kiểm tra permission và tenant/resource scope.
- Google login là tùy chọn. Tắt Google không ảnh hưởng local account và API JWT contract.

## Ghi chú về IdentityServer

Duende IdentityServer là framework OIDC/OAuth thương mại chạy trên .NET/ASP.NET Core. Nó không phải sản phẩm IdentityServer được Microsoft phát hành hoặc hỗ trợ trực tiếp. MVP chọn Keycloak; Duende chỉ được xem xét lại qua ADR nếu có nhu cầu .NET-native customization đủ lớn và chấp nhận licensing/operations.

## Phiên bản và dependency policy

- Backend target **.NET 9** và cập nhật latest supported patch.
- .NET 9 kết thúc hỗ trợ ngày **10/11/2026**. Production không được tiếp tục chạy phiên bản hết hỗ trợ; phải hoàn thành compatibility assessment và nâng cấp sang một runtime còn được hỗ trợ trước ngày này.
- .NET 8 không được chọn vì tại thời điểm quyết định cũng kết thúc hỗ trợ ngày 10/11/2026, không tạo thêm support runway so với .NET 9.
- PostgreSQL major version cụ thể được khóa trong container/IaC sau benchmark compatibility; không dùng `latest` tag.
- React, TypeScript, Keycloak và client libraries khóa exact/controlled versions trong lockfiles/IaC.
- Upgrade major version cần compatibility/security test và change record.

## Chưa chọn trong quyết định này

- PostgreSQL hosting/provider và major version cụ thể.
- ORM/data access: EF Core, Dapper hoặc kết hợp.
- React router/query/form/test libraries.
- BFF/token-handler implementation cụ thể.
- Object storage, cache, broker, hosting/CDN và observability vendor.

Các lựa chọn này được chốt bằng spike/ADR nhỏ, không làm thay đổi stack lõi ở trên.

## Tài liệu nền tảng chính thức

- [.NET support policy](https://dotnet.microsoft.com/en-us/platform/support/policy)
- [ASP.NET Core JWT Bearer authentication](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/configure-jwt-bearer-authentication?view=aspnetcore-9.0)
- [Keycloak OpenID Connect](https://www.keycloak.org/securing-apps/oidc-layers)
- [Duende IdentityServer documentation](https://docs.duendesoftware.com/identityserver/)
> **Archived 2026-09-06 — superseded.** Thiết kế mục tiêu cũ đã được đối chiếu và thay thế bằng tài liệu production có truy vết theo chức năng. Nguồn tin cậy hiện tại: [bộ tài liệu production](F:/Learn/ticketing-platform/docs/00-tong-quan/kien-truc-tong-the.md). Giữ lại để truy vết lịch sử; không dùng làm đặc tả triển khai mới.
>
