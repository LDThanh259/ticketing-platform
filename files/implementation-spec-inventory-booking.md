# Implementation Spec — Ticketing.Inventory & Ticketing.Booking

**Ngày:** 2026-08-23 (bản hợp nhất cuối cùng)
**Dựa trên:** `ADR-booking-inventory-consistency.md` (ADR-001 → ADR-011)
**Tài liệu liên quan:** `mapdefinition-design-spec.md` (nguồn dữ liệu seat), `sse-inventory-realtime-spec.md` (publisher realtime)
**Mục đích:** Đủ chi tiết để một coding agent triển khai trực tiếp.

> ⚠️ **Cách đọc:** Nhãn **[GIẢ ĐỊNH]** = suy luận chưa xác nhận với code thật, phải đối chiếu trước khi generate code chính thức (xem checklist mục 8).

---

## 0. File cần xem trước khi bắt đầu code (bắt buộc, không đổi so với bản trước)

| # | File/thư mục | Lý do |
|---|---|---|
| 1 | `Ticketing.Catalog/**` | Mẫu layer/namespace/naming convention |
| 2 | `Ticketing.Catalog/*DbContext.cs` + `Migrations/` | Convention cột DB, Fluent API |
| 3 | `Ticketing.Infrastructure/Outbox/**` (+ Inbox nếu có) | Chữ ký `IOutboxWriter`/`IInboxStore` thật |
| 4 | `Ticketing.Core/Errors/**` | Business error code enum, map ProblemDetails |
| 5 | `Ticketing.Api/Program.cs` | Cách module đăng ký, policy áp dụng, CORS |
| 6 | `Ticketing.Catalog` — xác nhận đã phát outbox event khi submit event chưa | Điều kiện tiên quyết ADR-010 |
| 7 | nginx config thật | Cần sửa cho route SSE (ADR-011) |

---

## 1. Cấu trúc thư mục

**[GIẢ ĐỊNH]** folder-based layering trong cùng 1 project (giống Catalog), namespace root `Ticketing.Inventory.*`, `Ticketing.Booking.*`.

```
Ticketing.Inventory/
├── Domain/
│   ├── InventoryUnit.cs
│   ├── InventoryBucket.cs
│   └── Enums/InventoryUnitStatus.cs
├── Application/
│   ├── IInventoryReservationService.cs
│   ├── InventoryReservationService.cs
│   ├── IInventoryProvisioningService.cs      -- MỚI: sinh inventory từ MapDefinition
│   ├── InventoryProvisioningService.cs
│   ├── ShowPublishedConsumer.cs               -- MỚI: inbox consumer (ADR-010)
│   └── Dtos/ ...
├── Realtime/                                  -- MỚI (ADR-011)
│   ├── IAvailabilityNotifier.cs
│   ├── AvailabilityNotifier.cs
│   ├── IAvailabilityBroadcaster.cs
│   ├── AvailabilityBroadcaster.cs
│   └── InventoryNotifyListener.cs
├── Infrastructure/
│   ├── InventoryDbContext.cs
│   ├── Configurations/
│   └── Migrations/
├── InventoryModuleExtensions.cs                -- đăng ký DI + MapInventorySseEndpoints()
└── Ticketing.Inventory.csproj

Ticketing.Booking/   (không đổi cấu trúc so với bản trước — xem mục 5 để biết thay đổi nội dung handler)
├── Domain/  Application/  Infrastructure/  Api/
└── Ticketing.Booking.csproj
```

---

## 2. Domain entities

### 2.1 `Ticketing.Inventory` — khôi phục `InventoryUnit`, thêm tham chiếu MapDefinition

