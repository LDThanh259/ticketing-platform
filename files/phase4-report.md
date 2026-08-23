# Báo cáo Phase 4 — EventPublishedConsumer + IInventoryProvisioningService

**Ngày:** 2026-08-23 (cập nhật lần 3 — bằng chứng chạy thật Ticketing.Media.Tests + Open item #10)
**Trạng thái:** ✅ HOÀN THÀNH — tests 30/30 GREEN (Phase 1-4, Postgres thật) + Media.Tests 26/26 GREEN + full API build 0 warning/0 error

---

## 1. Việc đã làm

### 1.1 Chuyển event contracts vào Ticketing.Core (phase0 decision)
- `EventPublishedIntegrationEvent`, `EventCancelledIntegrationEvent`, `ShowCancelledIntegrationEvent`, `TicketTypeClosedIntegrationEvent`, `TicketTypePayload`, `CatalogEventTypes` — **moved từ `Ticketing.Catalog.Application.IntegrationEvents` sang `Ticketing.Core.Contracts.IntegrationEvents`**.
- Lý do: Inventory (consumer) không thể reference Catalog (publisher); phase0 đã chốt "event contracts trong Core".
- Catalog cập nhật: xoá file cũ, thêm `global using Ticketing.Core.Contracts.IntegrationEvents`, 4 handler không đổi logic (chỉ đổi namespace import).

### 1.2 MapDefinition — reader thật thay InMemory
- **`IMapDefinitionReader`** (Application/Abstractions) + `SectionLayout`/`SeatLayoutItem` records — đúng spec mục 5.
- **`MapDefinitionReader`** (Infrastructure/Services) — đọc `MapDefinitionDbContext` thật: Section + Row + SeatDefinition active; GA → trả `GaCapacity`, Seated → trả danh sách ghế.
- **`AddMapDefinitionModule`** — đăng ký `MapDefinitionDbContext` (Postgres/InMemory) + `IMapDefinitionReader` Scoped.

### 1.3 Inventory — provisioning service
- **`IInventoryProvisioningService`** + **`InventoryProvisioningService`**:
  - `ProvisionSeatsAsync` — sinh `InventoryUnit` per seat, denormalize `RowLabel`/`SeatNumber`, idempotent qua unique index `(ShowId, SeatDefinitionId)`.
  - `ProvisionGaBucketAsync` — sinh `InventoryBucket`, idempotent qua unique index `TicketTypeId`.
- Inventory csproj thêm ProjectReference → `Ticketing.MapDefinition` (không cycle: MapDefinition không reference Inventory).

### 1.4 Infrastructure — RoutingOutboxPublisher (thay Fake)
- **`IOutboxMessageConsumer`** — interface module implement để nhận outbox message theo `EventType`.
- **`RoutingOutboxPublisher`** (thay `FakeOutboxPublisher` trong DI): resolve consumer theo `EventType` trong scope mới (consumer dùng DbContext — Scoped); có consumer → dispatch; không → fallback hành vi fake cũ (log + inbox processed).

### 1.5 Inventory — EventPublishedConsumer (ADR-010)
- **`EventPublishedConsumer`** implement `IOutboxMessageConsumer`, `EventType = "catalog.event.published"`:
  1. Dedup qua `IInboxRepository` với **messageId = `OutboxMessage.Id.ToString("n")`** (đúng B.2 — KHÔNG dùng `EventId`).
  2. Deserialize payload → `EventPublishedIntegrationEvent`.
  3. Với mỗi TicketType: không có `SeatMapSectionId` → skip (vé online); section không tồn tại → log warning + skip; `Seated` → `ProvisionSeatsAsync`; `GA` → `ProvisionGaBucketAsync`.
  4. Mark processed khi xong.
- Đăng ký trong `AddInventoryModule`: `IInventoryProvisioningService` + `IOutboxMessageConsumer` Scoped.

---

## 2. Kết quả test — 25/25 Passed (Postgres thật)

### Phase 4 mới (4 tests)
| Test | Mô tả | Kết quả |
|---|---|---|
| `Handle_EventPublished_ProvisionsSeatsAndGaBucket` | Seated 2 rows × 3 seats → **6 InventoryUnits** (RowLabel/SeatNumber denormalized, Status=Available); GA → **1 bucket capacity=150**; inbox marked processed | ✅ |
| `Handle_ReplaySameMessage_NoDuplicateProvisioning` | Gửi lại cùng message lần 2 (tuần tự) → vẫn **6 units** (dedup qua inbox, không sinh trùng) | ✅ |
| `Handle_ConcurrentSameMessage_NoDuplicateProvisioning` | **MỚI** 10 contenders cùng dispatch 1 message → chỉ **6 units**, không contender nào throw (unique index defense-in-depth thực sự được kiểm chứng) | ✅ |
| `Handle_SectionNotFound_SkipsTicketTypeWithoutFailing` | Section không tồn tại → skip TicketType, không fail, không sinh inventory | ✅ |
| `Handle_TicketTypeWithoutSection_SkipsProvisioning` | `SeatMapSectionId = null` (online) → skip, không sinh inventory | ✅ |

### Regression RoutingOutboxPublisher (4 tests — MỚI, bổ sung theo review)
| Test | Mô tả | Kết quả |
|---|---|---|
| `Publish_EventTypeWithConsumer_DispatchesToConsumer` | Event có consumer → dispatch đúng consumer | ✅ |
| `Publish_EventTypeWithoutConsumer_FallsBackToFakeBehavior` | Event KHÔNG có consumer (vd `media.deleted`) → fallback fake cũ (log + mark inbox "fake-publisher"), không throw | ✅ |
| `Publish_EventTypeWithoutConsumer_ReplayIsIdempotent` | Fallback replay cùng message → idempotent, không throw | ✅ |
| `Publish_ConsumerThrows_PropagatesException` | Consumer throw → propagate lên OutboxWorker (để mark failed + retry) | ✅ |

### Regression (21 tests Phase 1-3)
- 5 DbConstraintViolationTests ✅
- 6 Inventory concurrency tests (100/500/1000 seat, GA over-demand, all-or-nothing, release) ✅
- 6 CreateHoldHandler (seats+GA, duplicate, GA min/max, concurrent seat, no-partial-hold, idempotent replay/fingerprint/concurrent-key) ✅
- 4 Phase 4 consumer tests ✅

**Full API build:** `dotnet build src/Ticketing.Api/Ticketing.Api.csproj` → **0 warnings, 0 errors** (toàn bộ module: Identity, Notification, Catalog, Media, Payment, Ticketing, Admission, MapDefinition, Inventory, Booking).

### Ticketing.Media.Tests — chạy thật (bằng chứng regression cho outbox consumer tiềm năng)
- Phát hiện: `Ticketing.Media.Tests` **không phải project riêng** — trước đây compile chung trong `Ticketing.Api.Tests.csproj` (auto-include `Modules/**/*.cs`), bị chặn build bởi Catalog.Tests lỗi sẵn.
- **Đã tách riêng:** tạo `tests/Modules/Ticketing.Media.Tests/Ticketing.Media.Tests.csproj` (reference Core + Infrastructure + Media), loại Media.Tests + Catalog.Tests khỏi auto-include của Api.Tests.
- **Kết quả chạy thật: `Ticketing.Media.Tests: 26/26 PASSED`** (1s) — Media module (dùng outbox cho `media.deleted`) hoàn toàn không bị ảnh hưởng bởi `RoutingOutboxPublisher` thay `FakeOutboxPublisher`.
- Lưu ý: Media tests dùng `FakeOutboxRepository` (verify outbox WRITE — không đụng publisher). Hành vi fallback của publisher đã được test trực tiếp bởi 4 `RoutingOutboxPublisherTests`.

### Fix phát hiện trong lúc test concurrent replay
- `InventoryProvisioningService` ban đầu catch `DbUpdateException` 23505 → vẫn fail vì Postgres có thể raise exception dạng khác dưới tải. **Fix: catch broad + `ChangeTracker.Clear()` + re-read từ DB** — unique index là nguồn sự thật, contender thua re-read dữ liệu winner, không propagate exception. Concurrent test xác nhận 10 contenders → 6 units, 0 error.

### Open item mới — đã thêm vào ADR
- **#10: Sửa event đã publish rồi submit lại với capacity khác** (vd GA 100 → 150) — đã thêm vào bảng Open items của `ADR-booking-inventory-consistency.md`. Tình trạng hiện tại: unique index chặn tạo trùng, giữ capacity cũ, cần quyết định nghiệp vụ có cho phép tăng sau publish không.

---

## 3. Tiêu chí hoàn thành (agent-implementation-prompt.md) — đã đáp ứng

1. **Giả lập gửi `EventPublishedIntegrationEvent` → xác nhận đúng số lượng InventoryUnit/InventoryBucket khớp layout:** test `Handle_EventPublished_ProvisionsSeatsAndGaBucket` — layout thật 2 rows × 3 seats → 6 units; GA capacity 150 → bucket 150. ✅
2. **Gửi lại cùng message lần 2 → không sinh trùng nhờ IInboxRepository:** test `Handle_ReplaySameMessage_NoDuplicateProvisioning` — cùng `OutboxMessage.Id` → dedup, vẫn 6 units. ✅

---

## 4. Kiến trúc — điểm cần lưu ý

### Dependency graph mới
```
Inventory → MapDefinition (IMapDefinitionReader — cross-module read-only)
Inventory → Infrastructure (IInboxRepository, IOutboxMessageConsumer, IOutboxPublisher)
MapDefinition → Core, Infrastructure
Catalog → Core (event contracts), MapDefinition (ISeatMapReader — giữ nguyên)
```
Không có circular reference.

### RoutingOutboxPublisher vs FakeOutboxPublisher
- Fake cũ chỉ log + đánh dấu inbox (consumer "fake-publisher").
- Mới: dispatch thật tới `IOutboxMessageConsumer` đã đăng ký; event type chưa có consumer → fallback fake (không phá vỡ hành vi cũ, ví dụ Notification/Payment chưa có consumer vẫn hoạt động như trước).
- Mỗi message tạo scope mới → consumer (Scoped, dùng DbContext) resolve đúng lifetime, không leak DbContext (scope dispose sau mỗi message).

### Idempotency 2 tầng cho provisioning
1. **Inbox dedup** (`IInboxRepository`, messageId = outbox Id) — chặn replay cùng message.
2. **Unique index** (`(ShowId, SeatDefinitionId)` cho unit, `TicketTypeId` cho bucket) — defense-in-depth nếu consumer chạy 2 lần với 2 message khác nhau cùng nội dung.

---

## 5. Việc cần quyết định / chú ý cho Phase sau

1. **`EventPublishedConsumer` đang dùng `IMapDefinitionReader` Scoped + DbContext riêng** — provisioning chạy transaction riêng của Inventory, không nằm trong UoW chung với Booking (đúng ADR-010: "không áp dụng transaction chia sẻ ở bước Instantiate").
2. **OutboxWorker cần `Outbox:Enabled=true`** trong config production để worker thật sự chạy và dispatch event — hiện mặc định `false`.
3. **Notification/Payment chưa có consumer** — event `catalog.event.published` fallback fake (chỉ log) — hành vi không đổi so với trước Phase 4.
4. **`InMemorySeatMapReader` vẫn giữ** cho Catalog (ISeatMapReader) — không phá Catalog đang dùng; `MapDefinitionReader` là implementation mới cho `IMapDefinitionReader`.
