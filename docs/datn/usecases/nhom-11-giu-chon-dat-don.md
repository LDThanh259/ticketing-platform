# Đặc tả backend — Nhóm 11: Giữ chỗ, báo giá và tạo đơn

Tài liệu thuộc gói đặc tả use case cốt lõi của báo cáo ĐATN. Danh mục UC chuẩn:
[10-core-usecase-catalog.md](../10-core-usecase-catalog.md). Chỉ dùng sequence có sẵn, không vẽ lại.

Phạm vi: 5 UC của nhóm 11 theo catalog đã đóng băng — giữ chỗ (UC11-01), báo giá (UC11-03),
tạo đơn (UC11-05), xem đơn (UC11-08) và bước nhập thông tin/chấp thuận điều khoản nằm trong
luồng tạo đơn (UC11-10).

Toàn bộ nhóm dùng chung: `MapGroup("/api/booking").RequireAuthorization()`, actor lấy từ
`ICurrentUserContext` (body **không bao giờ** mang actor), rate limit theo `BookingRateLimitPolicies`
(Write cho route ghi, Read cho route đọc), và `PostgresTransactionRetry.ExecuteInFreshScopeAsync`
cho các handler ghi.

## Sơ đồ use case của nhóm

![Use case diagram nhóm 11 — Giữ chỗ và đặt đơn](uc-11-1-giu-chon-dat-don.png)

*Nguồn: trang `11.1 · Giữ chỗ và đặt đơn` (trang 17/42) trong [uc-full-he-thong.drawio](../../diagrams/usecase/uc-full-he-thong.drawio).*

---

## UC11-01 — Giữ chỗ ghế / vé GA

### 1. Tóm tắt chức năng

Use case cho phép người mua vé giữ tạm thời một tập ghế đã chọn hoặc một số lượng vé không đánh số của một suất diễn. Hệ thống mở một transaction dùng chung cho cả module Inventory và Booking, kiểm tra điều kiện bán, giữ ghế và giữ sức chứa GA theo kiểu all-or-nothing, rồi ghi bản ghi hold cùng bản ghi idempotency trong cùng transaction đó. Thời hạn giữ mặc định 15 phút; request dùng lại đúng `Idempotency-Key` sẽ nhận lại hold cũ thay vì tạo hold mới.

### 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC11-01 |
| Tên | Giữ chỗ ghế / vé GA |
| Mô tả | Giữ tạm thời ghế hoặc sức chứa vé không đánh số của một suất diễn trong thời hạn mặc định, có kiểm tra trùng idempotency, giới hạn số vé và điều kiện bán. |
| Tác nhân | Người mua vé |
| Mức độ ưu tiên | Cao |
| Tiền điều kiện | Người dùng đã đăng nhập. Suất diễn tồn tại, trạng thái `Scheduled`/`Ongoing`, sự kiện mẹ `Published`. Hạng vé tương ứng còn trong thời gian bán. |
| Hậu điều kiện | Tạo mới bản ghi `holds` + `hold_items`; ghế chuyển sang `Held` kèm `HoldExpiresAt`; bucket GA tăng `HeldQuantity` và sinh `inventory_bucket_holds`. Mọi thay đổi nằm trong một transaction. |
| Luồng chính | 1. Client gửi `POST /api/booking/holds` kèm header `Idempotency-Key` (1..255 ký tự).<br>2. Endpoint kiểm tra actor, độ dài idempotency key, JSON hợp lệ, `showId` khác rỗng.<br>3. Chặn request không có ghế và không có GA.<br>4. Chặn `quantity <= 0` và UUID rỗng.<br>5. Handler: từ chối trùng `inventoryUnitId` trong cùng request.<br>6. Gộp các dòng GA cùng `BucketId` (cộng dồn số lượng), sắp theo `BucketId`.<br>7. Máy chủ tự tính fingerprint từ `scope`, `showId`, danh sách ghế đã sắp và danh sách bucket×số lượng.<br>8. Mở transaction (`dbNow` lấy từ database), enlist `BookingDbContext`.<br>9. Kiểm tra idempotency theo `(scope="holds:create", actorId, keyHash)`.<br>10. Chặn tổng số vé vượt `MaxTicketsPerActorPerShow = 10`.<br>11. Khoá advisory theo `(actor, show)` rồi đọc mức sử dụng hiện tại; chặn nếu đã có hold còn hiệu lực hoặc đã có đơn chờ thanh toán.<br>12. Kiểm tra `IsSubscribableAsync` của suất diễn.<br>13. Map ghế → `TicketTypeId` và bucket → `TicketTypeId`; chặn nếu ghế không thuộc suất diễn.<br>14. Kiểm tra từng hạng vé còn bán tại `dbNow` và số lượng nằm trong `[MinPerOrder, MaxPerOrder]`.<br>15. Tính `expiresAt = dbNow + 15 phút`.<br>16. Giữ ghế all-or-nothing; thất bại → rollback toàn bộ.<br>17. Giữ sức chứa GA theo từng bucket; thất bại → rollback.<br>18. Ghi `Hold` + `HoldItem` (ghế có `SelectionOrdinal` theo thứ tự khách chọn).<br>19. Chuyển bản ghi idempotency sang `Completed` cùng transaction.<br>20. Commit.<br>21. Sau commit, gửi thông báo realtime kiểu best-effort (ngoài transaction, lỗi chỉ ghi log).<br>22. Trả `201 Created` kèm `Location`, hoặc `200 OK` nếu là idempotent replay. |
| Luồng thay thế | A1. Cùng `Idempotency-Key`, cùng nội dung, đã `Completed`: trả lại `holdId` và `expiresAt` thật của hold (200).<br>A2. Cùng key nhưng nội dung khác: từ chối `IdempotencyKeyReused`.<br>A3. Cùng key đang được xử lý: từ chối `ConcurrentModification` kèm gợi ý thử lại.<br>A4. GA nhiều dòng cùng bucket: gộp lại rồi mới giữ, một lần cho mỗi bucket.<br>A5. Giữ ghế thành công nhưng giữ GA thất bại: rollback toàn bộ, không giữ sót ghế.<br>A6. Giữ GA thất bại với `Retryable = true`: trả `ConcurrentModification` để client thử lại cùng key.<br>A7. Đã có đơn `PendingPayment` còn hạn cho suất diễn này: trả `PendingOrderExists` kèm `existingOrderId`/`existingOrderHoldId`. |
| Luồng ngoại lệ | E1. Thiếu/không hợp lệ `Idempotency-Key` → 400.<br>E2. Body không phải JSON hợp lệ, `showId` rỗng, không có ghế/GA, `quantity <= 0`, UUID rỗng → 400.<br>E3. Trùng ghế trong request → `DuplicateSeatInRequest`.<br>E4. Vượt 10 vé hoặc vượt `MaxPerOrder`/`MinPerOrder` → `OrderQuantityOutOfRange`.<br>E5. Suất diễn không đủ điều kiện hoặc hạng vé đã đóng bán → `TicketTypeNotActive`.<br>E6. Ghế không có trong tồn kho của suất diễn, hoặc hết ghế/sức chứa → `InventoryUnavailable`.<br>E7. Chưa đăng nhập → 401.<br>E8. Deadlock/serialization failure: retry tối đa 3 lần trong scope mới rồi ném ra ngoài. |
| Quy tắc nghiệp vụ | R1. Hold mặc định sống 15 phút kể từ `dbNow`, không gia hạn khi đọc.<br>R2. Một actor chỉ được 1 hold còn hiệu lực cho mỗi suất diễn.<br>R3. Tổng số vé (đang giữ + đơn `PendingPayment` còn hạn + đơn `Paid`) của một actor cho một suất diễn không vượt 10.<br>R4. Idempotency theo `(scope, actorId, hash(key))`, giữ 24 giờ; bản ghi không bao giờ commit ở trạng thái `Processing`.<br>R5. Fingerprint do máy chủ chuẩn hoá: thứ tự ghế và thứ tự bucket không ảnh hưởng kết quả.<br>R6. Ghế và GA là hai đường all-or-nothing; không có trạng thái giữ một phần.<br>R7. Mọi thay đổi tồn kho và hold nằm trong cùng một transaction với bản ghi idempotency.<br>R8. Thông báo realtime chỉ gửi sau commit và không được biến request thành lỗi. |
| Yêu cầu phi chức năng | P1. Rate limit `Write` theo actor và theo IP; request phải vượt cả hai ngân sách.<br>P2. Ghế được ghi `SelectionOrdinal` theo đúng thứ tự khách chọn — nguồn duy nhất để gán ghế cho vé về sau; không sắp xếp theo id.<br>P3. Bản ghi idempotency quá 24 giờ bị xoá ngay trong transaction rồi coi như key chưa dùng.<br>P4. Không gọi payment gateway trong use case này. |

### 3. Sequence diagram

![Sequence UC11-01 — Giữ chỗ ghế / vé GA](../../diagrams/sequence/by-usecase/seq-UC11-01.png)

*File nguồn: [seq-UC11-01.drawio](../../diagrams/sequence/by-usecase/seq-UC11-01.drawio) — 165 message.*

### 4. Bảng dữ liệu liên quan

**`holds`** — bản ghi hold.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` | `uuid` | PK |
| `ShowId` | `uuid` | NOT NULL, index `IX_holds_ShowId` |
| `ActorId` | `uuid` | NOT NULL, index `IX_holds_ActorId_ShowId` |
| `Status` | `varchar(32)` | NOT NULL — `Active` khi tạo |
| `ExpiresAt` | `timestamptz` | NOT NULL, index partial `IX_holds_ExpiresAt` |
| `IdempotencyKey` | `varchar(255)` | NULL |
| `CreatedAt` | `timestamptz` | NOT NULL |

Index phụ trợ: `IX_holds_ActorId_ShowId_ExpiresAt` (partial, `Status = 'Active'`) phục vụ truy vấn mức sử dụng.

**`hold_items`** — dòng ghế hoặc GA của hold.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` | `uuid` | PK |
| `HoldId` | `uuid` | NOT NULL, FK → `holds(Id)` ON DELETE CASCADE |
| `InventoryUnitId` | `uuid` | NULL — ghế |
| `BucketId` | `uuid` | NULL — bucket GA |
| `Quantity` | `integer` | NOT NULL |
| `SelectionOrdinal` | `integer` | NULL — thứ tự khách chọn ghế |

Ràng buộc: CHECK `chk_hold_item_target` — đúng một trong `InventoryUnitId`/`BucketId` khác `NULL`.
UNIQUE `IX_hold_items_HoldId_SelectionOrdinal` (partial, `SelectionOrdinal IS NOT NULL`) và
UNIQUE `IX_hold_items_HoldId_BucketId` (partial, `BucketId IS NOT NULL`).

