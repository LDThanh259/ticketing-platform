# Kiến trúc tổng thể — production

Cập nhật 2026-10-21, đối chiếu source tại `382ea5c43c7d0bf0aa4a9964627d2cc8810b7552`. Hiện trạng code/config được rà soát tĩnh, **chưa phải bằng chứng runtime hoặc production-ready**.

## Phạm vi và nguồn tin cậy

Tài liệu này thay mô tả kiến trúc ngày 06/09/2026 ở snapshot `ebf425424117de0351df03be4ae81bc877f469ce`. Các [báo cáo tổng hợp](bao-cao-ra-soat-tong-hop.md), [kiểm kê](kiem-ke-production.md), [schema](schema-du-lieu-production.md) và nhiều module docs còn trạng thái lịch sử; không dùng câu “chưa triển khai” của chúng để phủ định code hiện tại.

Xem [kế hoạch 21/10](../reviews/2026-10-21-remediation-plan.md), [prompt sửa](../reviews/2026-10-21-fix-agent-prompts.md), [prompt xác minh](../reviews/2026-10-21-verification-prompts.md), [câu hỏi owner](../reviews/2026-10-21-owner-questions.md). Chỉ tổng quan này được làm mới, không tuyên bố toàn bộ docs đã cập nhật.

- [Báo cáo tổng hợp theo chức năng](bao-cao-ra-soat-tong-hop.md).
- [Gói việc theo chức năng](goi-viec.md).
- [Đối chiếu báo cáo cũ](doi-chieu-bao-cao-cu.md).
- [Kiểm kê source production](kiem-ke-production.md).
- [Schema dữ liệu production](schema-du-lieu-production.md).
- [Danh mục model nghiệp vụ](danh-muc-model.md).
- [Contract chung và quyết định thiết kế](hop-dong-chung.md).
- [Hướng dẫn môi trường và nghiệm thu](van-hanh-chung.md).
## Runtime và điểm vào

- Backend modular monolith ASP.NET Core target `net10.0`, EF Core `10.0.13`, Npgsql EF provider `10.0.3`: [project](../../production/backend/src/Ticketing.Api/Ticketing.Api.csproj).
- Host thật: [Program.Main](../../production/backend/src/Ticketing.Api/Program.cs); [Dockerfile](../../production/backend/Dockerfile) chỉ build/publish source trong `src/`.
- Frontend React 18 + TypeScript, Vite 5, Router 6, Tailwind 3, Konva/react-konva, SignalR: [manifest](../../production/frontend/package.json). [main.tsx](../../production/frontend/src/main.tsx) gắn router/auth; [App.tsx](../../production/frontend/src/App.tsx) sở hữu routes.
- Android là Java WebView shell mở /scanner và dùng web session/camera page: [README](../../production/android-scanner/README.md).
- PostgreSQL quyết định inventory/financial state; realtime là advisory và phải phục hồi bằng snapshot: [reservation](../../production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationService.cs), [ADR-005](../adr/005-realtime-protocol.md).

## Sơ đồ hiện trạng

```mermaid
flowchart LR
  Browser["React SPA / Scanner WebView"] --> Nginx["Nginx"]
  Nginx --> API["ASP.NET Core API + BFF"]
  Browser --> Auth["OpenIddict protocol endpoints"]
  API --> Identity["Identity / RBAC / MFA"]
  API --> Catalog["Catalog / MapDefinition"]
  API --> Booking["Booking"]
  Booking --> Inventory["Inventory"]
  API --> Payment["Payment"]
  Payment --> Provider["PayPal / VNPAY khi bật"]
  Payment --> Booking
  Payment --> Inventory
  API --> Admission["Admission online / offline sync"]
  Identity --> PG[("PostgreSQL chung")]
  Catalog --> PG
  Booking --> PG
  Inventory --> PG
  Payment --> PG
  Admission --> PG
  PG --> Outbox["Outbox: money / auxiliary"]
  Outbox --> Tickets["Ticketing"]
  Outbox --> Inventory
  Outbox --> Notification["Notification"]
  Tickets --> PG
  PG --> Listener["LISTEN / NOTIFY"]
  Listener --> Hub["SignalR AvailabilityHub"]
  Hub --> Browser
  API --> Media["Media"]
  Media --> Storage["Local / MinIO"]
  Media --> Rabbit["RabbitMQ"]
  Rabbit --> Video["Video worker"]
  Notification --> Channels["Brevo / FCM / Telegram simulation"]
```

