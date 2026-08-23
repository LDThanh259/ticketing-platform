# Báo cáo Phase 2 — IInventoryReservationService + Concurrency Tests

**Ngày:** 2026-08-23
**Trạng thái:** ✅ Hoàn thành — concurrency tests 12/12 pass (trên Postgres thật)

---

## 1. Việc đã làm

### Ticketing.Inventory — Application layer
- `Application/IInventoryReservationService.cs` — interface (theo spec mục 4.1):
  - `TryHoldSeatsAsync(Guid showId, IReadOnlyCollection<Guid> inventoryUnitIds, Guid holdId, DateTime expiresAt, DateTime dbNow, CancellationToken)`
  - `TryHoldGaCapacityAsync(Guid showId, Guid bucketId, int quantity, Guid holdId, DateTime expiresAt, DateTime dbNow, CancellationToken)`
  - `MarkSoldAsync(Guid holdId, DateTime dbNow, CancellationToken)`
  - `ReleaseExpiredBatchAsync(int batchSize, DateTime dbNow, CancellationToken)`
- `Application/InventoryReservationResults.cs` — `ReserveSeatsResult`, `ReserveGaResult`
- `Application/InventoryReservationService.cs` — implementation EF Core:
  - **Reserved seat — all-or-nothing trong MỘT statement**: conditional UPDATE với `NOT EXISTS` kiểm tra "không có ghế nào không đủ điều kiện" → nếu 1 ghế bị giữ/sold, **0 rows affected, không giữ ghế nào** (chống partial hold). Chỉ giữ ghế `Available` hoặc `Held`-hết-hạn.
  - **GA — capacity trong WHERE**: `held + sold + qty <= capacity`; CHECK constraint `chk_bucket_capacity` backstop ở DB.
  - `MarkSoldAsync` — chuyển ghế Held → Sold.
  - `ReleaseExpiredBatchAsync` — giải phóng hold hết hạn theo batch (chỉ ghế `Held` có `HoldExpiresAt <= dbNow`).
  - Mỗi thao tác ghi gọi `IAvailabilityNotifier.NotifyAsync` (Phase 5 sẽ thay real implementation).

### Ticketing.Inventory — Realtime contract (chuẩn bị Phase 5)
- `Realtime/AvailabilityChangedPayload.cs` — record payload theo `sse-inventory-realtime-spec.md` mục 2.
- `Application/IAvailabilityNotifier.cs` + `NullAvailabilityNotifier` (no-op mặc định) — đăng ký Scoped.

### DI registration
- `InventoryModuleExtensions.cs` — đăng ký `InventoryDbContext` (Postgres có connection string, InMemory fallback — theo pattern Catalog), `IInventoryReservationService`, `IAvailabilityNotifier`.

---

## 2. Kết quả test — 12/12 Passed (Postgres thật, `ticketing_test` tự tạo)

| Test | Mô tả | Kết quả |
|---|---|---|
| `ReservedSeat_NContenders_ExactlyOneHoldSucceeds` (100/500/1000) | N request đồng thời tranh 1 ghế | ✅ đúng 1 thành công, DB xác nhận đúng 1 Held |
| `GaDemandExceedsCapacity_TotalHeldNeverExceedsCapacity` (200/300) | Demand vượt capacity 100 | ✅ số thành công ≤ capacity, DB không overbook |
| `MultiSeatSelection_OneSeatUnavailable_NoSeatsHeld` | 3 ghế, 1 đã bị giữ → giữ cả 3 | ✅ fail sạch, 2 ghế còn lại Available (all-or-nothing) |
| `ReleaseExpired_ReturnsSeatToAvailable` | Hold hết hạn → release | ✅ ghế về Available |
| `DbConstraintViolationTests` (5 tests, Phase 1) | Constraint DB | ✅ vẫn pass |

**Lưu ý kỹ thuật:** test dùng DB riêng `ticketing_test` (tự tạo nếu chưa có) — **không đụng DB dev/thật**. Pool giới hạn `Maximum Pool Size=50` (tránh "too many clients" với max_connections=100).

---

## 3. [GIẢ ĐỊNH] đã xác nhận / phát hiện

- ✅ Pattern spike `booking-concurrency` được dịch đúng sang EF Core (conditional UPDATE, all-or-nothing).
- ⚠️ **Phát hiện bug trong bản thân tôi viết ban đầu**: `ExecuteUpdateAsync` thuần có thể **partial hold** (cập nhật 2/3 ghế khi 1 ghế không đủ điều kiện) — đã sửa bằng raw SQL conditional UPDATE với `NOT EXISTS`, test `MultiSeatSelection` bắt đúng bug này.
- ✅ `IAvailabilityNotifier` được định nghĩa trước (contract Phase 5) nhưng dùng no-op — Phase 2 không phụ thuộc Phase 5.
- ⚠️ `ticketing_test` DB không tồn tại sẵn → fixture tự tạo qua connection master.

---

## 4. Việc cần quyết định trước khi sang Phase 3

1. **Xác nhận Phase 3**: `ICrossModuleUnitOfWork` + `CreateHoldHandler` (Booking). Theo prompt, trước khi code `CreateHoldHandler` phải **đề xuất chữ ký `ICatalogTicketTypeReader`** cho đội Catalog xem trước (mục 5 & 8 spec — interface chưa tồn tại, cần thống nhất). Kế hoạch:
   - Bước A: thiết kế `ICrossModuleUnitOfWork` (transaction Postgres dùng chung Inventory + Booking)
   - Bước B: **dừng lại, trình chữ ký `ICatalogTicketTypeReader`** để bạn chốt
   - Bước C: `CreateHoldHandler` + tests

2. Commit Phase 2 (không push) như Phase 1?