```csharp
namespace Ticketing.Inventory.Domain;

public class InventoryUnit
{
    public Guid Id { get; set; }
    public Guid ShowId { get; set; }
    public Guid TicketTypeId { get; set; }
    public Guid SeatDefinitionId { get; set; }   // FK logic sang Ticketing.MapDefinition — KHÔNG join DB trực tiếp
                                                   // (module boundary), chỉ giữ Id; muốn hiển thị RowLabel/SeatNumber
                                                   // phải denormalize 2 field dưới tại thời điểm Provision (xem 2.1.1)
    public string RowLabel { get; set; } = default!;   // denormalized từ SeatDefinition lúc Provision — bất biến sau đó
    public string SeatNumber { get; set; } = default!; // denormalized, lý do: tránh mọi query hiển thị phải gọi chéo module
    public InventoryUnitStatus Status { get; set; }
    public Guid? ActiveHoldId { get; set; }
    public DateTime? HoldExpiresAt { get; set; }
    public DateTime? SoldAt { get; set; }
    public long Version { get; set; }
}

public enum InventoryUnitStatus { Available, Held, Sold, Blocked }

public class InventoryBucket
{
    public Guid Id { get; set; }
    public Guid ShowId { get; set; }
    public Guid TicketTypeId { get; set; }
    public int SellableCapacity { get; set; }
    public int SoldQuantity { get; set; }
    public int HeldQuantity { get; set; }
    public int Available => SellableCapacity - SoldQuantity - HeldQuantity;
}
```

> **2.1.1 — Quyết định denormalize:** `RowLabel`/`SeatNumber` được copy sang `InventoryUnit` ngay lúc Provision (không chỉ giữ `SeatDefinitionId`) để tránh mọi API đọc trạng thái ghế (kể cả SSE payload, snapshot REST) phải gọi chéo sang MapDefinition mỗi lần hiển thị. Đánh đổi: nếu Organizer đổi tên `SeatNumber` sau khi show đã publish, tên hiển thị cho show đó **không tự cập nhật** (đúng tinh thần "snapshot đóng băng" đã chốt ở ADR-010).

### 2.2 `Ticketing.Booking` — không đổi so với bản trước

```csharp
namespace Ticketing.Booking.Domain;

public class Hold
{
    public Guid Id { get; set; }
    public Guid ShowId { get; set; }
    public string ActorId { get; set; } = default!;   // ⚠️ [GIẢ ĐỊNH] kiểu string — xác nhận với Identity (Guid hay string UserId)
    public HoldStatus Status { get; set; }
    public DateTime ExpiresAt { get; set; }
    public string? IdempotencyKey { get; set; }
    public DateTime CreatedAt { get; set; }
    public ICollection<HoldItem> Items { get; set; } = new List<HoldItem>();
}
public enum HoldStatus { Active, Converted, Expired, Cancelled }

public class HoldItem
{
    public Guid Id { get; set; }
    public Guid HoldId { get; set; }
    public Guid? InventoryUnitId { get; set; }
    public Guid? BucketId { get; set; }
    public int Quantity { get; set; }
}

public class Order
{
    public Guid Id { get; set; }
    public Guid HoldId { get; set; }
    public string ActorId { get; set; } = default!;
    public OrderStatus Status { get; set; }
    public long AmountMinor { get; set; }
    public string Currency { get; set; } = "VND";
    public DateTime ExpiresAt { get; set; }
    public DateTime? PaidAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public ICollection<OrderItem> Items { get; set; } = new List<OrderItem>();
}
public enum OrderStatus { PendingPayment, Paid, Expired, Cancelled, LateSuccessRefundPending }

public class OrderItem
{
    public Guid Id { get; set; }
    public Guid OrderId { get; set; }
    public Guid TicketTypeId { get; set; }
    public long UnitPriceMinor { get; set; }
    public int Quantity { get; set; }
}

public class IdempotencyRecord
{
    public Guid Id { get; set; }
    public string Scope { get; set; } = default!;
    public string ActorId { get; set; } = default!;
    public string KeyHash { get; set; } = default!;
    public string RequestFingerprint { get; set; } = default!;
    public IdempotencyStatus Status { get; set; }
    public Guid? ResourceId { get; set; }
    public int? ResponseStatus { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
}
public enum IdempotencyStatus { Processing, Completed, FailedRetryable }
```