**`booking_idempotency_records`** — bản ghi idempotency.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` | `uuid` | PK |
| `Scope` | `varchar(100)` | NOT NULL — `holds:create` |
| `ActorId` | `uuid` | NOT NULL |
| `KeyHash` | `varchar(64)` | NOT NULL — SHA-256 hex của key |
| `RequestFingerprint` | `varchar(128)` | NOT NULL |
| `Status` | `varchar(32)` | NOT NULL — `Processing` → `Completed` |
| `ResourceId` | `uuid` | NULL — `holdId` |
| `ResponseStatus` | `integer` | NULL — 201 |
| `CreatedAt` / `ExpiresAt` | `timestamptz` | NOT NULL — `ExpiresAt = CreatedAt + 24 giờ` |

UNIQUE `IX_booking_idempotency_records_Scope_ActorId_KeyHash (Scope, ActorId, KeyHash)`;
index `IX_booking_idempotency_records_ExpiresAt`.

**`inventory_units`**, **`inventory_buckets`**, **`inventory_bucket_holds`** — bị ghi (giữ ghế, tăng
`HeldQuantity`, sinh bản ghi giữ chỗ GA). Cột và ràng buộc đã nêu ở
[nhóm 07](nhom-07-kham-pha-su-kien.md) (UC07-05).

Quan hệ: `hold_items.HoldId → holds.Id` (FK thật, cascade). `holds.ShowId`, `hold_items.InventoryUnitId`,
`hold_items.BucketId` là tham chiếu mềm.

### 5. Mapping hành động người dùng và database

#### 5.1. POST /api/booking/holds

- **Method/đường dẫn:** `POST /api/booking/holds`
- **Handler:** `BookingPublicEndpoints.CreateHoldAsync` → `CreateHoldHandler.HandleAsync` (chạy qua `PostgresTransactionRetry.ExecuteInFreshScopeAsync`, operation `booking.create_hold`)
- **Quyền truy cập:** `RequireAuthorization()` trên nhóm `/api/booking` + `RequireRateLimiting(Write)`; actor lấy từ `ICurrentUserContext`.
- **Request (header + body):** `Idempotency-Key` (bắt buộc, 1..255 ký tự);
  `{ showId: guid, seats: [{ inventoryUnitId }], gaItems: [{ bucketId, quantity }] }`.
- **Response:** `201 Created` + `Location: /api/booking/holds/{holdId}` với `{ holdId, expiresAt, serverTime }`; `200 OK` cùng body khi replay.
- **Lỗi:** 400 (idempotency key sai, JSON sai, `showId` rỗng, không có ghế/GA, `quantity <= 0`, UUID rỗng), 401, 409/422 theo `BookingErrorCode` (`DuplicateSeatInRequest`, `IdempotencyKeyReused`, `ConcurrentModification`, `OrderQuantityOutOfRange`, `ActiveHoldExists`, `PendingOrderExists`, `TicketTypeNotActive`, `InventoryUnavailable`).

Các bước theo thứ tự:

1. **Xác thực actor.** `currentUser.UserId` không có GUID → 401.
2. **Kiểm tra idempotency key.** `key.Trim().Length < 1` hoặc `key.Length > 255` → 400.
3. **Kiểm tra body.** JSON không hợp lệ → 400; `showId` rỗng → 400; không có ghế và không có GA → 400; `quantity <= 0` → 400; UUID rỗng → 400.
4. **Từ chối trùng ghế.**

```csharp
// Tương đương: bước 4
if (seatIds.Distinct().Count() != seatIds.Count)
    return CreateHoldResult.Fail(BookingErrorCode.DuplicateSeatInRequest, "Duplicate seat in request");
```

5. **Gộp dòng GA.**

```csharp
// Tương đương: bước 5
var mergedGaItems = request.GaItems
    .GroupBy(g => g.BucketId)
    .Select(g => new GaHoldRequest(g.Key, g.Sum(x => x.Quantity)))
    .Where(g => g.Quantity > 0)
    .OrderBy(g => g.BucketId)
    .ToList();
```

6. **Tính fingerprint (thuần từ request).**

```csharp
// Tương đương: bước 6 — BookingIdempotencyStore.ComputeFingerprint
builder = scope + "|" + showId.ToString("N");
foreach (seatId in seatIds.Distinct().OrderBy(id => id)) builder += "|s:" + seatId.ToString("N");
foreach (ga in gaItems.OrderBy(g => g.Key))          builder += "|g:" + ga.Key.ToString("N") + "x" + ga.Value;
fingerprint = SHA256(builder).ToLowerHex();   // 64 ký tự
```

7. **Mở transaction dùng chung.**

```csharp
// Tương đương: bước 7
var dbNow = await uow.BeginAsync(ct);   // NOW() của PostgreSQL
uow.Enlist(bookingDb);                  // Inventory + Booking cùng transaction
```

8. **Kiểm tra idempotency (trước mọi điều kiện phụ thuộc thời gian).**

```sql
-- Tương đương: bước 8a — advisory lock try-only (không chờ)
SELECT pg_try_advisory_xact_lock(hashtext(@lockKey)::bigint);   -- @lockKey = "holds:create:{actorId}:{keyHash}"
```

```sql
-- Tương đương: bước 8b — đọc bản ghi hiện có
SELECT "Id","Scope","ActorId","KeyHash","RequestFingerprint","Status","ResourceId","ResponseStatus","CreatedAt","ExpiresAt"
FROM "booking_idempotency_records"
WHERE "Scope" = 'holds:create' AND "ActorId" = @actorId AND "KeyHash" = @keyHash;
```

- Không lấy được advisory lock → `InProgress`.
- `RequestFingerprint` khác → `Conflict`.
- `Status = 'Completed'` và có `ResourceId` → `Replay`.
- `Status = 'Processing'` → `InProgress`.
- `ExpiresAt <= dbNow` → xoá bản ghi rồi coi như chưa dùng.

```sql
-- Tương đương: bước 8c — insert bản ghi mới cùng transaction
INSERT INTO "booking_idempotency_records"
    ("Id","Scope","ActorId","KeyHash","RequestFingerprint","Status","CreatedAt","ExpiresAt")
VALUES (@id, 'holds:create', @actorId, @keyHash, @fingerprint, 'Processing', @dbNow, @dbNow + interval '24 hours');
```

9. **Xử lý replay.** Đọc `expiresAt` thật của hold **trong transaction còn sống**:

```sql
-- Tương đương: bước 9
SELECT "ExpiresAt" FROM "holds" WHERE "Id" = @holdId AND "ActorId" = @actorId;
```

Sau đó rollback tường minh rồi trả `Replay(holdId, expiresAt, dbNow)`. Không đọc được hold → `IdempotencyReplayUnavailable`.

10. **Chặn tổng số vé.**

```csharp
// Tương đương: bước 10
if (seatIds.Count + mergedGaItems.Sum(x => x.Quantity) > 10)
    return Fail(BookingErrorCode.OrderQuantityOutOfRange, "A maximum of 10 tickets may be held per show.");
```

11. **Khoá advisory theo (actor, show) rồi đọc mức sử dụng.**

```sql
-- Tương đương: bước 11a
SELECT pg_advisory_xact_lock(hashtextextended('booking-hold:{actorId:N}:{showId:N}', 0));
```

```sql
-- Tương đương: bước 11b
SELECT COUNT(DISTINCT h."Id") FILTER (
           WHERE h."Status" = 'Active' AND h."ExpiresAt" > @dbNow)::int AS active_holds,
       COALESCE(SUM(hi."Quantity") FILTER (
           WHERE (h."Status" = 'Active' AND h."ExpiresAt" > @dbNow)
              OR (o."Status" = 'PendingPayment' AND o."ExpiresAt" > @dbNow)
              OR o."Status" = 'Paid'), 0)::bigint AS tickets,
       COALESCE(BOOL_OR(o."Status" = 'PendingPayment' AND o."ExpiresAt" > @dbNow), FALSE) AS has_pending_order,
       (ARRAY_AGG(h."Id" ORDER BY h."CreatedAt" DESC, h."Id" DESC)
           FILTER (WHERE h."Status" = 'Active' AND h."ExpiresAt" > @dbNow))[1] AS active_hold_id,
       (ARRAY_AGG(o."Id" ORDER BY o."CreatedAt" DESC, o."Id" DESC)
           FILTER (WHERE o."Status" = 'PendingPayment' AND o."ExpiresAt" > @dbNow))[1] AS pending_order_id,
       (ARRAY_AGG(h."Id" ORDER BY o."CreatedAt" DESC, o."Id" DESC)
           FILTER (WHERE o."Status" = 'PendingPayment' AND o."ExpiresAt" > @dbNow))[1] AS pending_order_hold_id
FROM "holds" h
JOIN "hold_items" hi ON hi."HoldId" = h."Id"
LEFT JOIN "orders" o ON o."HoldId" = h."Id"
WHERE h."ActorId" = @actorId AND h."ShowId" = @showId;
```

- `active_holds >= 1` và có đơn chờ → `PendingOrderExists` (kèm `existingOrderId`, `existingOrderHoldId`).
- `active_holds >= 1` và không có đơn chờ → `ActiveHoldExists` (kèm `existingHoldId`).
- `tickets + requested > 10` → `OrderQuantityOutOfRange`.

12. **Kiểm tra điều kiện bán của suất diễn.**

```csharp
// Tương đương: bước 12
if (!await showAccessibility.IsSubscribableAsync(request.ShowId, ct))
    return Fail(BookingErrorCode.TicketTypeNotActive, "Show is no longer available");
```

13. **Map ghế và bucket sang `TicketTypeId`.**

```csharp
// Tương đương: bước 13 — đọc qua contract của Inventory
var rows = await inventoryMetadata.GetSeatsAsync(seatIds, ct);
if (rows.Count != seatIds.Distinct().Count() || rows.Values.Any(r => r.ShowId != showId))
    return Fail(BookingErrorCode.InventoryUnavailable, "Seat not found in inventory");

var bucketRows = await inventoryMetadata.GetBucketTicketTypeIdsAsync(showId, bucketIds, ct);
```

14. **Kiểm tra hạng vé còn bán và giới hạn min/max.**

```csharp
// Tương đương: bước 14
var ticketTypes = await catalogReader.GetBatchByIdsAsync(allTicketTypeIds, ct);
foreach (var seatId in seatIds)
    if (!ticketTypes.TryGetValue(ttId, out var tt) || !tt.IsSellableAt(dbNow))
        return Fail(BookingErrorCode.TicketTypeNotActive, $"TicketType {ttId} not active");

foreach (var (ttId, quantity) in ticketTypeQuantities)
{
    var min = tt.MinPerOrder ?? 1;
    var max = tt.MaxPerOrder ?? int.MaxValue;
    if (quantity < min || quantity > max)
        return Fail(BookingErrorCode.OrderQuantityOutOfRange, $"TicketType quantity {quantity} out of range [{min}, {max}]");
}
```

15. **Tính hạn giữ chỗ.**

```csharp
// Tương đương: bước 15
expiresAt = dbNow.Add(TimeSpan.FromMinutes(15));   // DefaultHoldTtl
```

16. **Giữ ghế (all-or-nothing).**

```csharp
// Tương đương: bước 16 — InventoryReservationService
seatResult = await inventory.TryHoldSeatsAsync(request.ShowId, seatIds, holdId, expiresAt, dbNow, ct);
if (!seatResult.Success)
    return Fail(BookingErrorCode.InventoryUnavailable,
        $"Seat unavailable ({seatResult.ReservedCount}/{seatResult.RequestedCount} held)");
