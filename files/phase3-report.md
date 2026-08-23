# Báo cáo Phase 3 — ICrossModuleUnitOfWork + CreateHoldHandler

**Ngày:** 2026-08-23 (cập nhật lần 2 — bổ sung Idempotency ADR-008 + test mới)
**Trạng thái:** ✅ HOÀN THÀNH — tests 21/21 GREEN (Postgres thật, transaction xuyên module)

---

## 1. Việc đã làm

### ICatalogTicketTypeReader
- Chữ ký bạn duyệt ban đầu đặt namespace `Ticketing.Booking.Application.Contracts` → **phát hiện circular reference**: Catalog phải implement interface mà Booking định nghĩa, trong khi Booking reference Catalog → không thể.
- **Giải pháp:** đặt interface + DTO vào **`Ticketing.Core/Contracts/`** (`ICatalogTicketTypeReader`, `TicketTypeValidationDto`) — cả Catalog (implement) và Booking (consume) cùng tham chiếu Core, tránh vòng tròn.
- **Cải tiến so với chữ ký duyệt:** thêm `GetByShowAsync(Guid showId)` + `IsActive` derived từ `Status == OnSale`.
- Implementation: `Ticketing.Catalog/Infrastructure/Services/CatalogTicketTypeReader.cs` — đọc từ CatalogDbContext (AsNoTracking), đăng ký trong `AddCatalogModule`.
- ✅ **Bạn đã duyệt** — đã cập nhật `implementation-spec-inventory-booking.md` mục 5 theo namespace thật.

### ICrossModuleUnitOfWork (ADR-006)
- `Ticketing.Infrastructure/Persistence/CrossModuleUnitOfWork.cs`:
  - `BeginAsync()` — mở 1 `NpgsqlConnection` + transaction, trả `dbNow` (SELECT NOW())
  - `Enlist(DbContext)` — `SetDbConnection` + `UseTransaction` → cả 2 DbContext dùng chung connection + transaction
  - `CommitAsync()` / `RollbackAsync()`, `IAsyncDisposable`
- Đăng ký Scoped trong `AddInfrastructure()`; thêm `Microsoft.EntityFrameworkCore.Relational` package vào Infrastructure csproj.

### CreateHoldHandler (Booking.Application.Commands)
- `BookingErrorCode` enum (spec mục 6 + bổ sung `TicketTypeNotFound`/`TicketTypeNotActive`)
- `CreateHoldRequest`/`SeatHoldRequest`/`GaHoldRequest`/`CreateHoldResult` (thêm `RequestFingerprint` + `IdempotentReplay` flag)
- `CreateHoldHandler` luồng đầy đủ:

```
1. Validate duplicate seat → DuplicateSeatInRequest
2. Gộp GA trùng BucketId (ADR-003)
3. Map ghế/bucket → TicketTypeId (Inventory) + validate min/max order + IsActive (Catalog reader)
4. uow.BeginAsync + enlist cả 2 DbContext (ADR-006)
5. IDEMPOTENCY CHECK (ADR-008) — xem mục 2
6. TryHoldSeatsAsync (all-or-nothing) + TryHoldGaCapacityAsync
7. Ghi Hold + HoldItems
8. Complete idempotency record (cùng transaction) → Commit
   Bất kỳ fail → rollback toàn bộ (all-or-nothing xuyên module)
```

### DI
- `BookingModuleExtensions` — đăng ký BookingDbContext (Postgres/InMemory) + CreateHoldHandler
- Booking csproj thêm reference Inventory (dùng `IInventoryReservationService` + `InventoryDbContext`)

---

## 2. Idempotency (ADR-008) — bổ sung theo yêu cầu review

### Luồng chi tiết (trong cùng transaction của UoW)
1. **Serialize bằng `pg_try_advisory_xact_lock`** (hash `scope:actorId:keyHash`) — **non-blocking**: 2 request cùng key chạy đồng thời → chỉ 1 thắng lock; request kia nhận `false` NGAY → trả `ConcurrentModification` (retryable), không chờ, không timeout.
2. **Đọc record** (không cần FOR UPDATE — đã giữ advisory lock, không ai khác ghi key này):
   - Tồn tại + fingerprint **khác** → `IdempotencyKeyReused`
   - Tồn tại + `Completed` + có `ResourceId` → **idempotent replay**: trả thẳng HoldId cũ, KHÔNG tạo Hold mới
   - Tồn tại + `Processing` → `ConcurrentModification` (retryable)
3. **Chưa tồn tại** → insert record `Processing` (expires 24h) trước khi gọi Inventory.
4. **Complete record** (`Completed` + `ResourceId` = HoldId + `ResponseStatus`=201) cùng transaction với bước ghi Hold → cùng commit. Transaction này chỉ commit dạng `Completed` (hoặc rollback toàn bộ, kéo theo xoá record Processing) → không bao giờ có row `Processing` mồ côi.

### Vì sao không dùng `INSERT ... ON CONFLICT DO NOTHING`
- Thử nghiệm thực tế: 10 request cùng key → `ON CONFLICT` chờ transaction thắng commit trên unique index → **30s timeout** (Npgsql CommandTimeout mặc định) dưới tải full suite.
- Chuyển sang advisory lock: loser nhận lỗi retryable **ngay lập tức** — đúng hành vi ADR-008, không blocking.

### Rủi ro đã loại bỏ
- **Client retry sau network timeout:** request 2 cùng key + cùng fingerprint → trả thẳng HoldId cũ (replay), không giữ ghế 2 lần, không tạo 2 Hold.
- **Retry với request khác:** fingerprint khác → reject `IdempotencyKeyReused`.

