# Tuần 2 — Bảng sự thật dự án

Mọi khẳng định kỹ thuật của báo cáo phải khớp bảng này. Mỗi dòng có **bằng chứng** là đường dẫn trong repo.

Quy ước trạng thái:

| Ký hiệu | Nghĩa |
|---|---|
| ✅ | Có trong source, đã xác minh |
| 🟡 | Có nhưng phụ thuộc cấu hình / chỉ bật ở một số môi trường |
| 🟠 | Có code nhưng **chưa có bằng chứng runtime** |
| ⚪ | Mô phỏng / legacy / chỉ dùng cho migration |
| ❌ | Không có trong repo |

---

## 1. Kiến trúc

| # | Khẳng định | Bằng chứng |
|---:|---|---|
| 1.1 | Kiến trúc **modular monolith**: một backend ASP.NET Core, chia theo module nghiệp vụ | `docs/adr/010-backend-modular-monolith.md`, `production/backend/src/Modules/` |
| 1.2 | **10 module** nghiệp vụ: Identity, Catalog, MapDefinition, Inventory, Booking, Payment, Ticketing, Admission, Media, Notification | `production/backend/src/Modules/` |
| 1.3 | Ngoài module còn `Ticketing.Api` (composition root), `Ticketing.Core` (contract/DTO), `Ticketing.Infrastructure` (UoW, outbox, middleware), `Ticketing.TicketIssuance.Worker` (host riêng) | `production/backend/src/` |
| 1.4 | Backend target **`net10.0`** cho toàn bộ project | `production/backend/src/**/*.csproj` |
| 1.5 | **11 DbContext**: Identity, Auth (OpenIddict), Catalog, MapDefinition, Inventory, Booking, Payment, Ticketing, Admission, Media, Notification | `production/backend/src/**/*DbContext.cs` |
| 1.6 | **67 DbSet** trên 11 DbContext | Đếm `public DbSet<` trong `*DbContext.cs` |
| 1.7 | Outbox dispatcher chạy **in-process**, không bắt buộc qua RabbitMQ | `docs/00-tong-quan/kien-truc-tong-the.md:64`, `Ticketing.Infrastructure/Outbox/RoutingOutboxPublisher.cs` |
| 1.8 | RabbitMQ là **tích hợp riêng** (Notification, Media, một số event), không phải đường đi của mọi event | `kien-truc-tong-the.md:59-64` |
| 1.9 | SignalR `AvailabilityHub` đẩy tồn kho realtime; realtime là **advisory**, nguồn đúng là PostgreSQL | `docs/adr/005-realtime-protocol.md`, `kien-truc-tong-the.md:25` |
| 1.10 | Frontend React SPA + Nginx; có thêm Android WebView scanner | `production/frontend/Dockerfile`, `production/android-scanner/README.md` |
| 1.11 | Một số route dùng **foreign key thật** qua shadow entity: `OrderItemLink` (Ticketing), `TicketPrincipal` (Admission) | `kien-truc-tong-the.md:96`, `docs/adr/012-booking-ticketing-admission-database-separation.md` |
| 1.12 | Bootstrap migration giữ **advisory lock**; production **cấm** `ApplyOnStartup`, chạy `--migrate` ở release step | `kien-truc-tong-the.md:96` |

## 2. Công nghệ và phiên bản

| Thành phần | Phiên bản thực tế | Bằng chứng |
|---|---|---|
| .NET SDK | **10.0.402** | `production/backend/Dockerfile` |
| ASP.NET Core runtime | **10.0.13** | `production/backend/Dockerfile` |
| EF Core | **10.0.13** | `kien-truc-tong-the.md:21` |
| Npgsql EF provider | **10.0.3** | `kien-truc-tong-the.md:21` |
| React / React DOM | **18.3.1** | `production/frontend/package.json` |
| TypeScript | **^5.6.3** | `package.json` devDependencies |
| Vite | **^5.4.10** | `package.json` dependencies |
| React Router | **^6.28.0** | `package.json` |
| Tailwind CSS | **^3.4.19** | `package.json` devDependencies |
| Konva / react-konva | **^9.3.22 / ^18.2.16** | `package.json` |
| SignalR client | **^8.0.29** | `package.json` |
| TipTap (rich text) | **^2.27.2** | `package.json` |
| QR render | **qrcode.react ^4.2.0** | `package.json` |
| QR scan | **@zxing/browser ^0.2.1** | `package.json` |
| Swiper | **^14.1.0** | `package.json` |
| Node (build image) | **node:24-alpine** | `production/frontend/Dockerfile` |
| Nginx | **1.27-alpine** | `production/frontend/Dockerfile` |
| PostgreSQL | **16-alpine** | `production/docker-compose.yml` |
| RabbitMQ | **4.3.6-management** | `production/docker-compose.yml` |
| Redis | **7.4.6-alpine** | `production/docker-compose.yml` |
| MinIO | **latest** | `production/docker-compose.yml` |
| OpenTelemetry Collector | **0.143.0** | `production/docker-compose.yml` |
| Prometheus | **v3.14.0** | `production/docker-compose.yml` |
| Alertmanager | **v0.34.1** | `production/docker-compose.yml` |

