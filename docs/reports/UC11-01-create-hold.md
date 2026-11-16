# UC11-01 — Giữ chỗ ghế / vé GA

## 1. Tóm tắt chức năng

Người mua đã đăng nhập tạo một hold cho ghế cụ thể, vé GA hoặc cả hai. Backend kiểm tra show, hạng vé, giới hạn mua và inventory; giữ chỗ trong Inventory rồi ghi hold và các item trong Booking. Một cross-module transaction bao toàn bộ thay đổi; idempotency key hỗ trợ replay an toàn, còn thông báo ghế được gửi sau commit.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC11-01 |
| Name | Giữ chỗ ghế / vé GA |
| Description | Tạo hold có thời hạn cho ghế và/hoặc số lượng vé GA. |
| Actors | Người mua vé đã đăng nhập. |
| Priority | Must have |
| Trigger | POST /api/booking/holds |
| Preconditions | Authenticated; có Idempotency-Key hợp lệ; show và ticket type còn được bán. |
| Postconditions | Hold Active và inventory được giữ; expiry sau 15 phút theo giờ DB; idempotency record Completed. |
| Basic flow | Validate body → chuẩn hóa lựa chọn/fingerprint → mở transaction → idempotency check → kiểm tra giới hạn và Catalog → giữ ghế/GA → ghi hold/items → hoàn tất idempotency → commit → notify ghế. |
| Alternative flow | Cùng key và fingerprint trả lại hold cũ; GA cùng bucket được gộp trước khi giữ. |
| Exception flow | 400 input/ghế trùng/quota từng hạng; 401 chưa đăng nhập; 409 inventory, giới hạn, idempotency hoặc trạng thái bán; lỗi ghi dữ liệu rollback toàn transaction. |
| Business rules | Tối đa 1 hold đang hiệu lực và 10 vé mỗi actor/show; số lượng mỗi ticket type phải nằm trong min/max; ghế phải thuộc show; mỗi item trỏ tới đúng một ghế hoặc bucket. |
| Non-functional requirements | Advisory lock theo actor/show và idempotency key; lock ghế theo ID tăng dần; all-or-nothing; notification ghế không làm đảo kết quả đã commit. |

## 3. Sequence diagram

![UC11-01 — Giữ chỗ ghế / vé GA](../diagrams/sequence/by-usecase/seq-UC11-01.png)

File chỉnh sửa: [seq-UC11-01.drawio](../diagrams/sequence/by-usecase/seq-UC11-01.drawio).

## 4. Bảng dữ liệu liên quan

### public.holds — hold thuộc actor và show

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK |
| ShowId | uuid | NOT NULL; ID tham chiếu lỏng tới Catalog show, không có FK liên module |
| ActorId | uuid | NOT NULL; ID người dùng từ Identity, không có FK liên module |
| Status | varchar(32) | NOT NULL; HoldStatus lưu dạng string |
| ExpiresAt | timestamptz | NOT NULL |
| IdempotencyKey | varchar(255) NULL | Key request gốc nếu có |
| CreatedAt | timestamptz | NOT NULL |
| Indexes | — | ExpiresAt partial khi Status=Active; (ShowId), (ActorId, ShowId), (ActorId, ShowId, ExpiresAt) partial khi Active |

### public.hold_items — lựa chọn ghế hoặc GA

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK |
| HoldId | uuid | NOT NULL; FK holds(Id) ON DELETE CASCADE |
| InventoryUnitId | uuid NULL | ID tham chiếu lỏng tới Inventory unit |
| BucketId | uuid NULL | ID tham chiếu lỏng tới Inventory bucket |
| Quantity | integer | NOT NULL; ghế ghi 1, GA ghi số lượng |
| SelectionOrdinal | integer NULL | Thứ tự chọn ghế; unique partial theo (HoldId, SelectionOrdinal) khi khác NULL |
| Check / index | — | chk_hold_item_target yêu cầu đúng một trong InventoryUnitId/BucketId; unique partial (HoldId, BucketId) khi BucketId khác NULL |

### public.booking_idempotency_records — chống tạo hold lặp

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK |
| Scope | varchar(100) | NOT NULL; giá trị holds:create |
| ActorId | uuid | NOT NULL; không có FK liên module |
| KeyHash | varchar(64) | NOT NULL; SHA-256 của Idempotency-Key |
| RequestFingerprint | varchar(128) | NOT NULL; fingerprint server canonicalize |
| Status | varchar(32) | NOT NULL; Processing/Completed |
| ResourceId | uuid NULL | HoldId đã tạo |
| ResponseStatus | integer NULL | HTTP status đã ghi cho resource |
| CreatedAt, ExpiresAt | timestamptz | NOT NULL; retention 24 giờ do service áp dụng |
| Indexes | — | UNIQUE (Scope, ActorId, KeyHash); index ExpiresAt |