---

## 3. Kết quả test — 21/21 Passed (Postgres thật)

| Test | Mô tả | Kết quả |
|---|---|---|
| `CreateHold_SeatsAndGa_Succeeds` | Giữ 2 ghế + 3 GA → Hold + Items persisted, inventory Held đúng | ✅ |
| `CreateHold_DuplicateSeat_Rejected` | Trùng ghế trong request → reject | ✅ |
| `CreateHold_GaQuantityOutOfRange_Rejected` | GA qty=1 < MinPerOrder=2 → reject, không giữ capacity | ✅ |
| `CreateHold_GaQuantityAboveMaxPerOrder_Rejected` | **MỚI** GA qty=6 > MaxPerOrder=5 → reject, không giữ capacity | ✅ |
| `CreateHold_ConcurrentSameSeat_OnlyOneSucceeds` | 20 contenders cùng 1 ghế → đúng 1 thành công | ✅ |
| `CreateHold_SeatUnavailable_NoPartialHold` | 1 ghế bị block → giữ cả 2 fail, không partial | ✅ |
| `CreateHold_SameIdempotencyKey_SecondRequestReplaysSameHold` | **MỚI** Request 2 trả đúng HoldId request 1, chỉ 1 Hold | ✅ |
| `CreateHold_SameIdempotencyKeyDifferentFingerprint_Rejected` | **MỚI** Cùng key khác fingerprint → `IdempotencyKeyReused` | ✅ |
| `CreateHold_ConcurrentSameIdempotencyKey_OnlyOneHoldCreated` | **MỚI** 10 contenders cùng key → đúng 1 Hold, mọi success cùng HoldId | ✅ |
| 6 Inventory concurrency tests (Phase 2) | 100/500/1000 seat, GA over-demand, all-or-nothing, release | ✅ vẫn pass |
| 5 DbConstraintViolationTests (Phase 1) | Constraint DB | ✅ vẫn pass |

**Lưu ý kiến trúc:** CreateHoldHandler dùng **cùng InventoryDbContext instance** cho cả service lẫn handler (mirror DI Scoped) — đảm bảo service chạy trên context đã enlist vào transaction chung (ADR-006). Test phát hiện bug này: dùng context riêng → service không nằm trong transaction → phải sửa test dùng shared context.

**Test infra:** tắt xUnit parallelization (tránh vượt max_connections=100); schema test dùng **migrations thật** của cả 2 module (EnsureCreated chỉ tạo cho 1 context); DDL dùng unpooled connection; DB test tách riêng (`ticketing_inv_test` cho Inventory, `ticketing_test` cho Booking+Inventory transaction).

---

## 4. Trả lời 3 câu hỏi từ review

| # | Câu hỏi | Quyết định / Trạng thái |
|---|---|---|
| 1 | Namespace `ICatalogTicketTypeReader` ở Core | ✅ **Duyệt.** Đã cập nhật `implementation-spec-inventory-booking.md` mục 5 theo namespace `Ticketing.Core.Contracts`. |
| 2 | Chuyển sang Phase 4 | ⏸️ **Chưa duyệt** — chờ chốt 2 điều kiện chặn (xem mục 5) |
| 3 | Commit Phase 3 (không push) | ⏳ Chờ bạn duyệt (đã bổ sung idempotency — phần bắt buộc của scope) |

---

## 5. Phase 0 questions B.1 + B.2 — ĐÃ VERIFY từ code thật (điều kiện chặn Phase 4)

### B.1 — Xung đột Venue giữa Catalog và MapDefinition ✅
- **Đã đọc entity thật:** `Catalog/Domain/Entities/Venue.cs` — `Id, Name, Province, District, Ward, AddressDetail, CreatedAt, UpdatedAt` — khớp 100% phase0-reconciliation-report mục 13.
- **Kết luận đã chốt:** MapDefinition **không tạo Venue riêng** — `Section` tham chiếu `CatalogVenueId` (Guid, không FK xuyên module, giống `InventoryUnit.SeatDefinitionId` → MapDefinition). Ảnh sơ đồ tổng thể: MapDefinition tạo **bảng phụ** lưu theo `CatalogVenueId` (không sửa Catalog).
- → **Không còn gì chặn.**

### B.2 — Nguồn messageId cho Inbox dedup ✅
- **Đã verify từ code thật:** `Infrastructure/Outbox/OutboxRepository.cs` line 245: `message.Id.ToString("n")` dùng làm messageId cho `IInboxRepository.IsProcessedAsync` / `MarkProcessedAsync` (consumer `"fake-publisher"`).
- **messageId = `OutboxMessage.Id`** (PK bảng outbox_messages, sinh mới mỗi lần WriteAsync) — **KHÔNG phải** `EventPublishedIntegrationEvent.EventId`.
- **Hệ quả:** consumer nhận `OutboxMessage` (`Id`, `EventType`, `PayloadJson`); dedup an toàn vì mỗi outbox message có Id duy nhất; replay cùng 1 message (cùng Id) bị chặn; không lo "2 event cùng EventId".
- → **Không còn gì chặn.**

**→ Cả 2 điều kiện chặn Phase 4 đã thoả. Sẵn sàng nhận approval sang Phase 4 (MapDefinition Instantiate consumer).**

---

## 6. Việc cần quyết định trước khi sang Phase 4

1. **Commit Phase 3** (local, không push) — đã bổ sung idempotency, là phần bắt buộc scope.
2. **Approval sang Phase 4** — MapDefinition schema + Instantiate consumer (ShowPublished → Provision inventory).