**Không tìm thấy:** `global.json`, `.nvmrc`, `engines` trong `package.json`. Phiên bản Node/.NET chỉ xác định qua Dockerfile.

## 3. Chức năng và phạm vi

| # | Sự thật | Bằng chứng |
|---:|---|---|
| 3.1 | **284 use case**, **28 nhóm chức năng**, **42 page** | `docs/diagrams/usecase/README.md:5` |
| 3.2 | **231 route riêng biệt** trích từ source bằng Roslyn | `docs/diagrams/usecase/COVERAGE.md:8` |
| 3.3 | 5 actor nghiệp vụ: Khách, Người mua vé, Ban tổ chức, Nhân viên soát vé, Quản trị viên | `usecase/README.md:49` |
| 3.4 | 5 vai trò MVP: `Customer`, `OrganizerOwner`, `EventManager`, `CheckInStaff`, `PlatformAdmin` | `docs/product/mvp-scope.md:74` |
| 3.5 | Hỗ trợ cả **GA** (general admission) và **reserved seating** | `docs/product/mvp-scope.md:56` |
| 3.6 | Hold TTL **15 phút**, tính theo database time; **không gia hạn** hold | `docs/product/mvp-scope.md:57,114-118`, `kien-truc-tong-the.md:88` |
| 3.7 | Thanh toán MVP: **PayPal**, currency mặc định **USD** | `docs/product/mvp-scope.md:10,54-55` |
| 3.8 | **VNPAY hoãn** — `Payment:Vnpay:Enabled=false` | `docs/product/mvp-scope.md:10,130` |
| 3.9 | **Guest checkout tắt** trong MVP; Booking API yêu cầu đăng nhập | `docs/product/mvp-scope.md:53` |
| 3.10 | Hoàntiền: chỉ **full refund**, chưa hỗ trợ partial refund | `docs/product/mvp-scope.md:136` |
| 3.11 | Refund **không tự mở lại inventory** | `docs/product/mvp-scope.md:65,135` |
| 3.12 | Ngoài phạm vi: Apple/Google Wallet, resale, dynamic pricing, native mobile app, microservices | `docs/product/mvp-scope.md:161-172` |
| 3.13 | `SmsService` **mô phỏng** qua Telegram hoặc log — không gửi SMS nhà mạng | `docs/diagrams/usecase/COVERAGE.md:21` |
| 3.14 | FCM và Brevo cần credential hợp lệ; không có credential thì không gửi thật | `COVERAGE.md:20` |
| 3.15 | Payout confirm chỉ **ghi nhận** khoản chuyển bên ngoài, không có tích hợp ngân hàng | `COVERAGE.md:23` |
| 3.16 | `/internal/holds/.../confirm` là **luồng legacy**, policy Admin | `COVERAGE.md:24` |

## 4. API

