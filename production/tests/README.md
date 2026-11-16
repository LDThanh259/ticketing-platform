# Production backend tests

Cập nhật 2026-10-21 theo source baseline `382ea5c43c7d0bf0aa4a9964627d2cc8810b7552`. Đã có nhiều suite unit/integration/PostgreSQL/concurrency, không còn chỉ là scaffold. Đợt cập nhật tài liệu chưa chạy tests hoặc đo coverage.

## Runner bắt buộc

Từ repository root:

```powershell
.\scripts\test.ps1
.\scripts\test.ps1 -Project Ticketing.InventoryBooking.Tests
.\scripts\test.ps1 -Project Ticketing.Api.Tests -Filter 'FullyQualifiedName~PaymentSettlement'
```

[Runner](../../scripts/test.ps1) phát hiện .csproj dưới production/tests, chạy mỗi suite bằng process dotnet test riêng, mặc định Release. Không gộp assemblies hoặc viết reflection runner: lệch SignalR/shared framework và sync-void/async handling có thể tạo false failures. Xem [AGENTS.md](../../AGENTS.md).

## Tám suite hiện có

| Project | Phạm vi / test tiêu biểu |
|---|---|
| [Ticketing.Api.Tests](Ticketing.Api.Tests.csproj) | Identity/account/RBAC/MFA, CSRF, UoW/outbox, payment/issuance/QR, API; [settlement](PaymentSettlementPostgresTests.cs), [CSRF](CsrfMiddlewareTests.cs) |
| [Ticketing.InventoryBooking.Tests](Ticketing.InventoryBooking.Tests/Ticketing.InventoryBooking.Tests.csproj) | Seat/GA reservation/expiry, booking API, fee/allocation, realtime; [concurrency](Ticketing.InventoryBooking.Tests/InventoryReservationServiceTests.cs), [allocation](Ticketing.InventoryBooking.Tests/BookingSeatAllocationTests.cs) |
| [Ticketing.OrganizerCenter.Tests](Ticketing.OrganizerCenter.Tests/Ticketing.OrganizerCenter.Tests.csproj) | Permission/query/sales isolation; [sales](Ticketing.OrganizerCenter.Tests/OrganizerSalesQueryTests.cs) |
| [Ticketing.Admission.Tests](Modules/Ticketing.Admission.Tests/Ticketing.Admission.Tests.csproj) | QR/check-in, gates/assignments, persistence/migration, offline; [check-in](Modules/Ticketing.Admission.Tests/CheckInServiceTests.cs) |
| [Ticketing.Catalog.Tests](Modules/Ticketing.Catalog.Tests/Ticketing.Catalog.Tests.csproj) | Domain, publish/map/currency, queries/PostgreSQL races; [races](Modules/Ticketing.Catalog.Tests/Infrastructure/CatalogPostgresRaceTests.cs) |
| [Ticketing.MapDefinition.Tests](Modules/Ticketing.MapDefinition.Tests/Ticketing.MapDefinition.Tests.csproj) | Scope/resource limits, versions/migration; [service](Modules/Ticketing.MapDefinition.Tests/Application/VenueMapServiceTests.cs) |
| [Ticketing.Media.Tests](Modules/Ticketing.Media.Tests/Ticketing.Media.Tests.csproj) | Upload/storage permissions, magic bytes, images/video; [service](Modules/Ticketing.Media.Tests/Services/MediaServiceTests.cs) |
| [Ticketing.Notification.Tests](Modules/Ticketing.Notification.Tests/Ticketing.Notification.Tests.csproj) | Config authorization, delivery/template/schedule, email/RabbitMQ/PostgreSQL; [delivery](Modules/Ticketing.Notification.Tests/Application/DeliveryFailurePropagationTests.cs) |

Stack tùy suite: xUnit, Test SDK, WebApplicationFactory, EF InMemory/SQLite và PostgreSQL/Npgsql. Version/references nằm trong từng project; không phải mọi test đều E2E.

## PostgreSQL và cách ly

**Fixtures có thể tạo/migrate DB và truncate bảng. Chỉ dùng PostgreSQL test riêng, dữ liệu synthetic; không dùng production hoặc DB developer đang làm việc.** Ví dụ: [reset helper](Ticketing.InventoryBooking.Tests/PostgresTestDatabase.cs), [Admission fixture](Modules/Ticketing.Admission.Tests/AdmissionPostgresFixture.cs).

Đọc job backend-full-postgres trong [CI](../../.github/workflows/ci.yml) để dựng PostgreSQL 16 và các DB riêng. Biến phải khớp fixture:

- TEST_POSTGRES, ConnectionStrings__Postgres.
- TICKETING_TEST_DB, TICKETING_INV_TEST_DB, TICKETING_MAP_TEST_DB.
- TICKETING_BOOKING_API_TEST_DB, TICKETING_CONFIRM_TEST_DB.
- Admission có fallback TICKETING_ADMISSION_TEST_DB nhưng ưu tiên TEST_POSTGRES: [resolver](Modules/Ticketing.Admission.Tests/AdmissionPostgresFixture.cs).
- REQUIRE_TEST_POSTGRES=true là full-DB gate CI sử dụng; vẫn phải xem skipped thực tế, không giả định mọi fixture xử lý cờ giống nhau.

Không ghi password/connection string vào report. Cấp quyền tạo DB nếu fixture cần; kiểm schema/reset scope trước khi chạy.

Một số PostgreSQL tests skip khi dependency không sẵn sàng. Skip không phải pass và không là evidence chống overbooking/duplicate payment/check-in: [PostgresFact](PaymentSettlementPostgresTests.cs), [AdmissionPostgresFact](Modules/Ticketing.Admission.Tests/AdmissionPostgresFixture.cs).

## Build và các lớp kiểm chứng

Từ repo root:

```powershell
dotnet restore production/Ticketing.sln
dotnet build production/Ticketing.sln -c Release --no-restore
.\scripts\test.ps1
```

Solution root không thay runner discovery; đối chiếu đủ tám test project. CI có DB-independent/full PostgreSQL jobs, migration lặp/concurrent và integration smoke: [workflow](../../.github/workflows/ci.yml).

Frontend dùng npm test riêng: [README](../frontend/README.md), [Vitest](../frontend/vitest.config.ts). [k6](../load-tests) không nằm trong xUnit. Purchase browser E2E, provider sandbox, restore/load staging cần evidence riêng, không suy từ unit tests/health.

## Regression cần bổ sung hoặc xác minh

- Expired order → release → checkout cùng ghế, giữ history và race late payment: FIX-001.
- Production QR file-only/PEM-only, missing/malformed keys và host boot: FIX-002.
- Runtime upgrade cùng auth/payment/inventory/ticket/check-in/migration: FIX-003.

Xem [prompt sửa](../../docs/reviews/2026-10-21-fix-agent-prompts.md), [VERIFY-01/02](../../docs/reviews/2026-10-21-verification-prompts.md). Report cần commit, versions, lệnh/cwd/exit code, pass/fail/skip và artefact redacted. Chưa chạy thì ghi chưa xác minh; không trích pass lịch sử thành kết quả HEAD.