```

17. **Giữ sức chứa GA theo từng bucket.**

```csharp
// Tương đương: bước 17
foreach (var ga in mergedGaItems)
{
    var gaResult = await inventory.TryHoldGaCapacityAsync(request.ShowId, ga.BucketId, ga.Quantity, holdId, expiresAt, dbNow, ct);
    if (!gaResult.Success)
        return gaResult.Retryable
            ? Fail(BookingErrorCode.ConcurrentModification,
                   "Inventory is being released by another request. Retry with the same idempotency key.")
            : Fail(BookingErrorCode.InventoryUnavailable, $"GA unavailable, available={gaResult.Available}");
}
```

18. **Ghi hold + items.**

```csharp
// Tương đương: bước 18
var hold = new Hold { Id = holdId, ShowId = request.ShowId, ActorId = actorId,
                      Status = HoldStatus.Active, ExpiresAt = expiresAt,
                      IdempotencyKey = request.IdempotencyKey, CreatedAt = dbNow };

var selectionOrdinal = 0;
foreach (var seatId in seatIds)
    hold.Items.Add(new HoldItem { Id = Guid.NewGuid(), HoldId = holdId,
                                  InventoryUnitId = seatId, Quantity = 1, SelectionOrdinal = ++selectionOrdinal });

foreach (var ga in mergedGaItems)
    hold.Items.Add(new HoldItem { Id = Guid.NewGuid(), HoldId = holdId, BucketId = ga.BucketId, Quantity = ga.Quantity });

bookingDb.Holds.Add(hold);
await bookingDb.SaveChangesAsync(ct);
```

19. **Hoàn tất idempotency cùng transaction.**

```sql
-- Tương đương: bước 19
UPDATE "booking_idempotency_records"
SET "Status" = 'Completed', "ResourceId" = @holdId, "ResponseStatus" = 201
WHERE "Scope" = 'holds:create' AND "ActorId" = @actorId AND "KeyHash" = @keyHash;
```

20. **Commit.** `await uow.CommitAsync(ct)`.
21. **Thông báo realtime sau commit (best-effort).**

```csharp
// Tương đương: bước 21 — NGOÀI transaction, lỗi chỉ log warning
try { await inventory.NotifySeatHoldAsync(request.ShowId, seatResult.Versions, expiresAt, ct); }
catch (Exception ex) { logger.LogWarning(ex, "Seat-hold notification failed after commit ..."); }
```

22. **Đóng gói phản hồi.** `201 Created` + `Location: /api/booking/holds/{holdId}` khi tạo mới; `200 OK` khi `IdempotentReplay`.
23. **Rollback.** Mọi nhánh lỗi trong transaction gọi `uow.RollbackAsync(ct)` trước khi trả lỗi; khối `catch` cũng rollback rồi ném lại. Retry chỉ áp dụng cho `40P01`/`40001` với tối đa 3 lần, mỗi lần ở scope mới.

---

## UC11-03 — Xem báo giá, phí và tổng tiền máy chủ

### 1. Tóm tắt chức năng

Use case cho phép người mua vé xem lại báo giá do máy chủ tính cho một hold đang còn hiệu lực, gồm tạm tính vé, phí nền tảng, VAT trên phí và tổng tiền phải trả. Giá và phí được tính lại từ Catalog và FeePolicy tại thời điểm đọc, không lấy từ client; hold đã hết hạn, đã có đơn, hoặc suất diễn không còn bán đều bị từ chối như nhau để không lộ sự tồn tại. Thao tác chỉ đọc.

### 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC11-03 |
| Tên | Xem báo giá, phí và tổng tiền máy chủ |
| Mô tả | Tính lại và trả về tạm tính vé, phí nền tảng, VAT trên phí, tổng tiền, tiền tệ, bên chịu phí và phiên bản chính sách phí cho một hold của chính actor. |
| Tác nhân | Người mua vé |
| Mức độ ưu tiên | Cao |
| Tiền điều kiện | Người dùng đã đăng nhập và sở hữu hold. Hold còn ở trạng thái `Active` và chưa quá `ExpiresAt`. Chưa có đơn nào cho hold. |
| Hậu điều kiện | Trả về `FeeQuoteResponse`. Không ghi dữ liệu. |
| Luồng chính | 1. Client gửi `GET /api/booking/holds/{id}/quote`.<br>2. Endpoint kiểm tra actor; không có → 401.<br>3. Đọc hold kèm items theo `Id` và `ActorId`.<br>4. Không có hold, hold không `Active`, hoặc đã quá hạn → cùng một lỗi `HoldNotOwned` (endpoint map thành 404).<br>5. Đã tồn tại đơn cho hold → `OrderAlreadyCreated`.<br>6. Kiểm tra `IsSubscribableAsync` của suất diễn.<br>7. Tính giá: đọc metadata ghế/bucket, gộp số lượng theo `TicketTypeId`, đọc giá hiện hành từ Catalog.<br>8. Chụp `MapVersionId` của suất diễn và section cho từng ghế được giữ.<br>9. Lấy chính sách phí đang hiệu lực cho tiền tệ đó.<br>10. Tính phí, VAT, tổng tiền và phần organizer phải trả.<br>11. Trả `200 OK` với `FeeQuoteResponse`. |
| Luồng thay thế | A1. Hold hết hạn hoặc bị huỷ: trả `HoldNotOwned` → 404, không tiết lộ trạng thái.<br>A2. Đã có đơn: `OrderAlreadyCreated`.<br>A3. Hạng vé trong hold không còn bán tại thời điểm đọc: `TicketTypeNotActive`.<br>A4. `ticketSubtotalMinor = 0`: trả phí 0, VAT 0, tổng 0 mà không tính phần trăm.<br>A5. `MinPerOrder` chưa áp dụng ở bước này — min/max đã kiểm khi giữ chỗ (UC11-01). |
| Luồng ngoại lệ | E1. Chưa đăng nhập → 401.<br>E2. Không sở hữu hold / hold hết hạn → 404 (`HoldNotOwned`).<br>E3. Đã có đơn → `OrderAlreadyCreated`.<br>E4. Không tìm thấy hạng vé hoặc giá âm → `TicketTypeNotFound`.<br>E5. Hạng vé đã đóng bán → `TicketTypeNotActive`.<br>E6. Các hạng vé trong hold khác tiền tệ hoặc tiền tệ không được hỗ trợ → `CurrencyMismatch`.<br>E7. Hold cũ thiếu `SelectionOrdinal` ở dòng ghế → `InventoryUnavailable`.<br>E8. Suất diễn không còn `MapVersionId`, hoặc hạng vé ghế không có `SeatMapSectionId` → `InventoryUnavailable`.<br>E9. Không có chính sách phí hiệu lực cho tiền tệ → `FeePolicyUnavailable`.<br>E10. Phần organizer phải trả âm → `FeeExceedsTicketSubtotal`. |
| Quy tắc nghiệp vụ | R1. Giá luôn do máy chủ tính; `acceptedTotal` của client chỉ dùng để so ở bước tạo đơn, không tham gia tính.<br>R2. Một đơn chỉ có một tiền tệ; lệch tiền tệ giữa các hạng vé là lỗi, không tự chọn.<br>R3. `amountMinor` là số nguyên theo minor unit của chính tiền tệ đó (VND 0 chữ số; tiền tệ 2 chữ số nhân 100), do `CurrencyCatalog` quyết định.<br>R4. Phí: `Percentage` = subtotal×rate/100; `FixedPerOrder` = phí cố định; `Combined` = tổng hai loại.<br>R5. Làm tròn theo `RoundingMode` (`HalfUp` → `AwayFromZero`, ngược lại `ToEven`), sau đó kẹp vào `[MinimumFeeMinor, MaximumFeeMinor]` nếu có.<br>R6. VAT chỉ tính khi `VatEnabled = true`, bằng `Round(baseFee × VatRate / 100)`.<br>R7. `buyerTotal = (FeeBearer == Organizer) ? subtotal : subtotal + fee` — cấu hình hiện tại chỉ hỗ trợ `Organizer`.<br>R8. `organizerPayable = subtotal − fee`; âm thì từ chối checkout.<br>R9. Báo giá không được gia hạn hold và không được tạo đơn. |
| Yêu cầu phi chức năng | P1. Rate limit `Read` (ngưỡng cao hơn `Write`).<br>P2. Truy vấn đọc dùng `AsNoTracking`.<br>P3. `dbNow` lấy từ `SELECT NOW()` để khớp mốc mà hold đã dùng khi tạo. |

### 3. Sequence diagram

![Sequence UC11-03 — Xem báo giá, phí và tổng tiền máy chủ](../../diagrams/sequence/by-usecase/seq-UC11-03.png)

*File nguồn: [seq-UC11-03.drawio](../../diagrams/sequence/by-usecase/seq-UC11-03.drawio) — 97 message.*

### 4. Bảng dữ liệu liên quan

**`holds`** — đọc.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` | `uuid` | PK, điều kiện tra cứu |
| `ActorId` | `uuid` | NOT NULL — owner scope |
| `Status` | `varchar(32)` | NOT NULL — phải `Active` |
| `ExpiresAt` | `timestamptz` | NOT NULL — phải `> dbNow` |
| `ShowId` | `uuid` | NOT NULL — kiểm tra điều kiện bán |

**`hold_items`** — đọc để dựng danh sách ghế/GA.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` | `uuid` | PK |
| `HoldId` | `uuid` | NOT NULL, FK → `holds(Id)` |
| `InventoryUnitId` | `uuid` | NULL — ghế |
| `BucketId` | `uuid` | NULL — GA |
| `Quantity` | `integer` | NOT NULL |
| `SelectionOrdinal` | `integer` | NULL — thiếu là hold cũ, từ chối |

**`orders`** — đọc để phát hiện đơn đã tồn tại (`HoldId`).

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` | `uuid` | PK |
| `HoldId` | `uuid` | NOT NULL, UNIQUE `IX_orders_HoldId` |