### public.inventory_units — ghế cụ thể

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK |
| ShowId, TicketTypeId, SeatDefinitionId | uuid | NOT NULL; các ID Catalog/MapDefinition không có FK liên module |
| RowLabel, SeatNumber | varchar(50) | NOT NULL; snapshot từ seat definition |
| Status | varchar(32) | NOT NULL; trạng thái InventoryUnitStatus lưu dạng string |
| ActiveHoldId | uuid NULL | ID hold Booking, không có FK liên module |
| HoldExpiresAt, SoldAt | timestamptz NULL | Deadline hold và thời điểm bán |
| Version | bigint | concurrency token; tăng khi trạng thái đổi |
| Check / indexes | — | chk_inventory_unit_hold_state đồng bộ Held với ActiveHoldId/HoldExpiresAt; index (ShowId, Status), partial HoldExpiresAt khi Held, UNIQUE (ShowId, SeatDefinitionId) |

### public.inventory_buckets và public.inventory_bucket_holds — sức chứa GA

| Bảng / cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| inventory_buckets.Id | uuid | PK |
| inventory_buckets.ShowId, TicketTypeId | uuid | NOT NULL; ID liên module, không có FK vật lý |
| inventory_buckets.SellableCapacity, SoldQuantity, HeldQuantity | integer | NOT NULL; check nonnegative và HeldQuantity + SoldQuantity <= SellableCapacity |
| inventory_buckets.Version | bigint | NOT NULL, DEFAULT 0; tăng khi counter đổi; UNIQUE TicketTypeId |
| inventory_bucket_holds.Id | uuid | PK; DEFAULT gen_random_uuid() |
| inventory_bucket_holds.HoldId, BucketId | uuid | NOT NULL; tham chiếu lỏng tới Booking hold và inventory_buckets |
| inventory_bucket_holds.Quantity | integer | NOT NULL; CHECK > 0 |
| inventory_bucket_holds.ExpiresAt, CreatedAt | timestamptz | NOT NULL; CreatedAt DEFAULT now() |
| inventory_bucket_holds.Released | boolean | NOT NULL; true sau khi release/sell |
| inventory_bucket_holds.SoldAt | timestamptz NULL | Thời điểm chuyển sang sold |
| Indexes | — | Partial UNIQUE (HoldId, BucketId), ExpiresAt và BucketId khi Released=false |

### Catalog read qua contract

| Bảng / cột được đọc | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| ticket_types.Id | uuid | PK |
| ticket_types.ShowId | uuid | NOT NULL; FK shows(Id) ON DELETE CASCADE |
| ticket_types.SeatMapSectionId | uuid NULL | MapDefinition reference lỏng |
| ticket_types.Name | varchar(200) | NOT NULL |
| ticket_types.Price | numeric(18,2) | Giá hạng vé |
| ticket_types.Capacity, MinPerOrder, MaxPerOrder | integer | Capacity và giới hạn mỗi lần mua |
| ticket_types.Description | varchar(1000) NULL | Mô tả |
| ticket_types.ImageMediaId | uuid NULL | Media reference lỏng |
| ticket_types.SaleStartAt, SaleEndAt | timestamptz | Sale window |
| ticket_types.Status | varchar(32) | TicketTypeStatus string |
| ticket_types.CreatedAt, UpdatedAt | timestamptz | Thời điểm tạo/cập nhật |
| ticket_types.Revision | integer | DEFAULT 1 |
| Indexes / keys | — | Index ShowId/SeatMapSectionId; partial (ShowId, SeatMapSectionId) khi section khác NULL; alternate key (Id, ShowId) |
| ticket_type_seat_allocations.ShowId, TicketTypeId, SeatDefinitionId | uuid | Composite PK (ShowId, SeatDefinitionId); FK (TicketTypeId, ShowId) tới ticket_types(Id, ShowId) ON DELETE CASCADE; index TicketTypeId; seat definition không có FK liên module |
| shows.Id | uuid | PK |
| shows.EventId | uuid | NOT NULL; FK events(Id) ON DELETE CASCADE |
| shows.Status | varchar(32) | Status string, dùng kiểm tra show có thể mua |
| shows.StartAt | timestamptz | Dùng trong catalog snapshot |
| shows.Indexes | — | EventId, (EventId, StartAt), MapVersionId |
| events.Id | uuid | PK |
| events.Title | varchar(300) | NOT NULL; tên event snapshot |
| events.Status | varchar(32) | Status string, dùng accessibility check |
| events.Currency | varchar(10) | NOT NULL, DEFAULT USD |
| events.VenueId | uuid NULL | ID venue dùng để join; tính FK không được xác nhận ở mapping này |
| venues.Id | uuid | PK |
| venues.Name | varchar(300) | NOT NULL |
| venues.Province, District, Ward | varchar(100) NULL | Thành phần địa chỉ snapshot |
| venues.AddressDetail | varchar(500) NULL | Địa chỉ chi tiết |