| # | Sự thật | Bằng chứng |
|---:|---|---|
| 4.1 | API kiểu **REST**, base path **`/api/v1`**, JSON | `production/backend/src/**/Api/*.cs` (`[Route("api/v1/...")]`) |
| 4.2 | **231 route** (đếm từ source) so với **71 path** trong OpenAPI | `ENDPOINT-COVERAGE.csv`, `docs/api/openapi.yaml` |
| 4.3 | OpenAPI `3.1.0`, `version: 1.0.0-draft` — **chưa đầy đủ** so với 231 route | `docs/api/openapi.yaml:1-4` |
| 4.4 | Hai scheme xác thực khai báo per-operation: `bearerAuth` và `sessionCookie` | `openapi.yaml:5-13` |
| 4.5 | Response envelope `ApiResponse<T>`: `Success`, `Data`, `ErrorCode` (int), `Message`, `Timestamp` | `Ticketing.Core/Models/Responses/ApiResponse.cs:8-31` |
| 4.6 | Mã lỗi nghiệp vụ có dạng **`SCREAMING_SNAKE`** (`errorCode`) ở Booking, Ticketing, Admission | `BookingProblem.cs`, `TicketingProblem.cs`, `AdmissionEndpoints.cs` |
| 4.7 | **Không thống nhất hoàn toàn** giữa module: chỗ dùng envelope `ApiResponse`, chỗ dùng JSON `{ error, errorCode, detail }` | So sánh `ApiResponse.cs` và `AdmissionEndpoints.cs` |
| 4.8 | Idempotency: bảng `booking_idempotency_records` với unique `(Scope, ActorId, KeyHash)` | `schema-du-lieu-production.md:35-51` |
| 4.9 | SignalR hub: `/hubs/notifications` | `ENDPOINT-COVERAGE.csv` dòng `EP001` |
| 4.10 | Có `/internal/*` host riêng (chỉ truy cập từ host, không expose ra ngoài) | `docker-compose.yml` comment về loopback |
| 4.11 | Có endpoint outbox (`/api/v1/outbox`): backlog, quarantine, replay, dismiss | `Ticketing.Api/Controllers/OutboxController.cs` |

## 5. Dữ liệu

| # | Sự thật | Bằng chứng |
|---:|---|---|
| 5.1 | 11 DbContext, 67 DbSet, **PostgreSQL là source of truth** cho inventory và financial state | `kien-truc-tong-the.md:25,94` |
| 5.2 | `docs/00-tong-quan/schema-du-lieu-production.md` mô tả **40 bảng** thuộc 7 module (Booking, Catalog, Identity, Inventory, MapDefinition, Media, Notification) | Đếm `### ` trong file |
| 5.3 | Schema của **Payment, Ticketing, Admission** nằm ở `docs/00-tong-quan/hop-dong-chung.md` và **chưa được trình bày như schema hiện hữu** | `schema-du-lieu-production.md:3` |
| 5.4 | Tiền lưu bằng **integer minor unit** + currency ISO, không dùng floating point | `docs/product/mvp-scope.md:206` |
| 5.5 | Timestamp lưu **UTC**; timezone event chỉ dùng hiển thị | `docs/product/mvp-scope.md:207` |
| 5.6 | Ràng buộc chống đặt trùng: unique `(OrderItemId, Ordinal)` trên `tickets`; unique `TicketId` trên `check_ins` | `DATN-BaoCaoMau.docx` Bảng 3.1 + `kien-truc-tong-the.md:98` |
| 5.7 | Ràng buộc chống vượt sức chứa: check `held + sold ≤ sellable` trên `inventory_buckets` | `docs/product/mvp-scope.md:208` |
| 5.8 | Cross-module tham chiếu chủ yếu bằng **Guid mềm**, không FK xuyên module | `kien-truc-tong-the.md:98` |

## 6. Bảo mật