Đây là luồng tổng hợp, không phải đồ thị ProjectReference. Outbox dispatch consumer trong process; RabbitMQ là tích hợp riêng, không phải mọi event đều qua broker. [Program](../../production/backend/src/Ticketing.Api/Program.cs), [dispatcher](../../production/backend/src/Ticketing.Infrastructure/Outbox/RoutingOutboxPublisher.cs), [Notification registration](../../production/backend/src/Modules/Ticketing.Notification/NotificationModuleExtensions.cs).

## Kiểm kê module

| Module | Trách nhiệm có trong code | Nguồn đọc đầu tiên |
|---|---|---|
| Identity | Account ASP.NET Identity, OpenIddict, BFF session, bearer migration modes, org/RBAC/MFA | [registration](../../production/backend/src/Modules/Ticketing.Identity/IdentityModuleExtensions.cs), [Account API](../../production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs) |
| Catalog | Venue/event/show/ticket type, review/publish, integration event | [submit handler](../../production/backend/src/Modules/Ticketing.Catalog/Application/Commands/SubmitEventCommandHandler.cs) |
| MapDefinition | Geometry live, revision, immutable snapshot, owner/org scope | [service](../../production/backend/src/Modules/Ticketing.MapDefinition/Application/VenueMapService.cs) |
| Inventory | Reserved units, GA buckets, hold/sell/release/expiry, availability | [reservation](../../production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationService.cs) |
| Booking | Public hold/quote/order, server pricing/fee, buyer consent/seat snapshot | [public API](../../production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs) |
| Payment | Attempts, verified settlement, refund, exceptions/reconciliation | [settlement](../../production/backend/src/Modules/Ticketing.Payment/Application/PaymentSettlementService.cs) |
| Ticketing | Paid-order issuance, ticket lifecycle, QR/revocation | [issuer](../../production/backend/src/Modules/Ticketing.Ticketing/Application/TicketIssuer.cs) |
| Admission | Gate/assignment, atomic online check-in, offline bundle/sync | [check-in](../../production/backend/src/Modules/Ticketing.Admission/Application/CheckInService.cs), [offline](../../production/backend/src/Modules/Ticketing.Admission/Application/OfflineCheckInServices.cs) |
| Media | Direct/presigned/multipart upload, validation, variants/video | [service](../../production/backend/src/Modules/Ticketing.Media/Application/Services/MediaService.cs) |
| Notification | Scoped templates/config, preferences, email/push/in-app, schedule | [registration](../../production/backend/src/Modules/Ticketing.Notification/NotificationModuleExtensions.cs) |
| Core/Infrastructure | Contracts, UoW, outbox/inbox, audit, cache, middleware | [UoW](../../production/backend/src/Ticketing.Infrastructure/Persistence/CrossModuleUnitOfWork.cs), [registration](../../production/backend/src/Ticketing.Infrastructure/InfrastructureExtensions.cs) |

Payment/Ticketing/Admission đã có implementation và endpoint wiring, không còn trống. Điều đó chưa chứng minh mọi case đã nghiệm thu: [composition root](../../production/backend/src/Ticketing.Api/Program.cs).

## Luồng chính và invariant

1. Auth: frontend vào /auth; account API xác minh password/MFA; OpenIddict code + PKCE đi qua BFF login/callback để tạo ticketing_session. Access/refresh token ở server, client cookie + CSRF. Keycloak bearer modes còn tồn tại cho tương thích/migration. [frontend auth](../../production/frontend/src/shared/auth.tsx), [AuthController](../../production/backend/src/Modules/Ticketing.Identity/Api/AuthController.cs), [SessionService](../../production/backend/src/Modules/Ticketing.Identity/Application/SessionService.cs).
2. Publish ghi outbox; Inventory validate snapshot rồi provision unit/bucket và inbox cùng transaction. [submit](../../production/backend/src/Modules/Ticketing.Catalog/Application/Commands/SubmitEventCommandHandler.cs), [consumer](../../production/backend/src/Modules/Ticketing.Inventory/Application/EventPublishedConsumer.cs).
3. Hold TTL 15 phút theo DB time, idempotency và transaction Booking–Inventory; checkout chụp server price/fee/buyer consent/seat allocation, không gia hạn hold. [hold](../../production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateHoldHandler.cs), [order](../../production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateOrderHandler.cs).
4. Verified payment khóa attempt/order/hold; Paid + Sold + payment.confirmed cùng commit. Late success đi refund/reconciliation. TicketIssuer đọc lại Paid, khóa order, chống phát trùng item/ordinal; ticket.issued kích hoạt notification. [settlement](../../production/backend/src/Modules/Ticketing.Payment/Application/PaymentSettlementService.cs), [issuer](../../production/backend/src/Modules/Ticketing.Ticketing/Application/TicketIssuer.cs).
5. Online check-in kiểm gate/assignment, chữ ký QR, ticket state dưới khóa và commit check-in/idempotency cùng nhau. Offline có guarantee khác: owner chấp nhận revoke sau bundle và đối soát timestamp client best-effort, chưa tự tạo go-live approval. [CheckInService](../../production/backend/src/Modules/Ticketing.Admission/Application/CheckInService.cs), [PD-011](../product/decision-backlog.md).