**`ticket_types`** — đọc giá và tiền tệ hiện hành.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` | `uuid` | PK |
| `SeatMapSectionId` | `uuid` | NULL — bắt buộc khác `NULL` cho ghế |
| `Name` | `varchar(200)` | NOT NULL |
| `Price` | `numeric(18,2)` | NOT NULL — phải `>= 0` |
| `Currency` | `varchar(10)` | NOT NULL |
| `Status` | `varchar(32)` | NOT NULL |
| `SaleStartAt` / `SaleEndAt` | `timestamptz` | NOT NULL — điều kiện `IsSellableAt` |

**`fee_policies`** — đọc chính sách phí đang hiệu lực.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` | `uuid` | PK |
| `Version` | `integer` | NOT NULL, UNIQUE `IX_fee_policies_Version` |
| `Status` | `varchar(16)` | NOT NULL, UNIQUE partial `IX_fee_policies_Status` khi `Active` |
| `EffectiveFrom` / `EffectiveTo` | `timestamptz` | NOT NULL / NULL |
| `FeeType` | `varchar(24)` | NULL — `Percentage` / `FixedPerOrder` / `Combined` |
| `PercentageRate` | `numeric` | NULL, CHECK 0..100 |
| `FixedPerOrderMinor` | `bigint` | NULL, CHECK `>= 0` |
| `MinimumFeeMinor` / `MaximumFeeMinor` | `bigint` | NULL, CHECK `>= 0` |
| `VatEnabled` / `VatRate` | `boolean` / `numeric` | NULL, CHECK 0..100 |
| `RoundingMode` | `varchar(24)` | NOT NULL |
| `CurrencyCodesJson` | `jsonb` | NOT NULL — danh sách tiền tệ hỗ trợ |
| `FeeBearer` | `varchar(24)` | NULL — chỉ hỗ trợ `Organizer` |
| `RefundFeeRulesJson` | `jsonb` | NULL |

**`shows`**, **`map_versions`** — đọc qua contract `ICatalogShowMapReader` để lấy `MapVersionId`.

Quan hệ: `hold_items.HoldId → holds.Id` (FK thật); `orders.HoldId → holds.Id` (FK thật, RESTRICT);
`orders.FeePolicyId → fee_policies.Id` (FK thật, RESTRICT). `holds.ShowId`, `hold_items.InventoryUnitId`,
`hold_items.BucketId`, `ticket_types.SeatMapSectionId` là tham chiếu mềm.

### 5. Mapping hành động người dùng và database

#### 5.1. GET /api/booking/holds/{id}/quote

- **Method/đường dẫn:** `GET /api/booking/holds/{id}/quote`
- **Handler:** `BookingPublicEndpoints.GetQuoteAsync` → `CreateOrderHandler.GetQuoteAsync` → `PriceAsync`
- **Quyền truy cập:** `RequireAuthorization()` + `RequireRateLimiting(Read)`.
- **Request (route):** `id` kiểu `Guid`.
- **Response:** `200 OK` với `{ ticketSubtotalMinor, platformFeeMinor, vatOnFeeMinor, buyerTotalMinor, currency, feeBearer, feePolicyId, feePolicyVersion }`.
- **Lỗi:** 401, 404 (`HoldNotOwned`), 409/422 theo `BookingErrorCode` nêu ở mục 2.

Các bước theo thứ tự:

1. **Xác thực actor.** Không có `currentUser.UserId` → 401.
2. **Đọc hold theo owner.**

```sql
-- Tương đương: bước 2
SELECT * FROM "holds"
WHERE "Id" = @holdId AND "ActorId" = @actorId;   -- kèm "hold_items" của hold
```

3. **Kiểm tra hiệu lực.**

```csharp
// Tương đương: bước 3
if (hold is null)                                   return Quote(false, HoldNotOwned, "...");
var dbNow = await ReadDbNowAsync(ct);               // SELECT NOW()
if (hold.Status != HoldStatus.Active || hold.ExpiresAt <= dbNow)
                                                    return Quote(false, HoldNotOwned, "...");
```

4. **Chặn đơn đã tồn tại.**

```csharp
// Tương đương: bước 4
if (await bookingDb.Orders.AnyAsync(o => o.HoldId == holdId, ct))
    return Quote(false, OrderAlreadyCreated, "An order already exists for this hold.");
```

5. **Kiểm tra điều kiện bán.**

```csharp
// Tương đương: bước 5
if (!await showAccessibility.IsSubscribableAsync(hold.ShowId, ct))
    return Quote(false, TicketTypeNotActive, "The show is no longer available.");
```

6. **Tính giá (PriceAsync).** Đọc metadata ghế/bucket, chặn hold thiếu thứ tự chọn:

```csharp
// Tương đương: bước 6a
if (hold.Items.Any(i => i.InventoryUnitId.HasValue && i.SelectionOrdinal is null))
    return Fail(BookingErrorCode.InventoryUnavailable,
        "Hold predates seat selection order; seats cannot be allocated.");
```

7. **Gộp số lượng theo `TicketTypeId` và sắp ghế theo thứ tự đã chọn.**

```csharp
// Tương đương: bước 6b
foreach (var item in hold.Items)
{
    Guid ticketTypeId = item.InventoryUnitId.HasValue
        ? seats[item.InventoryUnitId.Value].TicketTypeId
        : bucketTicketTypes[item.BucketId!.Value];
    quantities[ticketTypeId] = quantities.GetValueOrDefault(ticketTypeId) + item.Quantity;
}
seatDrafts = seatDrafts.OrderBy(d => seatOrder[d.Seat.InventoryUnitId]).ToList();
if (quantities.Count == 0) return Fail(BookingErrorCode.InventoryUnavailable, "Hold has no items to price.");
```

8. **Tính tiền theo từng hạng vé (thứ tự `TicketTypeId` để kết quả ổn định).**

```csharp
// Tương đương: bước 6c
var ticketTypes = await catalogReader.GetBatchByIdsAsync(quantities.Keys, ct);
long amount = 0; string? currency = null;
foreach (var (ticketTypeId, quantity) in quantities.OrderBy(q => q.Key))
{
    if (!ticketTypes.TryGetValue(ticketTypeId, out var tt) || tt.Price < 0)
        return Fail(BookingErrorCode.TicketTypeNotFound, "Ticket type is not available for pricing.");
    if (!tt.IsSellableAt(dbNow))
        return Fail(BookingErrorCode.TicketTypeNotActive, "Ticket type is no longer on sale.");

    if (currency is null) currency = tt.Currency;
    else if (!string.Equals(currency, tt.Currency, StringComparison.OrdinalIgnoreCase))
        return Fail(BookingErrorCode.CurrencyMismatch, "Ticket types in the same order must use a single currency.");
    if (!CurrencyCatalog.IsSupported(currency))
        return Fail(BookingErrorCode.CurrencyMismatch, $"Ticket type currency '{currency}' is not supported.");

    var unitPriceMinor = CurrencyCatalog.ToMinor(tt.Price, currency);
    amount = checked(amount + checked((long)quantity * unitPriceMinor));
}
```

9. **Chụp snapshot ghế (section + map version).**

```csharp
// Tương đương: bước 6d
var mapVersionId = await catalogShowMap.GetMapVersionIdAsync(hold.ShowId, ct);
if (mapVersionId is null)
    return Fail(BookingErrorCode.InventoryUnavailable, "Show has no map version; reserved seats cannot be allocated.");

foreach (var (ticketTypeId, seat) in seatDrafts)
{
    if (!ticketTypes.TryGetValue(ticketTypeId, out var tt))
        return Fail(BookingErrorCode.TicketTypeNotFound, "Seat ticket type is not available.");
    if (tt.SeatMapSectionId is not { } sectionId)
        return Fail(BookingErrorCode.InventoryUnavailable,
            "Reserved seat has no map section; refusing to create an order without a seat snapshot.");
    // -> SeatAllocationDraft(ticketTypeId, seat.InventoryUnitId, seat.SeatLabel, sectionId, mapVersionId)
}
```

10. **Lấy chính sách phí và tính phí.**

```csharp
// Tương đương: bước 10
var policy = await feePolicies.GetActiveForCurrencyAsync(currency!, dbNow, ct);
if (policy is null)
    return Fail(BookingErrorCode.FeePolicyUnavailable, $"No active fee policy supports currency '{currency}'.");

var fee = FeePolicyCalculator.Calculate(policy, amount, currency!);
if (fee.OrganizerPayableMinor < 0)
    return Fail(BookingErrorCode.FeeExceedsTicketSubtotal,
        "The organizer fee and VAT exceed the ticket subtotal; this order cannot be checked out.");
```

Công thức phí trong `FeePolicyCalculator.Calculate`:

```csharp
// Tương đương: bước 10b
raw = policy.FeeType switch {
    Percentage      when policy.PercentageRate is { } rate => subtotal * rate / 100m,
    FixedPerOrder   when policy.FixedPerOrderMinor is { } fixed => fixed,
    Combined        when policy.PercentageRate is { } rate && policy.FixedPerOrderMinor is { } fixed
                        => subtotal * rate / 100m + fixed,
    _ => throw new InvalidOperationException("The active fee policy is incomplete.")
};
var baseFee = Round(raw, policy.RoundingMode);                 // HalfUp -> AwayFromZero, else ToEven
if (policy.MinimumFeeMinor is { } min) baseFee = Math.Max(baseFee, min);
if (policy.MaximumFeeMinor is { } max) baseFee = Math.Min(baseFee, max);
var vat = policy.VatEnabled == true
    ? Round(baseFee * (policy.VatRate ?? throw ...) / 100m, policy.RoundingMode)
    : 0;
buyerTotal      = bearer == FeeBearer.Organizer ? subtotal : checked(subtotal + fee);
organizerPayable = subtotal - fee;                             // fee = baseFee + vat
```

11. **Đóng gói phản hồi.**

```csharp
// Tương đương: bước 11
return Results.Ok(new FeeQuoteResponse(
    quote.TicketSubtotalMinor!.Value,   // = priced.AmountMinor
    quote.PlatformFeeMinor!.Value,      // = fee.PlatformFeeMinor
    quote.VatOnFeeMinor!.Value,
    quote.BuyerTotalMinor!.Value,
    quote.Currency!,
    quote.FeeBearer!,
    quote.FeePolicyId!.Value,
    quote.FeePolicyVersion!.Value));
```

12. **Kết thúc.** Không có lệnh ghi nào trong use case.

---

## UC11-05 — Tạo đơn mua vé từ giữ chỗ

### 1. Tóm tắt chức năng

Use case chuyển một hold còn hiệu lực thành đơn hàng ở trạng thái `PendingPayment`, kèm ảnh chụp giá, chính sách phí, thông tin người mua và bằng chứng chấp thuận điều khoản. Hệ thống khoá hold theo owner bằng `FOR UPDATE`, tính lại giá từ Catalog, so với số tiền và phiên bản phí mà client đã chấp nhận, rồi ghi đơn cùng các dòng `order_items` và `order_item_seat_allocations` trong một transaction. Nếu giá lệch, hệ thống trả về giá máy chủ để client xác nhận lại thay vì âm thầm tạo đơn sai.

