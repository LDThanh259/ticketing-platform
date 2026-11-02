# UC27-05 — Chốt hold trực tiếp qua API vận hành nội bộ

## 1. Tóm tắt chức năng

Quản trị viên/vận hành chốt trực tiếp một hold còn hiệu lực qua endpoint nội bộ, phục vụ xử lý thủ công hoặc thanh toán offline. Backend kiểm tra hold và trạng thái show, chuyển Inventory Held→Sold rồi cập nhật Hold Active→Converted trong cùng cross-module transaction. API không tạo order hoặc ticket; audit hiện tại là application log có actor, IP, hold và kết quả.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC27-05 |
| Name | Chốt hold trực tiếp qua API vận hành nội bộ |
| Description | Chuyển inventory đang được giữ sang Sold và hold sang Converted qua endpoint vận hành. |
| Actors | Quản trị viên / vận hành. |
| Priority | Must have |
| Trigger | POST /internal/holds/{holdId:guid}/confirm |
| Preconditions | Authenticated user có policy Admin; hold Active và chưa hết hạn; show còn Scheduled/Ongoing thuộc event Published; inventory vẫn thuộc hold. |
| Postconditions | Inventory ghế/GA chuyển Sold; hold Converted; transaction commit; log kết quả chứa actor/IP. |
| Basic flow | Resolve actor/IP → BEGIN/dbNow → load hold/items → kiểm tra Active/deadline/show → lock và validate inventory → chuyển inventory sang Sold → update hold Converted → COMMIT → log thành công. |
| Alternative flow | Không có. |
| Exception flow | 401 chưa đăng nhập; 403 không có Admin policy; 404 hold không tồn tại; 409 hold inactive/expired, show unavailable hoặc inventory conflict; lỗi khác rollback và propagate. |
| Business rules | Chỉ hold Active, chưa hết hạn mới được chốt; GA hold được đánh dấu Released và SoldAt để expiry sweep không trừ lại; endpoint legacy không thay checkout/payment flow. |
| Non-functional requirements | Rate limit theo actor và IP; Held→Sold cùng Hold→Converted trong một transaction; deployment phải chặn truy cập /internal từ ngoài mạng được phép. |

## 3. Sequence diagram

![UC27-05 — Chốt hold trực tiếp qua API vận hành nội bộ](../diagrams/sequence/by-usecase/seq-UC27-05.png)

File chỉnh sửa: [seq-UC27-05.drawio](../diagrams/sequence/by-usecase/seq-UC27-05.drawio).

## 4. Bảng dữ liệu liên quan

### public.holds và public.hold_items — full entities được đọc; Status hold được cập nhật

| Bảng / cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| holds.Id | uuid | PK |
| holds.ShowId, ActorId | uuid | NOT NULL; ID Catalog/Identity, không có FK liên module |
| holds.Status | varchar(32) | NOT NULL; HoldStatus string; update thành Converted |
| holds.ExpiresAt | timestamptz | NOT NULL |
| holds.IdempotencyKey | varchar(255) NULL | Key tạo hold |
| holds.CreatedAt | timestamptz | NOT NULL |
| hold_items.Id | uuid | PK |
| hold_items.HoldId | uuid | NOT NULL; FK holds(Id) ON DELETE CASCADE |
| hold_items.InventoryUnitId, BucketId | uuid NULL | Tham chiếu lỏng Inventory; CHECK đúng một target |
| hold_items.Quantity | integer | NOT NULL |
| hold_items.SelectionOrdinal | integer NULL | Thứ tự ghế; unique partial theo hold/ordinal |

### public.inventory_units — ghế chuyển Held sang Sold

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK; MarkSold khóa các ID này FOR UPDATE |
| ShowId, TicketTypeId, SeatDefinitionId | uuid | NOT NULL; tham chiếu Catalog/MapDefinition không có FK liên module |
| RowLabel, SeatNumber | varchar(50) | NOT NULL; seat snapshot |
| Status | varchar(32) | NOT NULL; update Sold |
| ActiveHoldId | uuid NULL | ID hold; clear khi sold |
| HoldExpiresAt | timestamptz NULL | Phải > dbNow; clear khi sold |
| SoldAt | timestamptz NULL | Ghi dbNow |
| Version | bigint | concurrency token; tăng khi sold |
| Check / indexes | — | Held yêu cầu active hold/deadline; index (ShowId, Status), partial HoldExpiresAt khi Held, UNIQUE (ShowId, SeatDefinitionId) |

### public.inventory_bucket_holds và public.inventory_buckets — GA chuyển HeldQuantity sang SoldQuantity