| # | Sự thật | Bằng chứng |
|---:|---|---|
| 6.1 | Xác thực: **ASP.NET Core Identity + OpenIddict**, **không còn Keycloak** | `docs/adr/011-aspnet-identity-openiddict-auth-contract.md:1-15` |
| 6.2 | Trình duyệt đi qua **BFF session**, **không nhận access/refresh token** | `ADR-011:15`, `ADR-002` |
| 6.3 | Cookie `ticketing_session` (BFF), `ticketing_auth` (auth server), `XSRF-TOKEN` (double-submit) | `ADR-011:53-58`, `CsrfMiddleware.cs:10-11` |
| 6.4 | Cookie: `HttpOnly=true`, `SameSite=Lax`, `Secure` ở non-development | `IdentityModuleExtensions.cs:182-184` |
| 6.5 | CSRF: header `X-XSRF-TOKEN` khớp cookie `XSRF-TOKEN`; sai → `403 CSRF_INVALID` (code 2005) | `CsrfMiddleware.cs`, `BusinessErrorCodes.cs:28` |
| 6.6 | OAuth flow: authorization code + PKCE (S256), client `ticketing-bff` confidential | `ADR-011:33-40` |
| 6.7 | Access token **10 phút**, refresh token **14 ngày**, rotation mỗi lần refresh | `ADR-011:66-68` |
| 6.8 | MFA MVP: **TOTP + recovery code**, chưa có WebAuthn/passkey | `ADR-011:82` |
| 6.9 | RBAC: role cấp permission; membership gắn role với `OrganizationId`; scope theo event | `docs/security/authentication-authorization.md:65-73` |
| 6.10 | API **không tin** `organizationId`/`eventId`/role do client khai báo | `authentication-authorization.md:73` |
| 6.11 | Rate limit: fixed window 1 phút, nhiều policy theo nhóm | `RateLimitOptions.cs`, `Program.cs:186-236` |
| 6.12 | Rate limit cụ thể: login 60/phút/IP, account 30/IP + 10/account, MFA 10/actor, refresh 120/phút, admin 300/IP + 120/user | `RateLimitOptions.cs:12-44` |
| 6.13 | QR vé: **compact JWS ES256** (ECDSA P-256, SHA-256, chữ ký R‖S 64 byte) | `TicketQrSigner.cs:13-15,58-62` |
| 6.14 | **Không lưu QR token** trong DB/cache/log; token sinh theo yêu cầu | `TicketQrSigner.cs:27-31` |
| 6.15 | Chống replay/thu hồi vé bằng **`tokenVersion`**: mỗi lần revoke tăng version | `TicketQrSigner.cs:28-29` |
| 6.16 | QR không chứa PII rõ ràng | `docs/product/mvp-scope.md:141` |
| 6.17 | Webhook thanh toán: xác minh chữ ký, lưu raw event để audit/replay, idempotency | `docs/product/mvp-scope.md:132` |
| 6.18 | Audit: login, MFA, session revoke, invitation, role grant, refund, check-in undo, export PII | `authentication-authorization.md:130-138` |
| 6.19 | Audit **không ghi** password/token/OTP | `authentication-authorization.md:138` |

**Tài liệu lỗi thời phải xử lý:** `docs/security/authentication-authorization.md` ghi *"Keycloak/JWT accepted; browser token handler pending"* (cập nhật 2026-08-13). Thực tế đã thay bằng ASP.NET Identity + OpenIddict theo `ADR-011`. **Không dùng file này làm nguồn cho chương bảo mật** mà không đối chiếu `ADR-011`.

## 7. Triển khai và vận hành

| # | Sự thật | Bằng chứng |
|---:|---|---|
| 7.1 | Docker Compose với các service: postgres, rabbitmq, redis, redisinsight, minio, minio-init, data-protection-keys-init, auth-certificate-store-init, qr-key-init, otel-collector, backend, ticket-issuance-worker, frontend, prometheus, alertmanager, admission-proxy | `production/docker-compose.yml` |
| 7.2 | Port host: frontend **3000**→80, backend **5000**→8080, postgres **5433**→5432, rabbitmq **5672/15672**, minio **9000/9001**, prometheus **9090**, alertmanager **9093** | `production/docker-compose.yml` |
| 7.3 | Mọi port chỉ bind **loopback 127.0.0.1** | `production/docker-compose.yml` |
| 7.4 | Health: `/health/live`, `/health/ready`, `/health/version` (qua `HealthController`) | `Ticketing.Api/Controllers/HealthController.cs` |
| 7.5 | Frontend dev server: **5173** (`strictPort: true`) | `production/frontend/vite.config.ts` |
| 7.6 | Migration: `dotnet ef database update --project src/Ticketing.Infrastructure --startup-project src/Ticketing.Api` | `DATN-BaoCaoMau.docx` Phụ lục B + `production/tests/README.md` |
| 7.7 | CI có **12 job**: build-backend, backend-full-postgres, catalog-postgres, outbox-postgres, api-postgres, migrate-foundation, build-frontend, security-scans, verify-integration, publish-api-image, deploy-vps-compose | `.github/workflows/ci.yml` |
| 7.8 | Có **2 workflow**: `ci.yml`, `pr.yml` | `.github/workflows/` |
| 7.9 | Observability: Serilog + correlation ID, OTel → Prometheus → Alertmanager, có alert rules | `kien-truc-tong-the.md:103`, `production/observability/` |
| 7.10 | QR signing key: file-only, có startup guard; `qr-key-init` sinh key | `docker-compose.yml`, `kien-truc-tong-the.md:102` |
| 7.11 | Production guard kiểm HTTPS, secret, MFA, proxy, release SHA | `kien-truc-tong-the.md:102` |