### 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC11-05 |
| Tên | Tạo đơn mua vé từ giữ chỗ |
| Mô tả | Tạo đơn `PendingPayment` từ một hold của chính actor, có kiểm tra idempotency, khoá hold, xác thực người mua/điều khoản, tính lại giá máy chủ và chụp snapshot ghế. |
| Tác nhân | Người mua vé |
| Mức độ ưu tiên | Cao |
| Tiền điều kiện | Người dùng đã đăng nhập và sở hữu hold. Hold `Active`, chưa quá `ExpiresAt`, chưa có đơn. Suất diễn còn bán. Hạng vé còn bán và thống nhất tiền tệ. Có chính sách phí hiệu lực. |
| Hậu điều kiện | Tạo mới `orders` (một dòng), `order_items` (mỗi `TicketTypeId` một dòng) và `order_item_seat_allocations` (mỗi ghế một dòng, có `TicketOrdinal`). Bản ghi idempotency chuyển `Completed`. |
| Luồng chính | 1. Client gửi `POST /api/booking/orders` kèm `Idempotency-Key` (1..255 ký tự).<br>2. Endpoint kiểm tra actor, idempotency key, JSON hợp lệ, `holdId` khác rỗng.<br>3. Trim 4 trường `buyer` và `termsVersion` ở tầng API.<br>4. Dựng `CreateOrderCommand` gồm `HoldId`, `BuyerSnapshot`, `TermsAccepted`, `AcceptedTotal`, `AcceptedFeePolicyVersion`, `AcceptedCurrency`.<br>5. Chạy handler qua retry trong scope mới.<br>6. Mở transaction (`dbNow` từ database), enlist `BookingDbContext`.<br>7. Kiểm tra idempotency theo scope `orders:create` với fingerprint riêng của luồng order.<br>8. Khoá hold bằng `SELECT ... FOR UPDATE` theo cả `Id` và `ActorId`.<br>9. Nạp hold kèm items; không có → `HoldNotOwned`.<br>10. Kiểm tra `ExpiresAt > dbNow` và `Status = Active`, chưa có đơn, suất diễn còn bán.<br>11. Xác thực người mua và điều khoản.<br>12. Tính lại giá máy chủ từ Catalog và FeePolicy.<br>13. So `BuyerTotalMinor`, `FeePolicyVersion`, `AcceptedCurrency` với giá trị client chấp nhận.<br>14. Ghi `Order` + `OrderItem` + `OrderItemSeatAllocation`; kiểm số allocation bằng `Quantity`.<br>15. Ghi idempotency `Completed` cùng transaction.<br>16. Commit.<br>17. Đọc lại đơn theo owner để trả về; không đọc được → `IdempotencyReplayUnavailable`.<br>18. Trả `201 Created` + `Location`, hoặc `200 OK` khi replay. |
| Luồng thay thế | A1. Cùng key, cùng nội dung, đã `Completed`: đọc lại đơn và trả 200.<br>A2. Cùng key nhưng khác nội dung → `IdempotencyKeyReused`.<br>A3. Cùng key đang xử lý → `ConcurrentModification`.<br>A4. Hai checkout đồng thời cùng hold: chỉ một thắng, bên thua nhận `OrderAlreadyCreated` do vi phạm unique `IX_orders_HoldId`.<br>A5. Giá lệch: trả `PriceChanged` kèm `amountMinor`, `currency`, `ticketSubtotalMinor`, `platformFeeMinor`, `vatOnFeeMinor`, `buyerTotalMinor`, `feeBearer`, `feePolicyVersion` của máy chủ.<br>A6. Hold thiếu `SelectionOrdinal` (hold tạo trước migration): từ chối thay vì đoán ghế.<br>A7. Ghế đã giữ không tra được section/map version: dừng tạo đơn, không phát vé thiếu snapshot.<br>A8. Số allocation lệch `Quantity`: rollback và trả `InventoryUnavailable`. |
| Luồng ngoại lệ | E1. Thiếu/không hợp lệ `Idempotency-Key` → 400.<br>E2. JSON sai, `holdId` rỗng → 400.<br>E3. Chưa đăng nhập → 401.<br>E4. Không sở hữu hold hoặc hold không tồn tại → `HoldNotOwned`.<br>E5. Hold quá hạn → `HoldExpired`; hold không `Active` → `HoldNotActive`.<br>E6. Đã có đơn cho hold → `OrderAlreadyCreated`.<br>E7. Suất diễn không còn bán → `TicketTypeNotActive`.<br>E8. Người mua/điều khoản không hợp lệ → `Validation` (xem UC11-10).<br>E9. Không tra được hạng vé, hết bán, lệch/không hỗ trợ tiền tệ → `TicketTypeNotFound` / `TicketTypeNotActive` / `CurrencyMismatch`.<br>E10. Không có chính sách phí → `FeePolicyUnavailable`; phần organizer âm → `FeeExceedsTicketSubtotal`.<br>E11. Deadlock/serialization failure: retry tối đa 3 lần trong scope mới. |
| Quy tắc nghiệp vụ | R1. Một hold chỉ tạo được một đơn — bảo đảm bằng UNIQUE `IX_orders_HoldId` và kiểm tra `Orders.AnyAsync(HoldId)`.<br>R2. Đơn kế thừa đúng `ExpiresAt` của hold; checkout **không** gia hạn TTL.<br>R3. Khoá hold theo owner trước khi tạo đơn; đơn chưa tồn tại nên chưa thể khoá.<br>R4. Thứ tự khoá: luồng tạo đơn khoá hold; luồng settle/cancel khoá đơn trước hold; worker hết hạn chỉ khoá đơn.<br>R5. Giá máy chủ là nguồn duy nhất; `acceptedTotal`/`acceptedCurrency` chỉ để phát hiện đổi giá.<br>R6. Đơn là bản ghi tài chính tự đủ: chụp `Currency`, `EventName`, `ShowStartAt`, `VenueName`, `VenueAddress` ngay lúc tạo.<br>R7. Ghế được gán `TicketOrdinal` theo đúng `SelectionOrdinal` đã lưu lúc giữ chỗ; không sắp xếp theo id.<br>R8. Ràng buộc DB: `AmountMinor = TicketSubtotalMinor`, `FeeBearer = 'Organizer'`, `BuyerTotalMinor = TicketSubtotalMinor`, `PlatformFeeRefundedMinor <= PlatformFeeMinor`.<br>R9. Hold **không** chuyển sang `Converted` ở bước này; `PaymentSettlementService` mới sở hữu transition đó.<br>R10. Không gọi payment gateway trong use case này. |
| Yêu cầu phi chức năng | P1. Rate limit `Write`.<br>P2. Mọi phép tính tiền dùng `checked` để tràn số là lỗi, không phải giá trị bọc.<br>P3. `dbNow` lấy từ `NOW()` của database, không dùng đồng hồ tiến trình, để khớp `CreatedAt` và `ExpiresAt`. |

### 3. Sequence diagram

![Sequence UC11-05 — Tạo đơn mua vé từ giữ chỗ](../../diagrams/sequence/by-usecase/seq-UC11-05.png)

*File nguồn: [seq-UC11-05.drawio](../../diagrams/sequence/by-usecase/seq-UC11-05.drawio) — 144 message.*

### 4. Bảng dữ liệu liên quan

**`orders`** — bảng chính, ghi mới.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` | `uuid` | PK |
| `HoldId` | `uuid` | NOT NULL, **UNIQUE** `IX_orders_HoldId`, FK → `holds(Id)` ON DELETE RESTRICT |
| `ActorId` | `uuid` | NOT NULL — owner scope |
| `Status` | `varchar(32)` | NOT NULL, CHECK `chk_order_status` ∈ {`PendingPayment`,`Paid`,`Expired`,`LateSuccessRefundPending`,`Refunded`,`RefundPending`} |
| `AmountMinor` / `TicketSubtotalMinor` | `bigint` | NOT NULL, CHECK `>= 0` và `AmountMinor = TicketSubtotalMinor` |
| `PlatformFeeMinor` / `VatOnFeeMinor` / `BuyerTotalMinor` | `bigint` | NOT NULL, CHECK `>= 0` |
| `PlatformFeeRefundedMinor` | `bigint` | NOT NULL DEFAULT 0, CHECK `<= PlatformFeeMinor` |
| `Currency` | `varchar(10)` | NOT NULL DEFAULT `'VND'` |
| `FeeBearer` | `varchar(24)` | NOT NULL, CHECK `= 'Organizer'` |
| `FeePolicyId` | `uuid` | NOT NULL, FK → `fee_policies(Id)` ON DELETE RESTRICT |
| `FeePolicyVersion` | `integer` | NOT NULL, CHECK `>= 0` |
| `FeeCalculationParametersJson` / `RefundFeeRulesJson` | `jsonb` | NULL — snapshot tham số và quy tắc hoàn phí |
| `FeeRoundingMode` | `varchar(24)` | NULL |
| `OrganizerPayableMinor` | `bigint` | NULL |
| `BuyerFullName` / `BuyerEmail` / `BuyerPhone` | `varchar(200)/(254)/(20)` | NULL — CHECK `chk_order_buyer_consent` |
| `TermsAccepted` / `TermsVersion` / `TermsAcceptedAt` | `boolean` / `varchar(64)` / `timestamptz` | NULL — cùng CHECK trên |
| `EventName` | `varchar(300)` | NULL — snapshot |
| `ShowStartAt` | `timestamptz` | NULL — snapshot |
| `VenueName` / `VenueAddress` | `varchar(200)/(1000)` | NULL — snapshot |
| `ExpiresAt` / `CreatedAt` / `PaidAt` | `timestamptz` | NOT NULL / NOT NULL / NULL |
| `PayoutStatus` + 8 cột `Payout*` | | NULL — CHECK `chk_order_payout_confirmation` |

CHECK `chk_order_financial_snapshot` tóm tắt: `AmountMinor = TicketSubtotalMinor`, `FeeBearer = 'Organizer'`,
`BuyerTotalMinor = TicketSubtotalMinor`, `PlatformFeeRefundedMinor <= PlatformFeeMinor`, `FeePolicyVersion >= 0`.

**`order_items`** — mỗi `TicketTypeId` một dòng.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` | `uuid` | PK |
| `OrderId` | `uuid` | NOT NULL, FK → `orders(Id)` ON DELETE CASCADE |
| `TicketTypeId` | `uuid` | NOT NULL |
| `UnitPriceMinor` | `bigint` | NOT NULL, CHECK `>= 0` |
| `Quantity` | `integer` | NOT NULL, CHECK `> 0` |
| `TicketTypeName` | `varchar(200)` | NULL — snapshot tên hạng vé |