`CatalogTicketTypeReader` query load entity ticket_types và join shows/events/venues; navigation SeatAllocations được AutoInclude. `InventoryItemMetadataReader` project inventory_units(Id, ShowId, TicketTypeId, RowLabel, SeatNumber) và inventory_buckets(Id, ShowId, TicketTypeId). Các truy vấn này là cross-module reads, không phải FK từ Booking.

Quan hệ vật lý trong Booking: holds 1:N hold_items; Inventory IDs, ShowId, ActorId, TicketTypeId và BucketId là tham chiếu liên module không có FK.

## 5. Mapping hành động người dùng và database

### 5.1 Tạo hold → POST /api/booking/holds

- Handler: `BookingPublicEndpoints.CreateHoldAsync` → `CreateHoldHandler.HandleAsync`.
- Access: group `/api/booking` yêu cầu authenticated session; actor lấy từ `ICurrentUserContext`. Write rate limit theo actor và IP.
- Request: header `Idempotency-Key` 1–255 ký tự; body `{ showId, seats: [{ inventoryUnitId }], gaItems: [{ bucketId, quantity }] }`. Phải có ít nhất một lựa chọn; UUID không rỗng; quantity GA dương.
- Response: 201 `CreateHoldResponse { holdId, expiresAt, serverTime }`; replay cùng key/fingerprint trả 200 cùng resource.
- Errors: 400 JSON/body/header/duplicate seat/quantity; 401 thiếu actor; 409 InventoryUnavailable, ActiveHoldExists, PendingOrderExists, OrderQuantityOutOfRange, TicketTypeNotActive, IdempotencyKeyReused hoặc ConcurrentModification.
- Đọc/ghi theo thứ tự: BEGIN và lấy dbNow → advisory lock idempotency → đọc booking_idempotency_records; nếu retry thì đọc holds theo Id + ActorId → advisory xact lock theo actor/show → aggregate holds/hold_items/orders trong cùng actor/show → đọc Catalog show/ticket type và Inventory metadata → UPDATE inventory_units, inventory_buckets; INSERT inventory_bucket_holds → INSERT holds/hold_items → UPDATE idempotency record Completed.

~~~sql
-- Idempotency lock và trạng thái request nằm trong transaction hiện tại.
SELECT pg_try_advisory_xact_lock(hashtext(@scope_actor_key)::bigint);
SELECT "Id", "Status", "ResourceId", "RequestFingerprint", "ExpiresAt"
FROM "booking_idempotency_records"
WHERE "Scope" = 'holds:create' AND "ActorId" = @actorId AND "KeyHash" = @keyHash;

-- Ghế chỉ nhận khi Available hoặc hold cũ đã hết hạn.
UPDATE "inventory_units"
SET "Status"='Held', "ActiveHoldId"=@holdId, "HoldExpiresAt"=@expiresAt,
    "Version"="Version"+1
WHERE "ShowId"=@showId AND "Id"=@unitId
  AND ("Status"='Available' OR ("Status"='Held' AND "HoldExpiresAt"<=@dbNow));

INSERT INTO "holds" ("Id","ShowId","ActorId","Status","ExpiresAt","IdempotencyKey","CreatedAt")
VALUES (@holdId,@showId,@actorId,'Active',@expiresAt,@key,@dbNow);
INSERT INTO "hold_items" ("Id","HoldId","InventoryUnitId","BucketId","Quantity","SelectionOrdinal")
VALUES (@itemId,@holdId,@unitId,NULL,1,@ordinal);
~~~

- Transaction/lock/rollback: `ICrossModuleUnitOfWork` enlist Booking và Inventory trên cùng PostgreSQL transaction. GA ghi counter và inventory_bucket_holds atomically; failure ở bất kỳ item nào rollback mọi seat/GA/hold/idempotency writes. Hold TTL = dbNow + 15 phút. Ghế notify chạy sau commit; lỗi notify được log và không biến commit thành request failure.