---

## 3. Migration SQL (bổ sung cột denormalize so với bản trước)

```sql
-- === Ticketing.Inventory ===

CREATE TABLE inventory_units (
    id UUID PRIMARY KEY,
    show_id UUID NOT NULL,
    ticket_type_id UUID NOT NULL,
    seat_definition_id UUID NOT NULL,      -- tham chiếu logic sang MapDefinition, KHÔNG có FK constraint xuyên module
    row_label TEXT NOT NULL,               -- denormalized
    seat_number TEXT NOT NULL,             -- denormalized
    status TEXT NOT NULL,
    active_hold_id UUID NULL,
    hold_expires_at TIMESTAMPTZ NULL,
    sold_at TIMESTAMPTZ NULL,
    version BIGINT NOT NULL DEFAULT 0
);
CREATE INDEX ix_inventory_units_show_status ON inventory_units (show_id, status);
CREATE INDEX ix_inventory_units_hold_expiry ON inventory_units (hold_expires_at) WHERE status = 'Held';
CREATE UNIQUE INDEX uq_inventory_units_show_seat ON inventory_units (show_id, seat_definition_id);

CREATE TABLE inventory_buckets (
    id UUID PRIMARY KEY,
    show_id UUID NOT NULL,
    ticket_type_id UUID NOT NULL UNIQUE,
    sellable_capacity INT NOT NULL,
    sold_quantity INT NOT NULL DEFAULT 0,
    held_quantity INT NOT NULL DEFAULT 0,
    CONSTRAINT chk_bucket_capacity CHECK (held_quantity + sold_quantity <= sellable_capacity)
);

CREATE TABLE inventory_inbox (          -- MỚI — dedup cho ShowPublishedConsumer (ADR-010)
    event_id UUID PRIMARY KEY,
    processed_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
-- ⚠️ [GIẢ ĐỊNH] chỉ tạo bảng này nếu Ticketing.Infrastructure KHÔNG có sẵn Inbox dùng chung — kiểm tra trước (mục 0.3)

-- === Ticketing.Booking === (không đổi so với bản trước)

CREATE TABLE holds (
    id UUID PRIMARY KEY, show_id UUID NOT NULL, actor_id TEXT NOT NULL,
    status TEXT NOT NULL, expires_at TIMESTAMPTZ NOT NULL,
    idempotency_key TEXT NULL, created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE INDEX ix_holds_expiry ON holds (expires_at) WHERE status = 'Active';

CREATE TABLE hold_items (
    id UUID PRIMARY KEY, hold_id UUID NOT NULL REFERENCES holds(id),
    inventory_unit_id UUID NULL, bucket_id UUID NULL, quantity INT NOT NULL,
    CONSTRAINT chk_hold_item_target CHECK (
        (inventory_unit_id IS NOT NULL AND bucket_id IS NULL) OR
        (inventory_unit_id IS NULL AND bucket_id IS NOT NULL)
    )
);
CREATE UNIQUE INDEX uq_hold_bucket ON hold_items (hold_id, bucket_id) WHERE bucket_id IS NOT NULL;
-- ⚠️ MỚI so với bản trước: unique index này CHẶN việc tạo 2 dòng cùng bucket trong 1 hold ở tầng DB,
-- backstop cho rule "tự gộp GaItem trùng BucketId" (ADR-003) — nếu Application layer có bug quên gộp,
-- DB sẽ chặn thay vì âm thầm tạo 2 dòng.

CREATE TABLE orders (
    id UUID PRIMARY KEY, hold_id UUID NOT NULL UNIQUE REFERENCES holds(id),
    actor_id TEXT NOT NULL, status TEXT NOT NULL, amount_minor BIGINT NOT NULL,
    currency TEXT NOT NULL DEFAULT 'VND', expires_at TIMESTAMPTZ NOT NULL,
    paid_at TIMESTAMPTZ NULL, created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE TABLE order_items (
    id UUID PRIMARY KEY, order_id UUID NOT NULL REFERENCES orders(id),
    ticket_type_id UUID NOT NULL, unit_price_minor BIGINT NOT NULL, quantity INT NOT NULL
);

CREATE TABLE booking_idempotency_records (
    id UUID PRIMARY KEY, scope TEXT NOT NULL, actor_id TEXT NOT NULL,
    key_hash TEXT NOT NULL, request_fingerprint TEXT NOT NULL, status TEXT NOT NULL,
    resource_id UUID NULL, response_status INT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(), expires_at TIMESTAMPTZ NOT NULL,
    CONSTRAINT uq_idempotency UNIQUE (scope, actor_id, key_hash)
);
```