**`order_item_seat_allocations`** — mỗi ghế một dòng.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` | `uuid` | PK |
| `OrderItemId` | `uuid` | NOT NULL, FK → `order_items(Id)` ON DELETE CASCADE |
| `TicketOrdinal` | `integer` | NOT NULL, CHECK `> 0`, UNIQUE `(OrderItemId, TicketOrdinal)` |
| `InventoryUnitId` | `uuid` | NOT NULL, UNIQUE `(OrderItemId, InventoryUnitId)` |
| `SeatLabel` | `text` | NOT NULL |
| `SectionId` | `uuid` | NOT NULL |
| `MapVersionId` | `uuid` | NOT NULL |

**`booking_idempotency_records`** — ghi/cập nhật, scope `orders:create`. Cấu trúc như UC11-01; `ResourceId` là `orderId`.

**`holds`** — đọc + khoá `FOR UPDATE`.

Quan hệ: `order_items.OrderId → orders.Id` (FK thật, cascade);
`order_item_seat_allocations.OrderItemId → order_items.Id` (FK thật, cascade);
`orders.HoldId → holds.Id` (FK thật, RESTRICT); `orders.FeePolicyId → fee_policies.Id` (FK thật, RESTRICT).
`order_items.TicketTypeId`, `order_item_seat_allocations.InventoryUnitId/SectionId/MapVersionId` là tham chiếu mềm.

### 5. Mapping hành động người dùng và database

#### 5.1. POST /api/booking/orders

- **Method/đường dẫn:** `POST /api/booking/orders`
- **Handler:** `BookingPublicEndpoints.CreateOrderAsync` → `CreateOrderHandler.HandleAsync` (operation `booking.create_order`)
- **Quyền truy cập:** `RequireAuthorization()` + `RequireRateLimiting(Write)`.
- **Request (header + body):** `Idempotency-Key` (1..255 ký tự);
  `{ holdId, buyer: { fullName, email, phone }, termsVersion, termsAccepted, acceptedTotal, acceptedFeePolicyVersion, acceptedCurrency? }`.
- **Response:** `201 Created` + `Location: /api/booking/orders/{orderId}` với `OrderView`; `200 OK` khi replay.
- **Lỗi:** 400, 401, và theo `BookingErrorCode` (`IdempotencyKeyReused`, `ConcurrentModification`, `HoldNotOwned`, `HoldExpired`, `HoldNotActive`, `OrderAlreadyCreated`, `TicketTypeNotActive`, `Validation`, `TicketTypeNotFound`, `CurrencyMismatch`, `FeePolicyUnavailable`, `FeeExceedsTicketSubtotal`, `InventoryUnavailable`, `PriceChanged`, `IdempotencyReplayUnavailable`).

Các bước theo thứ tự:

1. **Xác thực actor.** Không có `currentUser.UserId` → 401.
2. **Kiểm tra idempotency key.** `key.Trim().Length < 1` hoặc `key.Length > 255` → 400.
3. **Đọc body.** JSON không hợp lệ → 400; `holdId` rỗng → 400.
4. **Chuẩn hoá buyer.**

```csharp
// Tương đương: bước 4 — trim tại tầng API
var buyer = new BuyerSnapshot(
    body.Buyer?.FullName?.Trim() ?? string.Empty,
    body.Buyer?.Email?.Trim() ?? string.Empty,
    body.Buyer?.Phone?.Trim() ?? string.Empty,
    body.TermsVersion?.Trim() ?? string.Empty);
```

5. **Mở transaction và enlist.**

```csharp
// Tương đương: bước 5
var dbNow = await uow.BeginAsync(ct);
uow.Enlist(bookingDb);
```

6. **Kiểm tra idempotency (scope riêng).**

```csharp
// Tương đương: bước 6a — BookingIdempotencyStore.ComputeOrderFingerprint
builder = "order:v2|" + holdId.ToString("N")
        + "|" + buyer.FullName + "|" + buyer.Email + "|" + buyer.Phone + "|" + buyer.TermsVersion
        + "|" + acceptedTotal.ToString(InvariantCulture)
        + "|" + acceptedFeePolicyVersion.ToString(InvariantCulture)
        + "|" + acceptedCurrency?.Trim().ToUpperInvariant();
fingerprint = SHA256(builder).ToLowerHex();
```

```sql
-- Tương đương: bước 6b — advisory lock + đọc bản ghi
SELECT pg_try_advisory_xact_lock(hashtext('orders:create:{actorId}:{keyHash}')::bigint);

INSERT INTO "booking_idempotency_records"
    ("Id","Scope","ActorId","KeyHash","RequestFingerprint","Status","CreatedAt","ExpiresAt")
VALUES (@id, 'orders:create', @actorId, @keyHash, @fingerprint, 'Processing', @dbNow, @dbNow + interval '24 hours');
```

7. **Xử lý replay.**

```csharp
// Tương đương: bước 7
var replayed = await bookingDb.Orders.AsNoTracking()
    .Where(o => o.Id == orderId && o.ActorId == actorId)
    .Select(o => new { o.AmountMinor, o.Currency, o.BuyerTotalMinor })
    .FirstOrDefaultAsync(ct);
await uow.RollbackAsync(ct);
if (replayed is null) return Fail(BookingErrorCode.IdempotencyReplayUnavailable);
return CreateOrderResult.Replay(orderId, replayed.BuyerTotalMinor, replayed.Currency);
```

8. **Khoá hold theo owner.**

```sql
-- Tương đương: bước 8
SELECT "Id" FROM "holds" WHERE "Id" = @id AND "ActorId" = @actorId FOR UPDATE;
```

Không có row → `HoldNotOwned`.

9. **Nạp hold kèm items.** `hold is null` → `HoldNotOwned`.
10. **Kiểm tra trạng thái hold.**

```csharp
// Tương đương: bước 10
if (hold.ExpiresAt <= dbNow) return Fail(BookingErrorCode.HoldExpired);
if (hold.Status != HoldStatus.Active) return Fail(BookingErrorCode.HoldNotActive);
if (await bookingDb.Orders.AnyAsync(o => o.HoldId == hold.Id, ct))
    return Fail(BookingErrorCode.OrderAlreadyCreated);
if (!await showAccessibility.IsSubscribableAsync(hold.ShowId, ct))
    return Fail(BookingErrorCode.TicketTypeNotActive, "Show is no longer available");
```

11. **Xác thực người mua và điều khoản** (UC11-10):

```csharp
// Tương đương: bước 11
var validationError = ValidateBuyer(command);
if (validationError is not null) return Fail(BookingErrorCode.Validation, validationError);
```

12. **Tính giá máy chủ.** Gọi `PriceAsync(hold, dbNow, ct)` — cùng logic đã mô tả ở UC11-03 bước 6–10; lỗi trả nguyên `ErrorCode`.
13. **So với giá trị client chấp nhận.**

```csharp
// Tương đương: bước 13
if (priced.BuyerTotalMinor != command.AcceptedTotal
    || priced.Fee.Policy.Version != command.AcceptedFeePolicyVersion
    || (command.AcceptedCurrency is { Length: > 0 } accepted
        && !string.Equals(accepted.Trim(), priced.Currency, StringComparison.OrdinalIgnoreCase)))
{
    BookingMetrics.RecordPriceChanged();
    return CreateOrderResult.Fail(BookingErrorCode.PriceChanged,
        "Accepted total or currency does not match the server price.",
        priced.BuyerTotalMinor, priced.Currency, priced.Fee);
}
```

14. **Ghi order.**

```csharp
// Tương đương: bước 14a
var order = new Order
{
    Id = Guid.NewGuid(),
    HoldId = hold.Id,
    ActorId = actorId,
    Status = OrderStatus.PendingPayment,
    AmountMinor = priced.AmountMinor,
    TicketSubtotalMinor = priced.AmountMinor,
    PlatformFeeMinor = priced.Fee.PlatformFeeMinor,
    VatOnFeeMinor = priced.Fee.VatOnFeeMinor,
    BuyerTotalMinor = priced.BuyerTotalMinor,
    FeeBearer = priced.Fee.FeeBearer.ToString(),
    FeePolicyId = priced.Fee.Policy.Id,
    FeePolicyVersion = priced.Fee.Policy.Version,
    FeeCalculationParametersJson = priced.Fee.ParametersJson,
    FeeRoundingMode = priced.Fee.Policy.RoundingMode.ToString(),
    RefundFeeRulesJson = priced.Fee.Policy.CanonicalRefundFeeRulesJson,
    OrganizerPayableMinor = priced.Fee.OrganizerPayableMinor,
    PayoutStatus = PayoutStatus.Calculated,
    Currency = priced.Currency,
    EventName = catalogSnapshot.EventName,
    ShowStartAt = catalogSnapshot.ShowStartAt,
    VenueName = catalogSnapshot.VenueName,
    VenueAddress = FormatVenueAddress(catalogSnapshot),
    ExpiresAt = hold.ExpiresAt,          // kế thừa deadline của hold
    CreatedAt = dbNow,
    BuyerFullName = command.Buyer.FullName,
    BuyerEmail = command.Buyer.Email,
    BuyerPhone = command.Buyer.Phone,
    TermsAccepted = true,
    TermsVersion = command.Buyer.TermsVersion,
    TermsAcceptedAt = dbNow,
    Items = priced.Items
};
bookingDb.Orders.Add(order);
```

15. **Ghi allocation ghế theo thứ tự đã chọn.**

```csharp
// Tương đương: bước 14b
foreach (var group in priced.SeatAllocations.GroupBy(a => a.TicketTypeId))
{
    var item = order.Items.Single(i => i.TicketTypeId == group.Key);
    var ordinal = 0;
    foreach (var draft in group)
        item.SeatAllocations.Add(new OrderItemSeatAllocation
        {
            Id = Guid.NewGuid(), OrderItemId = item.Id, TicketOrdinal = ++ordinal,
            InventoryUnitId = draft.InventoryUnitId, SeatLabel = draft.SeatLabel,
            SectionId = draft.SectionId, MapVersionId = draft.MapVersionId
        });

    if (item.SeatAllocations.Count != item.Quantity)
        return Fail(BookingErrorCode.InventoryUnavailable,
            $"Seat allocation count {item.SeatAllocations.Count} does not match quantity {item.Quantity}.");
}
```

16. **Lưu và bắt unique violation.**

```csharp
// Tương đương: bước 14c
try { await bookingDb.SaveChangesAsync(ct); }
catch (DbUpdateException ex) when (ex.InnerException is PostgresException
    { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "IX_orders_HoldId" })
{
    await uow.RollbackAsync(ct);
    return CreateOrderResult.Fail(BookingErrorCode.OrderAlreadyCreated);
}
```

17. **Hoàn tất idempotency cùng transaction.**

```sql
-- Tương đương: bước 17
UPDATE "booking_idempotency_records"
SET "Status" = 'Completed', "ResourceId" = @orderId, "ResponseStatus" = 201
WHERE "Scope" = 'orders:create' AND "ActorId" = @actorId AND "KeyHash" = @keyHash;
```

18. **Commit.** `await uow.CommitAsync(ct)`.
19. **Đọc lại đơn theo owner để trả về.**

```csharp
// Tương đương: bước 19
var order = await queries.GetOrderAsync(result.OrderId!.Value, actor, ct);
if (order is null) return BookingProblem.Result(http, BookingErrorCode.IdempotencyReplayUnavailable);
```

20. **Đóng gói phản hồi.** `201 Created` + `Location: /api/booking/orders/{orderId}`; `200 OK` khi replay. Khi lỗi `PriceChanged`, đính kèm 8 field giá máy chủ vào `extensions`.
21. **Rollback.** Mọi nhánh lỗi gọi `uow.RollbackAsync(ct)`; khối `catch` rollback rồi ném lại; retry chỉ cho `40P01`/`40001`, tối đa 3 lần.

---

## UC11-08 — Xem trạng thái / chi tiết đơn mua vé

### 1. Tóm tắt chức năng

Use case cho phép người mua vé xem chi tiết một đơn của chính mình và danh sách đơn đã tạo. Trạng thái trả về là trạng thái hiệu lực: đơn `PendingPayment` đã quá hạn được báo là `Expired` ngay cả khi hàng đợi chưa quét tới. Truy vấn luôn lọc theo owner ngay trong điều kiện SQL, và "không tồn tại" cùng "thuộc người khác" trả về cùng một kết quả để không lộ sự tồn tại. Thao tác chỉ đọc và không trả PII của người mua.

### 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC11-08 |
| Tên | Xem trạng thái / chi tiết đơn mua vé |
| Mô tả | Xem chi tiết một đơn theo `Id` (owner-scoped) hoặc xem danh sách đơn của chính actor có phân trang, kèm trạng thái hiệu lực và các dòng vé. |
| Tác nhân | Người mua vé |
| Mức độ ưu tiên | Cao |
| Tiền điều kiện | Người dùng đã đăng nhập. |
| Hậu điều kiện | Trả về `OrderView` hoặc `OrderPageResponse`. Không ghi dữ liệu. |
| Luồng chính | 1. Client gửi `GET /api/booking/orders/{id}` hoặc `GET /api/booking/orders?page=&pageSize=`.<br>2. Endpoint kiểm tra actor; không có → 401.<br>3. Chi tiết: đọc đơn theo `Id` và `ActorId`, `AsNoTracking`, nạp kèm `Items`.<br>4. Không có đơn → 404.<br>5. Đọc `dbNow` bằng `SELECT CURRENT_TIMESTAMP`.<br>6. Tính trạng thái hiệu lực: `PendingPayment` quá `ExpiresAt` → `Expired`.<br>7. Trả `200 OK` với `OrderView`.<br>8. Danh sách: chuẩn hoá `page` (≥1) và `pageSize` (mặc định 20, tối đa 100), lọc owner trước, đếm tổng, phân trang, sắp ổn định. |
| Luồng thay thế | A1. Đơn `Paid` quá `ExpiresAt`: giữ nguyên `Paid`, không chuyển `Expired`.<br>A2. `page` vượt trang cuối: trả danh sách rỗng, không truy vấn.<br>A3. `offset` vượt `int.MaxValue`: bỏ qua truy vấn để tránh tràn số.<br>A4. `pageSize <= 0`: dùng mặc định 20; `pageSize > 100`: kẹp về 100. |
| Luồng ngoại lệ | E1. Chưa đăng nhập → 401.<br>E2. Đơn không tồn tại hoặc thuộc actor khác → 404, cùng body.<br>E3. `page > int.MaxValue` → 400.<br>E4. `id` không đúng GUID → 400. |
| Quy tắc nghiệp vụ | R1. Owner scope nằm trong điều kiện SQL, không lọc sau khi đọc.<br>R2. "Không tồn tại" và "thuộc actor khác" trả cùng kết quả `null` ⇒ cùng 404, cùng body.<br>R3. Chỉ SELECT các field được phép trả; buyer PII (`BuyerFullName`, `BuyerEmail`, `BuyerPhone`, `TermsAccepted*`) **không** nằm trong projection này.<br>R4. Trạng thái hiệu lực do `OrderStatusRules.EffectiveStatus` quyết định, không tin cột `Status` khi đã quá hạn.<br>R5. Đọc đơn không gia hạn hold và không đổi trạng thái đơn.<br>R6. `totalCount` chỉ đếm trong scope của actor.<br>R7. Sort ổn định: `CreatedAt` giảm dần, tie-break `Id` giảm dần. |
| Yêu cầu phi chức năng | P1. Rate limit `Read`.<br>P2. Truy vấn `AsNoTracking`.<br>P3. `offset` tính bằng `long` để không tràn `int` khi `page = int.MaxValue`.<br>P4. Receipt (`/orders/{id}/receipt`) là endpoint riêng cho đơn `Paid`, có `Cache-Control: no-store` — **Cần xác nhận** nếu cần đặc tả riêng vì catalog không liệt kê. |

### 3. Sequence diagram

![Sequence UC11-08 — Xem trạng thái / chi tiết đơn mua vé](../../diagrams/sequence/by-usecase/seq-UC11-08.png)

*File nguồn: [seq-UC11-08.drawio](../../diagrams/sequence/by-usecase/seq-UC11-08.drawio) — 18 message.*

### 4. Bảng dữ liệu liên quan

**`orders`** — đọc.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` | `uuid` | PK, điều kiện tra cứu |
| `ActorId` | `uuid` | NOT NULL — owner scope |
| `HoldId` | `uuid` | NOT NULL |
| `Status` | `varchar(32)` | NOT NULL — đầu vào của trạng thái hiệu lực |
| `ExpiresAt` | `timestamptz` | NOT NULL — quyết định `Expired` |
| `AmountMinor`, `TicketSubtotalMinor`, `PlatformFeeMinor`, `VatOnFeeMinor`, `BuyerTotalMinor` | `bigint` | NOT NULL — trả về |
| `FeeBearer`, `FeePolicyId`, `FeePolicyVersion` | `varchar(24)`, `uuid`, `integer` | NOT NULL — trả về |
| `Currency` | `varchar(10)` | NOT NULL |
| `EventName`, `ShowStartAt`, `VenueName`, `VenueAddress` | | NULL — snapshot, trả về |
| `CreatedAt`, `PaidAt` | `timestamptz` | NOT NULL / NULL |

