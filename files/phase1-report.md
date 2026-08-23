# Báo cáo Phase 1 — Schema & Entity thuần

**Ngày:** 2026-08-23
**Trạng thái:** ✅ Hoàn thành — migration áp dụng sạch, constraint test 5/5 pass

---

## 1. Việc đã làm

### Ticketing.Inventory
- `Domain/Enums/InventoryUnitStatus.cs` — enum Available/Held/Sold/Blocked
- `Domain/InventoryUnit.cs` — ghế cụ thể cho 1 show (ShowId, TicketTypeId, SeatDefinitionId, RowLabel/SeatNumber denormalized, Status, ActiveHoldId, HoldExpiresAt, SoldAt, Version concurrency token)
- `Domain/InventoryBucket.cs` — sức chứa GA (SellableCapacity bất biến, SoldQuantity, HeldQuantity, computed Available)
- `Infrastructure/Persistence/InventoryDbContext.cs` — bảng `inventory_units` + `inventory_buckets`, CHECK `chk_bucket_capacity`, unique `(ShowId, SeatDefinitionId)`, partial index `HoldExpiresAt WHERE Status='Held'`
- `Infrastructure/Persistence/InventoryDbContextFactory.cs` — design-time factory (env `INVENTORY_DB`)
- `Infrastructure/Persistence/Migrations/20260823120909_InitialInventorySchema.cs`

### Ticketing.Booking
- `Domain/` — `Hold`, `HoldItem`, `Order`, `OrderItem`, `IdempotencyRecord` + enums `HoldStatus`, `OrderStatus`, `IdempotencyStatus`
- `Infrastructure/Persistence/BookingDbContext.cs` — bảng `holds`, `hold_items`, `orders`, `order_items`, `booking_idempotency_records`; CHECK `chk_hold_item_target` (đúng 1 trong 2: InventoryUnitId XOR BucketId); unique filtered `(HoldId, BucketId) WHERE BucketId IS NOT NULL`; unique `orders.HoldId`
- `Infrastructure/Persistence/BookingDbContextFactory.cs`
- `Infrastructure/Persistence/Migrations/20260823121358_InitialBookingSchema.cs`

### Ticketing.MapDefinition
- `Domain/` — `Section`, `Row`, `SeatDefinition`, `VenueMapImage`, enum `SectionType`
  - `Section.CatalogVenueId` — **không tạo Venue riêng** (theo quyết định Phase 0)
  - `VenueMapImage` — bảng phụ lưu ảnh sơ đồ theo `CatalogVenueId` (quyết định Phase 0)
- `Infrastructure/Persistence/MapDefinitionDbContext.cs` — bảng `map_sections`, `map_rows`, `map_seat_definitions`, `map_venue_images`; CHECK `chk_section_type_capacity` (Ga ↔ GaCapacity, Seated ↔ không GaCapacity)
- `Infrastructure/Persistence/MapDefinitionDbContextFactory.cs`
- `Infrastructure/Persistence/Migrations/20260823121408_InitialMapDefinitionSchema.cs`

### csproj + tests
- Thêm EF Core packages (`Npgsql.EntityFrameworkCore.PostgreSQL`, `InMemory`, `Design`) vào 3 module csproj
- Test project mới: `production/tests/Ticketing.InventoryBooking.Tests/` (tách riêng để không bị ảnh hưởng bởi Catalog.Tests đang lỗi có sẵn — xem mục 4)
- `DbConstraintViolationTests.cs` — 5 test insert cố tình vi phạm constraint

---

## 2. Kết quả test

Migration áp dụng thành công vào **DB dev** (`ticketing_dev` — database dev, không phải DB thật):

| Bảng | Trạng thái |
|---|---|
| `inventory_units`, `inventory_buckets` | ✅ applied |
| `holds`, `hold_items`, `orders`, `order_items`, `booking_idempotency_records` | ✅ applied |
| `map_sections`, `map_rows`, `map_seat_definitions`, `map_venue_images` | ✅ applied |

Constraint violation tests — **5/5 Passed** (chạy 1 lần, 282 ms):

| Test | Constraint | Kết quả |
|---|---|---|
| `BucketCapacity_ExceedingCapacity_IsRejected` | `chk_bucket_capacity` (held+sold ≤ capacity) | ✅ Postgres từ chối |
| `HoldItem_BothTargetsOrNeither_IsRejected` | `chk_hold_item_target` (cả 2 null → reject) | ✅ Postgres từ chối |
| `HoldItem_DuplicateBucketInSameHold_IsRejected` | unique index `IX_hold_items_HoldId_BucketId` | ✅ Postgres từ chối |
| `MapSection_GaWithoutCapacity_IsRejected` | `chk_section_type_capacity` (Ga cần GaCapacity) | ✅ Postgres từ chối |
| `InventoryUnit_DuplicateSeatPerShow_IsRejected` | unique `IX_inventory_units_ShowId_SeatDefinitionId` | ✅ Postgres từ chối |

---

## 3. [GIẢ ĐỊNH] đã xác nhận / sửa

- ✅ **PascalCase cột DB** (đã chốt Phase 0) — migration dùng `Id`, `ShowId`... đúng convention Catalog
- ✅ **`MinPerOrder`/`MaxPerOrder`** — không liên quan Phase 1 nhưng đã ghi nhận
- ✅ **CatalogVenueId + VenueMapImage** — MapDefinition không tạo Venue riêng
- ✅ **ActorId kiểu Guid** trong Hold/Order
- ⚠️ **Môi trường build**: MSBuild multi-node crash im lặng trong sandbox → phải dùng `-m:1 -nodeReuse:false`; testhost cần `danger-full-access` (Win32Exception 5 khi OpenProcess parent). **Không phải lỗi code** — bạn build được bằng terminal thường (đã xác nhận `dotnet run` chạy thành công, "EF migrations applied").

---

## 4. Việc cần người phụ trách quyết định trước khi sang Phase 2

1. **Test project tách riêng**: Tôi tạo `Ticketing.InventoryBooking.Tests` mới vì `Ticketing.Api.Tests` (cũ) **đang lỗi build có sẵn** — `Modules/Ticketing.Catalog.Tests/` dùng signature cũ của `TicketType.Create`, `Event.Create`, `Show.AddTicketType` (thiếu tham số `description`, `bannerMobileMediaId`, `saleEndAt`...). Đây là lỗi tồn tại trước, không phải do tôi gây ra (file không bị sửa).
   → **Quyết định**: (a) giữ test project riêng cho Inventory/Booking/MapDefinition (đề xuất), hoặc (b) sửa Catalog.Tests cũ (đụng module đã hoàn thiện — cần phê duyệt riêng).

2. **Xác nhận Phase 2**: implement `IInventoryReservationService` (TryHoldSeatsAsync, TryHoldGaCapacityAsync, MarkSoldAsync, ReleaseExpiredBatchAsync) + test concurrency bắt buộc (100–1000 request đồng thời). Cần xác nhận trước khi tiếp tục.