> ⚠️ **[GIẢ ĐỊNH không đổi]** snake_case cột, `actor_id TEXT` — vẫn cần đối chiếu convention thật và kiểu `UserId` từ Identity (xem checklist mục 8).

---

## 4. Interface & contract

### 4.1 `IInventoryReservationService` — bổ sung lời gọi `IAvailabilityNotifier`

```csharp
namespace Ticketing.Inventory.Application;

public interface IInventoryReservationService
{
    Task<ReserveSeatsResult> TryHoldSeatsAsync(
        Guid showId, IReadOnlyCollection<Guid> inventoryUnitIds, Guid holdId,
        DateTime expiresAt, DateTime dbNow, CancellationToken ct);

    Task<ReserveGaResult> TryHoldGaCapacityAsync(
        Guid showId, Guid bucketId, int quantity, Guid holdId,
        DateTime expiresAt, DateTime dbNow, CancellationToken ct);

    Task MarkSoldAsync(Guid holdId, DateTime dbNow, CancellationToken ct);
    Task<int> ReleaseExpiredBatchAsync(int batchSize, DateTime dbNow, CancellationToken ct);
}
public record ReserveSeatsResult(bool Success, int RequestedCount, int ReservedCount);
public record ReserveGaResult(bool Success, int Available);
```

**Điểm bổ sung bắt buộc trong implementation thật (không đổi chữ ký interface, chỉ đổi phần thân):** sau mỗi thao tác ghi thành công (Hold/Release/Sell), gọi `IAvailabilityNotifier.NotifyAsync(...)` **trong cùng transaction, trước khi return** — đúng luồng đã mô tả tại `sse-inventory-realtime-spec.md` mục 3.

### 4.2 `IInventoryProvisioningService` — MỚI (ADR-010)

```csharp
namespace Ticketing.Inventory.Application;

public interface IInventoryProvisioningService
{
    // Ghi 1 lần lúc publish — KHÔNG dùng ICrossModuleUnitOfWork của luồng Hold (transaction độc lập)
    Task ProvisionSeatsAsync(Guid showId, Guid ticketTypeId, IReadOnlyList<SeatLayoutItem> seats, CancellationToken ct);
    Task ProvisionGaBucketAsync(Guid showId, Guid ticketTypeId, int capacity, CancellationToken ct);
}
```

`SeatLayoutItem` — xem `mapdefinition-design-spec.md` mục 5 (kiểu dùng chung, đến từ `IMapDefinitionReader`).

### 4.3 `ShowPublishedConsumer` — MỚI (ADR-010)

```csharp
namespace Ticketing.Inventory.Application;

public class ShowPublishedConsumer(
    IMapDefinitionReader mapReader,
    IInventoryProvisioningService provisioningService,
    IInboxStore inboxStore)   // ⚠️ [GIẢ ĐỊNH] dùng chung Ticketing.Infrastructure nếu có, xem mục 0
{
    public async Task HandleAsync(ShowPublishedEvent evt, string eventId, CancellationToken ct)
    {
        if (await inboxStore.IsProcessedAsync(eventId, ct)) return;

        foreach (var mapping in evt.TicketTypeSections)
        {
            var layout = await mapReader.GetSectionLayoutAsync(mapping.SectionId, ct);
            if (layout is null) continue;  // TODO: log warning, không nên xảy ra

            if (layout.Type == SectionType.Seated)
                await provisioningService.ProvisionSeatsAsync(evt.ShowId, mapping.TicketTypeId, layout.Seats, ct);
            else
                await provisioningService.ProvisionGaBucketAsync(evt.ShowId, mapping.TicketTypeId, layout.GaCapacity!.Value, ct);
        }
        await inboxStore.MarkProcessedAsync(eventId, ct);
    }
}
```