**`order_items`** — đọc kèm.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` | `uuid` | PK |
| `OrderId` | `uuid` | NOT NULL, FK → `orders(Id)` |
| `TicketTypeId` | `uuid` | NOT NULL — khoá sắp xếp trong response |
| `TicketTypeName` | `varchar(200)` | NULL |
| `UnitPriceMinor` | `bigint` | NOT NULL |
| `Quantity` | `integer` | NOT NULL |

**`holds`** — không đọc trực tiếp trong use case này (đã có `HoldId` trên đơn).

Bảng **không** đọc: `order_item_seat_allocations`, `booking_idempotency_records`, `fee_policies`.

Quan hệ: `order_items.OrderId → orders.Id` (FK thật, cascade); `orders.HoldId → holds.Id` (FK thật, RESTRICT).

### 5. Mapping hành động người dùng và database

#### 5.1. GET /api/booking/orders/{id}

- **Method/đường dẫn:** `GET /api/booking/orders/{id}`
- **Handler:** `BookingPublicEndpoints.GetOrderAsync` → `BookingQueries.GetOrderAsync`
- **Quyền truy cập:** `RequireAuthorization()` + `RequireRateLimiting(Read)`.
- **Request (route):** `id` kiểu `Guid`.
- **Response:** `200 OK` với `OrderView`; 404 nếu không có.
- **Lỗi:** 400 (GUID sai), 401, 404.

```csharp
// Tương đương: bước 1
var order = await db.Orders
    .AsNoTracking()
    .Include(o => o.Items)
    .FirstOrDefaultAsync(o => o.Id == orderId && o.ActorId == actorId, ct);
return order is null ? null : ToView(order, await ReadDbNowAsync(ct));
```

```sql
-- Tương đương: bước 2 — mốc thời gian dùng cho trạng thái hiệu lực
SELECT CURRENT_TIMESTAMP AS "Value";
```

```csharp
// Tương đương: bước 3
private static HoldStatus EffectiveStatus(Hold hold, DateTime dbNow) =>
    hold.Status == HoldStatus.Active && hold.ExpiresAt <= dbNow ? HoldStatus.Expired : hold.Status;
// OrderView dùng OrderStatusRules.EffectiveStatus(row.Status, row.ExpiresAt, dbNow)
```

#### 5.2. GET /api/booking/orders

- **Method/đường dẫn:** `GET /api/booking/orders`
- **Handler:** `BookingPublicEndpoints.ListOrdersAsync` → `BookingQueries.ListOrdersAsync`
- **Quyền truy cập:** `RequireAuthorization()` + `RequireRateLimiting(Read)`.
- **Request (query):** `page`, `pageSize`.
- **Response:** `200 OK` với `{ items, totalCount, page, pageSize }`.
- **Lỗi:** 400 khi `page > int.MaxValue`, 401.

```csharp
// Tương đương: bước 1
if (page is > int.MaxValue) return Results.BadRequest();
var safePage = page is < int.MinValue ? int.MinValue : (int?)page;

// bước 2 — chuẩn hoá
var effectivePage = page is null or < 1 ? 1 : page.Value;
var effectivePageSize = (pageSize ?? 0) <= 0 ? 20 : Math.Clamp(pageSize!.Value, 1, 100);

// bước 3 — owner scope TRƯỚC khi đếm
var scoped = db.Orders.AsNoTracking().Where(o => o.ActorId == actorId);
var totalCount = await scoped.LongCountAsync(ct);

// bước 4 — offset dạng long để không tràn int
var offset = (long)(effectivePage - 1) * effectivePageSize;
List<OrderRow> rows = [];
if (offset < totalCount)
{
    rows = await scoped
        .OrderByDescending(o => o.CreatedAt)
        .ThenByDescending(o => o.Id)
        .Skip((int)Math.Min(offset, int.MaxValue))
        .Take(effectivePageSize)
        .Select(o => new OrderRow( /* các field được phép trả */ ))
        .ToListAsync(ct);
}
```

```sql
-- Tương đương: bước 5
SELECT count(*) FROM "orders" WHERE "ActorId" = @actorId;