## Dữ liệu và migration

Có 11 DbContext: Identity, Auth, Notification, Media, Inventory, MapDefinition, Catalog, Booking, Payment, Ticketing, Admission. Auth dùng schema auth; các module hiện dựa DB chung và UoW chia sẻ connection/transaction khi cần. [Auth model](../../production/backend/src/Modules/Ticketing.Identity/Infrastructure/Persistence/Auth/AuthDbContext.cs), [bootstrap](../../production/backend/src/Ticketing.Api/Program.cs), [UoW](../../production/backend/src/Ticketing.Infrastructure/Persistence/CrossModuleUnitOfWork.cs).

Bootstrap giữ advisory lock; Booking trước Ticketing trước Admission do FK. Production cấm ApplyOnStartup, chạy --migrate trong release step. Không tách DB hoặc bỏ FK chỉ vì có outbox: [ADR-012](../adr/012-booking-ticketing-admission-database-separation.md).

TicketType là cấu hình hạng/giá; InventoryUnit là ghế theo show; InventoryBucket là capacity GA; Hold là giữ chỗ tạm; Order là snapshot checkout; PaymentAttempt là lần thanh toán; Ticket là admission unit; CheckIn là lịch sử nhận vé. Nguồn models: [Booking](../../production/backend/src/Modules/Ticketing.Booking/Infrastructure/Persistence/BookingDbContext.cs), [Inventory](../../production/backend/src/Modules/Ticketing.Inventory/Infrastructure/Persistence/InventoryDbContext.cs), [Ticketing](../../production/backend/src/Modules/Ticketing.Ticketing/Persistence/TicketingDbContext.cs), [Admission](../../production/backend/src/Modules/Ticketing.Admission/Persistence/AdmissionDbContext.cs).

## Vận hành và giới hạn xác minh

- [Compose](../../production/docker-compose.yml)/environment cấp cấu hình; guard production kiểm HTTPS, secret, MFA, proxy, release SHA. QR key file-only được hỗ trợ qua startup guard và test; Compose parse vẫn không chứng minh deployment boot.
- Có Serilog/correlation và metrics OTel → Prometheus → Alertmanager. Readiness không thay purchase E2E: [health](../../production/backend/src/Ticketing.Api/Controllers/HealthController.cs), [collector](../../production/observability/otel-collector.yaml), [alerts](../../production/observability/alerts.yml).
- Có backend unit/integration/PostgreSQL/concurrency và frontend Vitest. Backend chạy [scripts/test.ps1](../../scripts/test.ps1), mỗi suite một process: [README tests](../../production/tests/README.md).
- FIX-001 đã có migration `20261021125947_PreserveHistoricalSeatAllocations` để giữ allocation lịch sử và cho phép mua lại ghế đã release; chưa áp dụng/rehearse migration trên production data. P1 còn lại gồm rollout runtime .NET 10 trước 10/11/2026. P2/P3 và acceptance tại [kế hoạch](../reviews/2026-10-21-remediation-plan.md).
- Frontend test chạy trong CI workflow; đợt audit hiện tại chạy local 464/464. Đây không thay cho rehearsal migration trên PostgreSQL production-like hoặc PayPal sandbox E2E. Xem [FIX_REPORT](../../FIX_REPORT.md) và [vòng 2](../reviews/2026-10-21-verification-prompts.md).