### 4.4 `ICrossModuleUnitOfWork` — không đổi so với bản trước

```csharp
namespace Ticketing.Infrastructure.Persistence;  // ⚠️ [GIẢ ĐỊNH] namespace

public interface ICrossModuleUnitOfWork
{
    Task<DateTime> BeginAsync(CancellationToken ct);
    void Enlist(DbContext context);
    Task CommitAsync(CancellationToken ct);
    Task RollbackAsync(CancellationToken ct);
}
```

---

## 5. `CreateHoldHandler` — cập nhật với validate dedupe + min/max order

```csharp
namespace Ticketing.Booking.Application.Commands;

public class CreateHoldHandler(
    ICrossModuleUnitOfWork uow,
    IInventoryReservationService inventory,
    ICatalogTicketTypeReader catalogReader,   // ⚠️ [GIẢ ĐỊNH] interface chưa tồn tại — xem mục 6
    BookingDbContext bookingDb,
    InventoryDbContext inventoryDb)
{
    public async Task<CreateHoldResult> HandleAsync(CreateHoldRequest request, string actorId, CancellationToken ct)
    {
        // 1. Validate trùng Seat -> reject
        var seatIds = request.Seats.Select(s => s.InventoryUnitId).ToList();
        if (seatIds.Distinct().Count() != seatIds.Count)
            return CreateHoldResult.Fail(BookingErrorCode.DuplicateSeatInRequest);

        // 2. Gộp trùng GaItem theo BucketId
        var mergedGaItems = request.GaItems
            .GroupBy(g => g.BucketId)
            .Select(g => new GaItem(g.Key, g.Sum(x => x.Quantity)))
            .ToList();

        // 3. Validate min/max order theo TicketType (đọc từ Catalog)
        foreach (var ga in mergedGaItems)
        {
            var ticketType = await catalogReader.GetByBucketIdAsync(ga.BucketId, ct); // ⚠️ cần map Bucket -> TicketType
            if (ga.Quantity < ticketType.MinOrder || ga.Quantity > ticketType.MaxOrder)
                return CreateHoldResult.Fail(BookingErrorCode.OrderQuantityOutOfRange);
        }

        // 4. Transaction chung Inventory + Booking (ADR-006)
        var dbNow = await uow.BeginAsync(ct);
        uow.Enlist(bookingDb);
        uow.Enlist(inventoryDb);

        var holdId = Guid.NewGuid();
        var expiresAt = dbNow.AddMinutes(15); // ⚠️ [GIẢ ĐỊNH] HoldTtl — đọc từ config, xem mục 6 Implementation Spec cũ

        if (seatIds.Count > 0)
        {
            var seatResult = await inventory.TryHoldSeatsAsync(request.ShowId, seatIds, holdId, expiresAt, dbNow, ct);
            if (!seatResult.Success) { await uow.RollbackAsync(ct); return CreateHoldResult.Fail(BookingErrorCode.InventoryUnavailable); }
        }
        foreach (var ga in mergedGaItems)
        {
            var gaResult = await inventory.TryHoldGaCapacityAsync(request.ShowId, ga.BucketId, ga.Quantity, holdId, expiresAt, dbNow, ct);
            if (!gaResult.Success) { await uow.RollbackAsync(ct); return CreateHoldResult.Fail(BookingErrorCode.InventoryUnavailable); }
        }

        // 5. Ghi Hold + HoldItems vào bookingDb (cùng transaction)
        // ... (không đổi so với logic spike HoldService, dịch sang EF Core)

        await uow.CommitAsync(ct);
        return CreateHoldResult.Success(holdId, expiresAt);
    }
}
```