| Bảng / cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| inventory_bucket_holds.Id | uuid | PK; DEFAULT gen_random_uuid() |
| inventory_bucket_holds.HoldId, BucketId | uuid | NOT NULL; tham chiếu lỏng, không FK tới Booking hold/bucket |
| inventory_bucket_holds.Quantity | integer | NOT NULL; CHECK > 0 |
| inventory_bucket_holds.ExpiresAt, CreatedAt | timestamptz | NOT NULL; CreatedAt DEFAULT now() |
| inventory_bucket_holds.Released | boolean | NOT NULL; update true khi sold |
| inventory_bucket_holds.SoldAt | timestamptz NULL | Ghi dbNow |
| inventory_bucket_holds.Indexes | — | Partial UNIQUE (HoldId, BucketId), ExpiresAt và BucketId khi Released=false |
| inventory_buckets.Id | uuid | PK |
| inventory_buckets.ShowId, TicketTypeId | uuid | NOT NULL; Catalog references lỏng |
| inventory_buckets.SellableCapacity, SoldQuantity, HeldQuantity | integer | NOT NULL; CHECK nonnegative và HeldQuantity+SoldQuantity<=SellableCapacity |
| inventory_buckets.Version | bigint | NOT NULL, DEFAULT 0; tăng khi counter đổi; UNIQUE TicketTypeId |

### Catalog availability read

| Bảng / cột được đọc | Kiểu | Mục đích và ràng buộc |
|---|---|---|
| shows.Id | uuid | PK; show đang được xác nhận |
| shows.EventId | uuid | NOT NULL; FK events(Id) ON DELETE CASCADE |
| shows.Status | varchar(32) | Trạng thái; chỉ Scheduled/Ongoing được chốt |
| events.Id | uuid | PK event |
| events.Status | varchar(32) | Trạng thái; phải Published |

Đọc qua `IShowAccessibilityChecker`, không ghi Catalog.

Quan hệ vật lý: holds 1:N hold_items. HoldId/BucketId trên Inventory và ShowId/ActorId trên Booking là tham chiếu liên module không có FK.

## 5. Mapping hành động người dùng và database

### 5.1 Chốt hold nội bộ → POST /internal/holds/{holdId:guid}/confirm

- Handler: lambda trong `BookingInternalEndpoints.MapBookingInternalEndpoints` → `IInventoryReservationService.MarkSoldAsync`.
- Access: policy `Admin`; rate limit 20 request/phút theo actor và 120 request/giờ theo IP.
- Request: route `{holdId}` là UUID; actor lấy từ `ICurrentUserContext`; IP lấy từ connection context.
- Response: 200 `{ holdId, status: "Converted", confirmedAt }`.
- Errors: 401 `unauthenticated`; 403 policy; 404 `hold_not_found`; 409 `hold_not_active`, `hold_expired`, `show_unavailable`, `hold_inventory_conflict`.
- Đọc/ghi theo thứ tự: BEGIN/dbNow → SELECT holds + hold_items → SELECT show/event trạng thái qua Catalog contract → SELECT inventory_units theo expected IDs FOR UPDATE và xác nhận còn Held bởi hold, chưa hết hạn → SELECT inventory_bucket_holds Released=false FOR UPDATE → UPDATE inventory_units Sold/clear active hold/set SoldAt/increment Version → UPDATE inventory_bucket_holds Released=true/SoldAt → UPDATE inventory_buckets HeldQuantity giảm, SoldQuantity tăng, Version tăng → UPDATE holds.Status=Converted → COMMIT. Không ghi orders, tickets hoặc audit_logs.

~~~sql
SELECT * FROM "holds" WHERE "Id"=@holdId;
SELECT "Id" FROM "inventory_units"
WHERE "Id" = ANY(@unitIds) ORDER BY "Id" FOR UPDATE;
UPDATE "inventory_units"
SET "Status"='Sold', "SoldAt"=@dbNow, "ActiveHoldId"=NULL,
    "HoldExpiresAt"=NULL, "Version"="Version"+1
WHERE "Id"=ANY(@unitIds) AND "ActiveHoldId"=@holdId AND "Status"='Held';
-- GA: đánh dấu inventory_bucket_holds Released/SoldAt, rồi chuyển counter
-- inventory_buckets.HeldQuantity sang SoldQuantity theo quantity của hold.
UPDATE "holds" SET "Status"='Converted' WHERE "Id"=@holdId;
~~~

- Transaction/lock/rollback: InventoryDbContext được enlist vào UoW Booking. Ghế được khóa theo ID tăng dần; GA allocation và bucket được khóa theo BucketId/Id. Inventory mismatch ném InvalidOperationException, handler rollback và trả 409; mọi thay đổi hold/inventory rollback cùng nhau. Thành công chỉ ghi application log, không ghi audit table.
