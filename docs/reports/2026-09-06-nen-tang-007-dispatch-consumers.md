# Bàn giao NEN_TANG-007 — Dispatch outbox tới consumer (multi-consumer + inbox theo consumer)

- Ngày: 2026-09-06
- Branch: `nen-tang-007-dispatch-consumers` (base: `develop` @ `17cb731`, đã gồm merge PR #8 nen-tang-006)
- Task: NEN_TANG-007 — phase 1 (Nền tảng giao dịch)
- Trạng thái: **code platform hoàn tất + test pass (gồm Postgres thật); CHƯA đóng go-live** — còn đăng ký consumer thật cho các event hiện chưa có consumer và smoke staging.

## Tài liệu đã đọc (tái lập)

- `docs/00-tong-quan/bao-cao-ra-soat-tong-hop.md` (NEN_TANG-007), `goi-viec.md` (WP-NEN_TANG-007)
- `docs/module-nen-tang/01-nghiep-vu.md`, `02-ky-thuat.md`, `03-trien-khai.md` (NEN_TANG-007)
- Mã nguồn: `Ticketing.Infrastructure/Outbox/RoutingOutboxPublisher.cs`, `IOutboxMessageConsumer.cs`, `OutboxRepository.cs`, `Inbox/InboxRepository.cs`, `Ticketing.Api/OutboxWorker.cs`, `Modules/Ticketing.Inventory/Application/EventPublishedConsumer.cs` (+ đăng ký DI trong InventoryModuleExtensions)
- Test: `Ticketing.InventoryBooking.Tests/RoutingOutboxPublisherTests.cs`, `EventPublishedConsumerTests.cs`

## Thiếu sót gốc

1. `RoutingOutboxPublisher` dùng `FirstOrDefault(...)` → chỉ gọi consumer ĐẦU TIÊN khớp EventType, các consumer khác (tương lai: Notification, Ticketing cùng subscribe `catalog.event.published`) không được gọi.
2. Fallback "fake-publisher" đánh processed cho MỌI event không có consumer → event nghiệp vụ bị âm thầm drop, không có dấu hiệu cho vận hành.
3. Retry/replay: chưa có dedup tập trung theo consumer — phụ thuộc từng consumer tự làm inbox bên trong.

## Thay đổi production

**`Ticketing.Infrastructure/Outbox/IOutboxMessageConsumer.cs`**
- Thêm `string ConsumerName { get; }` — khóa inbox dedup (nhiều consumer có thể cùng EventType nhưng phải khác ConsumerName).

**`Ticketing.Infrastructure/Outbox/RoutingOutboxPublisher.cs`** (viết lại PublishAsync)
- Dispatch tới **tất cả** consumer có `EventType` khớp (foreach, không FirstOrDefault).
- Dedup trung tâm theo `(ConsumerName, messageId)`:
  - đã processed → skip (log);
  - HandleAsync thành công → `MarkProcessedAsync(consumerName, messageId)`;
  - HandleAsync lỗi → propagate để worker MarkFailed + retry; consumer khác đã thành công được inbox bảo vệ khi replay.
- Không consumer khớp:
  - event `demo.*` (test/dev từ OutboxController) → fallback fake idempotent (giữ hành vi cũ);
  - event khác → ném `OutboxConsumerMissingException` → worker retry/quarantine (không drop, không đánh dấu published âm thầm; khi consumer được thêm sau, message claim lại và dispatch được — không mất event).

**`Ticketing.Infrastructure/Outbox/OutboxConsumerMissingException.cs`** (mới)
- Exception chuyên dụng `No consumer registered for outbox event type '{eventType}'.`

**`Ticketing.Inventory/Application/EventPublishedConsumer.cs`**
- Implement `ConsumerName` (dùng chung hằng `inventory:event-published`); giữ dedup bên trong như lớp bảo vệ thứ hai.

**Test `Ticketing.InventoryBooking.Tests`**
- Fix vỡ compile do thay đổi NEN_TANG-006 (`OutboxMessage` thêm `LeaseUntil`): `RoutingOutboxPublisherTests.CreateMessage` + `EventPublishedConsumerTests.CreateMessage` — đây là follow-up cần thiết (InventoryBooking.Tests không được build trong commit NEN_TANG-006).
- `RoutingOutboxPublisherTests` viết lại theo ngữ nghĩa mới + các case bổ sung.

## Test command và kết quả (máy local, .NET 9.0.103, PostgreSQL localhost)

```text
$env:MSBUILDDISABLENODEREUSE='1'

dotnet build production/backend/src/Ticketing.Api/Ticketing.Api.csproj --no-restore -m:1 -nodeReuse:false
→ Build succeeded. 0 Warning(s) 0 Error(s)

dotnet test production/tests/Ticketing.InventoryBooking.Tests/Ticketing.InventoryBooking.Tests.csproj -m:1 -nodeReuse:false --filter "FullyQualifiedName~RoutingOutboxPublisher"
→ Passed: 6, Failed: 0

dotnet test .../Ticketing.InventoryBooking.Tests.csproj --no-build ... --filter "FullyQualifiedName~EventPublishedConsumerTests"
→ Passed: 6, Failed: 0   (integration Postgres thật)

dotnet test production/tests/Ticketing.Api.Tests.csproj -m:1 -nodeReuse:false --filter "FullyQualifiedName~Outbox"
→ Passed: 9, Failed: 0
```

## Cases đã kiểm chứng

- 1 consumer → dispatch đúng.
- **2 consumer cùng EventType → cả hai đều nhận message.**
- **Consumer A thành công, consumer B lỗi → replay: A bị skip (inbox theo ConsumerName), B chạy lại** — side effect không lặp.
- Event nghiệp vụ không consumer (`media.deleted`) → `OutboxConsumerMissingException`, không đánh dấu processed.
- Event `demo.*` không consumer → fallback fake idempotent (replay skip).
- Consumer throw → exception propagate tới worker.
- `EventPublishedConsumer` vẫn hoạt động đúng trên Postgres (provision + dedup).

## Rủi ro còn lại và rollback

- Event hiện chưa consumer thật: `media.deleted`, các event Catalog cancelled/closed nếu có — từ nay sẽ vào retry/quarantine khi worker bật (thay vì drop âm thầm). Đây là hành vi đích của task nhưng cần chú ý vận hành backlog cho tới khi module phase 3/10 đăng ký consumer.
- Smoke 2 replica/crash trên staging chưa chạy.
- Rollback: revert commit này; exception mới + thay đổi interface chỉ ảnh hưởng code trong cùng release.

## Cập nhật tài liệu kèm theo

- `docs/00-tong-quan/bao-cao-ra-soat-tong-hop.md`: dòng NEN_TANG-007.

## Đề xuất task kế tiếp

- NEN_TANG-005 (CrossModuleUnitOfWork completed-state) → VAN_HANH-002 (bootstrap Booking schema) → NEN_TANG-008 (chuẩn hóa lỗi/correlation) hoặc tiếp tục theo thứ tự phase 1 còn lại.