> ✅ **[ĐÃ CHỐT — 2026-08-23]** `ICatalogTicketTypeReader` đã implement: đặt ở **`Ticketing.Core/Contracts/`** (`ICatalogTicketTypeReader`, `TicketTypeValidationDto`) — KHÔNG phải namespace `Ticketing.Booking.Application.Contracts` như bản nháp, vì Catalog phải implement interface mà Booking consume → đặt ở Core tránh circular project reference (module graph: Booking → Catalog; Catalog → Core). Implementation `CatalogTicketTypeReader` trong `Ticketing.Catalog/Infrastructure/Services/`, đăng ký trong `AddCatalogModule`. DTO có `MinPerOrder`/`MaxPerOrder` nullable, `IsActive` (derived từ `Status == OnSale`), thêm `GetByShowAsync`. Map `BucketId → TicketTypeId` do Inventory đảm nhiệm (qua `InventoryBucket.TicketTypeId`), không phải Catalog.

---

## 6. API Contract, Background worker — không đổi so với bản trước

Giữ nguyên toàn bộ nội dung mục 5–6 của Implementation Spec bản trước (routes `/api/booking/holds`, `DELETE`, `checkout`, `BookingErrorCode`, `HoldExpiryWorker`) — bổ sung duy nhất mã lỗi mới:

```csharp
public enum BookingErrorCode
{
    InventoryUnavailable, HoldExpired, HoldNotOwned, OrderAlreadyCreated,
    PriceChanged, IdempotencyKeyReused, HoldExpiringTooSoon, ConcurrentModification,
    DuplicateSeatInRequest,      // MỚI — ADR-003
    OrderQuantityOutOfRange      // MỚI — ADR-003
}
```

---

## 7. SSE integration point

Xem toàn bộ chi tiết tại `sse-inventory-realtime-spec.md`. Điểm cần nhớ khi code `InventoryReservationService`/`InventoryProvisioningService`/`HoldExpiryWorker`: **mọi nơi thay đổi Status của `InventoryUnit`/`InventoryBucket` đều phải gọi `IAvailabilityNotifier.NotifyAsync`** trước khi transaction commit — không chỉ riêng luồng Hold.

---

## 8. Checklist đối chiếu trước khi agent generate code (hợp nhất, đã thêm mục mới)

- [ ] Layer structure thật của `Ticketing.Catalog`
- [ ] Convention cột DB (snake_case/PascalCase)
- [ ] Chữ ký `IOutboxWriter`/`IInboxStore` thật — dùng lại thay vì tự viết bảng `inventory_inbox`
- [ ] Kiểu `UserId`/`actor_id` (Guid/string) từ Identity
- [ ] Connection string key trong `appsettings.json`
- [ ] Map `BookingErrorCode` → HTTP status nhất quán với `Ticketing.Core`
- [ ] **[MỚI]** `ICatalogTicketTypeReader` — thiết kế mới, cần thống nhất với đội Catalog trước khi code `CreateHoldHandler`
- [ ] **[MỚI]** Catalog đã phát outbox event `ShowPublished` khi submit event chưa (ADR-010, điều kiện tiên quyết)
- [ ] Cách lấy current user (`ICurrentUserAccessor`)
- [ ] Policy name chính xác cho endpoint Booking
- [ ] **[MỚI]** `IAvailabilityBroadcaster` đăng ký đúng lifetime Singleton (ADR-011) — lỗi lifetime sai sẽ khiến SSE im lặng không hoạt động
- [ ] **[MỚI]** nginx config đã thêm `proxy_buffering off` cho route SSE chưa

**Nếu bất kỳ mục nào chưa xác nhận, không chạy migration hoặc merge code chính — chỉ tạo nhánh nháp kèm TODO.**
