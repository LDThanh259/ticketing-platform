# Bàn giao NEN_TANG-006 — Ghi và claim outbox (lease atomic)

- Ngày: 2026-09-06
- Branch: `nen-tang-006-outbox-lease` (base: `develop` @ `d4a0e5a`, đã gồm merge media-007-008-gate)
- Task: NEN_TANG-006 — phase 1 (Nền tảng giao dịch) của [ke-hoach-trien-khai-toan-project.md](../00-tong-quan/ke-hoach-trien-khai-toan-project.md)
- Trạng thái: **code platform hoàn tất + test Postgres thật pass; CHƯA đóng go-live** — còn adoption ở caller module (CATALOG-015, Media delete, ...) và smoke staging 2 replica/crash.

## Tài liệu đã đọc (tái lập tra cứu)

- `docs/README.md`, `docs/00-tong-quan/bao-cao-ra-soat-tong-hop.md` (NEN_TANG-006), `goi-viec.md` (WP-NEN_TANG-006)
- `docs/module-nen-tang/01-nghiep-vu.md`, `02-ky-thuat.md`, `03-trien-khai.md` (NEN_TANG-006/007)
- Mã nguồn: `production/backend/src/Ticketing.Infrastructure/Outbox/OutboxRepository.cs`, `Inbox/InboxRepository.cs`, `Outbox/RoutingOutboxPublisher.cs`, `Persistence/CrossModuleUnitOfWork.cs` (ADR-006), `Ticketing.Api/OutboxWorker.cs`, `Ticketing.Api/Program.cs` (DDL bootstrap), module callers (`SubmitEventCommandHandler`, `MediaService`, ...)
- Test: `production/tests/OutboxRepositoryTests.cs`, các fake `IOutboxRepository` trong Media/Catalog tests

## Thiếu sót gốc (từ báo cáo tổng hợp)

1. `PostgresOutboxRepository.WriteAsync` mở connection riêng → outbox INSERT không cùng transaction với thay đổi aggregate (message có thể thiếu khi aggregate commit thành công nhưng INSERT outbox fail — và ngược lại).
2. `ClaimPendingAsync` chỉ tăng `attempts`, **không đặt lease**: sau commit claim, mọi worker/replica có thể claim lại cùng message → double dispatch.

## Thay đổi production

**`Ticketing.Infrastructure/Outbox/OutboxRepository.cs`**
- Record `OutboxMessage` thêm `DateTimeOffset? LeaseUntil` (trước `LastError`).
- `IOutboxRepository` thêm overload:
  `WriteAsync(aggregateType, aggregateId, eventType, payload, NpgsqlConnection connection, NpgsqlTransaction? transaction, CancellationToken)` — ghi outbox trên connection/transaction của caller; không sở hữu vòng đời; caller commit.
- `InMemoryOutboxRepository`: mô phỏng lease (default 30s, bơm clock/lease qua ctor cho test deterministic); claim trong khóa (`SemaphoreSlim`) đặt `Attempts+1` + `LeaseUntil`; `MarkPublishedAsync`/`MarkFailedAsync` xoá lease. Overload transaction delegate về write thường (bản chất in-memory).
- `PostgresOutboxRepository`:
  - Ctor đọc `Outbox:LeaseSeconds` (default 30).
  - `ClaimPendingAsync`: cùng một `UPDATE ... FROM cte ... FOR UPDATE SKIP LOCKED` set `attempts = attempts+1, lease_until = now() + make_interval(secs => @lease_seconds)`, predicate `(lease_until IS NULL OR lease_until < now())`, `RETURNING` thêm `lease_until`.
  - `MarkPublishedAsync`/`MarkFailedAsync`: `lease_until = NULL`.
  - Overload `WriteAsync` dùng chung SQL insert trên connection/transaction được truyền.

**`Ticketing.Api/Program.cs`** — DDL bootstrap outbox:
- `CREATE TABLE` thêm cột `lease_until timestamp with time zone`.
- Thêm `ALTER TABLE outbox_messages ADD COLUMN IF NOT EXISTS lease_until ...` (upgrade DB cũ idempotent).

**`Ticketing.Api.Tests.csproj`** — sửa bug build-config có sẵn: thiếu `Compile Remove` cho `Modules\Ticketing.MapDefinition.Tests\**\*.cs` (project test riêng) → obj sinh trùng attribute khi build root tests (CS0579). Bổ sung Remove + None Remove.

**Fake test** (Media, Catalog): bổ sung implement overload mới cho `IOutboxRepository` + `using Npgsql`.

Không đổi schema ngoài cột mới `lease_until` (không migration EF — bảng outbox do bootstrap quản lý); consumer/inbox idempotency giữ nguyên.

## Test command và kết quả (máy local, .NET SDK 9.0.103, PostgreSQL localhost `ticketing_dev`)

```text
$env:MSBUILDDISABLENODEREUSE='1'

# Build toàn backend
dotnet build production/backend/src/Ticketing.Api/Ticketing.Api.csproj --no-restore -m:1 -nodeReuse:false
→ Build succeeded. 0 Warning(s) 0 Error(s)

# Test outbox (root test project) — 2 integration Postgres chạy thật trên ticketing_dev
dotnet test production/tests/Ticketing.Api.Tests.csproj -m:1 -nodeReuse:false --filter "FullyQualifiedName~Outbox"
→ Passed: 9, Failed: 0

# Regression Media (interface IOutboxRepository thay đổi)
dotnet test production/tests/Modules/Ticketing.Media.Tests/Ticketing.Media.Tests.csproj --no-build ...
→ Passed: 69, Failed: 0
```

## Negative/concurrency cases đã kiểm chứng

- Claim đặt lease → worker/replica thứ hai claim ngay không lấy được message (double-claim chặn).
- Hết hạn lease → claim lại được, `Attempts` tăng.
- 2 worker claim đồng thời (in-memory) → nhận 2 message khác nhau, mỗi message Attempts=1.
- `MarkPublished` xoá lease, backlog về 0.
- `MarkFailed` xoá lease; retry chỉ xảy ra sau `next_attempt_at`.
- Postgres thật: insert 2 message → claim 2 (lease), claim lần 2 rỗng, ép lease hết hạn → claim lại Attempts=2, publish 1 message → claim còn 1 message Attempts=3.
- Postgres thật: `WriteAsync` trên transaction shared; **rollback → không còn outbox message nào**; commit → message tồn tại và claim được.

## Rủi ro còn lại và rollback

- Adoption tại caller module chưa làm (từng module là task riêng: CATALOG-015 sẽ enlist CatalogDbContext + outbox cùng connection/transaction; Media/Notification tương tự khi chạm tới).
- 2-replica/crash drill ngoài đơn DB cần smoke staging (2 instance OutboxWorker + kill giữa claim/dispatch).
- `InMemoryOutboxRepository` mô phỏng lease đơn tiến trình — chỉ đảm bảo hành vi tương đương trong test, không phải đảm bảo production.
- Rollback: revert commit (2 file production + csproj + tests + docs); cột `lease_until` để lại vô hại (nullable), không cần migration down.

## Cập nhật tài liệu kèm theo

- `docs/00-tong-quan/bao-cao-ra-soat-tong-hop.md`: cập nhật dòng NEN_TANG-006.

## Đề xuất task kế tiếp

- NEN_TANG-007 (RoutingOutboxPublisher dispatch multi-consumer + inbox theo consumer) rồi NEN_TANG-005 (CrossModuleUnitOfWork completed-state), sau đó VAN_HANH-002 (bootstrap Booking schema).