SELECT o.*, i.*
FROM "orders" o
LEFT JOIN "order_items" i ON i."OrderId" = o."Id"
WHERE o."ActorId" = @actorId
ORDER BY o."CreatedAt" DESC, o."Id" DESC
OFFSET @offset ROWS FETCH NEXT @pageSize ROWS ONLY;
```

---

## UC11-10 — Nhập thông tin người mua và chấp thuận điều khoản

### 1. Tóm tắt chức năng

Use case xác thực thông tin người mua và bằng chứng chấp thuận điều khoản trước khi tạo đơn. Máy chủ không tin dữ liệu client: mọi trường đều bị kiểm tra độ dài và định dạng, `termsAccepted` phải đúng `true`, và kết quả được chụp vào đơn cùng mốc thời gian `dbNow` trong đúng transaction tạo đơn. Ràng buộc ở tầng database (`chk_order_buyer_consent`) bảo đảm 6 trường này luôn đi cùng nhau hoặc cùng rỗng.

### 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC11-10 |
| Tên | Nhập thông tin người mua và chấp thuận điều khoản |
| Mô tả | Kiểm tra và chụp thông tin người mua (`fullName`, `email`, `phone`), phiên bản điều khoản và bằng chứng chấp thuận vào đơn khi tạo đơn. |
| Tác nhân | Người mua vé |
| Mức độ ưu tiên | Cao |
| Tiền điều kiện | Người dùng đã đăng nhập, đang tạo đơn từ hold (UC11-05). |
| Hậu điều kiện | Nếu hợp lệ: `orders` có đủ `BuyerFullName`, `BuyerEmail`, `BuyerPhone`, `TermsAccepted = true`, `TermsVersion`, `TermsAcceptedAt = dbNow`. Nếu không hợp lệ: rollback, không tạo đơn. |
| Luồng chính | 1. Client gửi `buyer { fullName, email, phone }`, `termsVersion`, `termsAccepted`, `acceptedTotal` trong body của `POST /api/booking/orders`.<br>2. Tầng API trim 4 trường chuỗi.<br>3. Handler kiểm tra `termsAccepted` phải là `true`.<br>4. Kiểm tra `fullName` dài 1..200.<br>5. Kiểm tra `email` dài 3..254 và có dạng email hợp lệ.<br>6. Kiểm tra `phone` dài 8..20.<br>7. Kiểm tra `termsVersion` dài 1..64.<br>8. Kiểm tra `acceptedTotal >= 0`.<br>9. Hợp lệ → chụp 6 trường vào đơn, `TermsAcceptedAt` lấy từ `dbNow` (không dùng đồng hồ tiến trình).<br>10. Ghi cùng transaction với đơn. |
| Luồng thay thế | A1. `acceptedCurrency` rỗng/thiếu: bỏ qua kiểm tra tiền tệ (client cũ vẫn chạy).<br>A2. `acceptedTotal = 0`: hợp lệ, thường dùng cho sự kiện miễn phí.<br>A3. `buyer` thiếu hoàn toàn: các trường thành chuỗi rỗng → lỗi `Validation`. |
| Luồng ngoại lệ | E1. `termsAccepted = false` → `Validation` "termsAccepted must be true.".<br>E2. `fullName` rỗng hoặc > 200 → `Validation` "buyer.fullName must be 1..200 characters.".<br>E3. `email` rỗng, < 3, > 254, hoặc sai dạng → `Validation` "buyer.email must be a valid email address of 3..254 characters.".<br>E4. `phone` < 8 hoặc > 20 → `Validation` "buyer.phone must be 8..20 characters.".<br>E5. `termsVersion` rỗng hoặc > 64 → `Validation` "termsVersion must be 1..64 characters.".<br>E6. `acceptedTotal < 0` → `Validation` "acceptedTotal must be zero or greater.".<br>E7. Vi phạm CHECK `chk_order_buyer_consent` ở database (chỉ xảy ra nếu tầng ứng dụng bị bỏ qua) → lỗi ghi, rollback. |
| Quy tắc nghiệp vụ | R1. Không tin client: mọi kiểm tra chạy lại ở máy chủ bất kể client đã kiểm.<br>R2. `email` chỉ kiểm dạng tối giản: đúng một dấu `@`, không ở đầu/cuối, không chứa khoảng trắng.<br>R3. Chuỗi được `Trim()` trước khi validate và trước khi tính fingerprint, nên khoảng trắng đầu/cuối không làm lệch idempotency.<br>R4. `TermsAcceptedAt` lấy từ `dbNow` của database để khớp `CreatedAt`.<br>R5. 6 trường buyer/điều khoản là một khối: hoặc đủ và `TermsAccepted = true`, hoặc toàn bộ `NULL`.<br>R6. Thông tin người mua là PII — chỉ lưu trên đơn, không đưa vào các projection công khai. |
| Yêu cầu phi chức năng | P1. Không có endpoint riêng; UC này là bước bắt buộc trong UC11-05.<br>P2. `acceptedTotal` là số nguyên minor unit, so trực tiếp với `BuyerTotalMinor` máy chủ.<br>P3. **Cần xác nhận** nếu cần chính sách lưu trữ/xoá PII người mua — hiện tại mã nguồn không có quy định. |

### 3. Sequence diagram

![Sequence UC11-10 — Nhập thông tin người mua và chấp thuận điều khoản](../../diagrams/sequence/by-usecase/seq-UC11-10.png)

*File nguồn: [seq-UC11-10.drawio](../../diagrams/sequence/by-usecase/seq-UC11-10.drawio) — 8 message.*

### 4. Bảng dữ liệu liên quan

**`orders`** — ghi cùng transaction tạo đơn.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `BuyerFullName` | `varchar(200)` | NULL, 1..200 ký tự |
| `BuyerEmail` | `varchar(254)` | NULL, 3..254 ký tự, dạng email |
| `BuyerPhone` | `varchar(20)` | NULL, 8..20 ký tự |
| `TermsAccepted` | `boolean` | NULL, phải `TRUE` |
| `TermsVersion` | `varchar(64)` | NULL, 1..64 ký tự |
| `TermsAcceptedAt` | `timestamptz` | NULL, lấy từ `dbNow` |

CHECK `chk_order_buyer_consent`:
tất cả 6 cột cùng `NULL`, **hoặc** cả 6 khác `NULL` với `TermsAccepted = TRUE`.

Không có bảng nào khác tham gia; không đọc `fee_policies`, `holds` hay `hold_items` ở bước này.

### 5. Mapping hành động người dùng và database

#### 5.1. POST /api/booking/orders (phần người mua và điều khoản)

- **Method/đường dẫn:** `POST /api/booking/orders` — không có route riêng cho UC11-10.
- **Handler:** `CreateOrderHandler.HandleAsync` → `ValidateBuyer` (dòng 202 của `CreateOrderHandler.cs`, khớp source trong catalog)
- **Quyền truy cập:** `RequireAuthorization()` + `RequireRateLimiting(Write)`.
- **Request (body):** `buyer.fullName`, `buyer.email`, `buyer.phone`, `termsVersion`, `termsAccepted`, `acceptedTotal`.
- **Response:** không có phản hồi riêng — hợp lệ thì tiếp tục UC11-05, không hợp lệ thì trả lỗi `Validation` của UC11-05.
- **Lỗi:** `Validation` với thông điệp tương ứng ở mục 2.

Các bước theo thứ tự:

1. **Trim tại tầng API.**

```csharp
// Tương đương: bước 1
var buyer = new BuyerSnapshot(
    body.Buyer?.FullName?.Trim() ?? string.Empty,
    body.Buyer?.Email?.Trim() ?? string.Empty,
    body.Buyer?.Phone?.Trim() ?? string.Empty,
    body.TermsVersion?.Trim() ?? string.Empty);
```

2. **Kiểm tra điều khoản.**

```csharp
// Tương đương: bước 2
if (!command.TermsAccepted)
    return "termsAccepted must be true.";
```

3. **Kiểm tra họ tên.**

```csharp
// Tương đương: bước 3
if (string.IsNullOrEmpty(buyer.FullName) || buyer.FullName.Length is < 1 or > 200)
    return "buyer.fullName must be 1..200 characters.";
```

4. **Kiểm tra email.**

```csharp
// Tương đương: bước 4
if (string.IsNullOrEmpty(buyer.Email) || buyer.Email.Length is < 3 or > 254 || !LooksLikeEmail(buyer.Email))
    return "buyer.email must be a valid email address of 3..254 characters.";

// LooksLikeEmail
var at = email.IndexOf('@');
return at > 0 && at == email.LastIndexOf('@') && at < email.Length - 1 && email.IndexOf(' ') < 0;
```

5. **Kiểm tra số điện thoại.**

```csharp
// Tương đương: bước 5
if (string.IsNullOrEmpty(buyer.Phone) || buyer.Phone.Length is < 8 or > 20)
    return "buyer.phone must be 8..20 characters.";
```

6. **Kiểm tra phiên bản điều khoản.**

```csharp
// Tương đương: bước 6
if (string.IsNullOrEmpty(buyer.TermsVersion) || buyer.TermsVersion.Length is < 1 or > 64)
    return "termsVersion must be 1..64 characters.";
```

7. **Kiểm tra tổng tiền client gửi.**

```csharp
// Tương đương: bước 7
if (command.AcceptedTotal < 0)
    return "acceptedTotal must be zero or greater.";
```

8. **Chụp vào đơn cùng transaction.**

```csharp
// Tương đương: bước 8
BuyerFullName = command.Buyer.FullName,
BuyerEmail    = command.Buyer.Email,
BuyerPhone    = command.Buyer.Phone,
TermsAccepted = true,
TermsVersion  = command.Buyer.TermsVersion,
TermsAcceptedAt = dbNow,          // NOW() của DB, không dùng DateTime.UtcNow
```

9. **Ràng buộc database xác nhận lại.**

```sql
-- Tương đương: bước 9
ALTER TABLE "orders" ADD CONSTRAINT "chk_order_buyer_consent" CHECK (
     ("BuyerFullName" IS NULL AND "BuyerEmail" IS NULL AND "BuyerPhone" IS NULL
      AND "TermsAccepted" IS NULL AND "TermsVersion" IS NULL AND "TermsAcceptedAt" IS NULL)
  OR ("BuyerFullName" IS NOT NULL AND "BuyerEmail" IS NOT NULL AND "BuyerPhone" IS NOT NULL
      AND "TermsVersion" IS NOT NULL AND "TermsAcceptedAt" IS NOT NULL
      AND "TermsAccepted" IS TRUE));
```

---

## Ghi chú chung

- Cả 5 UC đều nằm dưới `/api/booking` với `RequireAuthorization()`; actor luôn lấy từ
  `ICurrentUserContext`, body không bao giờ mang actor.
- Hai handler ghi (`CreateHoldHandler`, `CreateOrderHandler`) chạy qua
  `PostgresTransactionRetry.ExecuteInFreshScopeAsync`: retry **toàn bộ** scope mới khi gặp
  `40P01` (deadlock) hoặc `40001` (serialization failure), tối đa 3 lần, mỗi lần chậm
  `Random(20..120)ms × (retry + 1)`; hết lượt thì ném ra ngoài. Vì vậy delegate **không được**
  gọi payment gateway hay thực hiện side effect ngoài — chỉ ghi outbox rồi dispatch sau commit.
- Idempotency dùng chung `BookingIdempotencyStore`: hai scope tách biệt (`holds:create`,
  `orders:create`), `KeyHash` là SHA-256 hex 64 ký tự của idempotency key, retention 24 giờ,
  UNIQUE `(Scope, ActorId, KeyHash)`, và advisory lock try-only để hai request cùng key không
  cùng lúc đi qua.
- Các câu SQL là **tương đương/minh hoạ** lấy từ mã nguồn, không phải SQL ghi lại từ runtime.
  Phần EF Core được diễn đạt bằng LINQ/lambda tương ứng.
- Ràng buộc FK thật đã kiểm tra trên database: `hold_items.HoldId → holds(Id)`,
  `orders.HoldId → holds(Id)` (RESTRICT), `order_items.OrderId → orders(Id)`,
  `order_item_seat_allocations.OrderItemId → order_items(Id)`, `orders.FeePolicyId → fee_policies(Id)`.
- `holds.ShowId`, `hold_items.InventoryUnitId`, `hold_items.BucketId`, `order_items.TicketTypeId`,
  `order_item_seat_allocations.InventoryUnitId/SectionId/MapVersionId` là tham chiếu mềm
  (không có FK) — đã kiểm tra trong database thật.
- Những chỗ chưa đủ căn cứ đã được đánh dấu **Cần xác nhận** thay vì suy diễn.