**Chưa có bằng chứng:** deploy production thật, migration đã áp dụng trên production data, PayPal sandbox E2E, load test kết quả.

## 8. Kiểm thử

| # | Sự thật | Bằng chứng |
|---:|---|---|
| 8.1 | **8 project test** backend | `production/tests/*.csproj` + `production/tests/Modules/*/*.csproj` |
| 8.2 | Framework: **xUnit**, WebApplicationFactory, EF InMemory/SQLite/PostgreSQL | `production/tests/README.md` |
| 8.3 | **1.383 test method** (1.322 `[Fact]` + 61 `[Theory]`), 244 `[InlineData]` | Đếm trong `production/tests/**/*.cs` |
| 8.4 | Frontend: **466 test** trong **54 file**, Vitest + Testing Library | Đếm trong `production/frontend/src/**/*.test.tsx` |
| 8.5 | Runner chuẩn: `.\scripts\test.ps1`, **mỗi suite một process riêng** | `scripts/test.ps1`, `AGENTS.md` |
| 8.6 | Có test PostgreSQL thật (fixtures tự tạo/migrate/truncate DB test) | `production/tests/README.md` |
| 8.7 | Load test: **2 script k6** — `inventory-holds.k6.js`, `admission-check-in.k6.js` | `production/load-tests/` |
| 8.8 | **Không có** báo cáo kết quả load test trong repo | Tìm trong `docs/` — không có |
| 8.9 | **Không có** số liệu coverage | — |

## 9. Phân loại trạng thái

| Trạng thái | Hạng mục |
|---|---|
| ✅ **Đã triển khai** (có code + test) | Identity/RBAC/MFA, Catalog, MapDefinition, Inventory, Booking, Payment (PayPal), Ticketing, Admission (online), Media, Notification |
| 🟡 **Phụ thuộc cấu hình** | VNPAY (`Enabled=false`), FCM, Brevo, Telegram, MinIO/S3, RabbitMQ routing |
| 🟠 **Có code, chưa có bằng chứng runtime** | Offline check-in sync, PayPal sandbox E2E, migration trên production data, load test |
| ⚪ **Mô phỏng / legacy** | `SmsService` (Telegram/log), `/internal/holds/.../confirm`, Keycloak import path |
| ❌ **Không có** | Apple/Google Wallet, resale, dynamic pricing, partial refund, native mobile app, Elasticsearch, guest checkout |

## 10. Những điều **không được viết** trong báo cáo

1. ❌ "Hệ thống đã triển khai production" — không có bằng chứng.
2. ❌ "Tích hợp VNPay và PayPal" — VNPAY đang tắt.
3. ❌ "Backend .NET 9" — thực tế `net10.0`.
4. ❌ "RabbitMQ là message broker cho mọi event" — outbox dispatch in-process.
5. ❌ "Hệ thống dùng Keycloak" — đã thay bằng ASP.NET Identity + OpenIddict.
6. ❌ "Đã đạt latency < 50 ms" — NFR là target thiết kế, chưa đo.
7. ❌ "Đã chạy 1.383 test pass" — mới đếm được, chưa chạy.
8. ❌ "Hỗ trợ check-in offline đầy đủ" — có code nhưng MVP scope xếp Phase 2, chưa có bằng chứng runtime.
9. ❌ "Gửi SMS, push, email thật" — phụ thuộc credential; SMS là mô phỏng.
10. ❌ "Frontend chạy ở localhost:5173" khi nói về Docker — Docker dùng cổng 3000.
11. ❌ "231 endpoint trong OpenAPI" — OpenAPI mới có 71 path.
12. ❌ "Có partial refund" — chỉ full refund.

## 11. Việc còn phải xác minh ở tuần 3–4

- [ ] Đối chiếu 6 sơ đồ use case với 231 route hiện tại (có thể lệch nếu code đổi sau 27/10).
- [ ] Kiểm tra `TRACEABILITY.md` còn khớp source không.
- [ ] Render PNG cho 1–2 class diagram và kiểm tra bố cục.
- [ ] Xác nhận tên đề tài, tên trường/khoa.