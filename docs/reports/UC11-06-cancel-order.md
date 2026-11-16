# UC11-06 — Hủy đơn chưa thanh toán

## 1. Tóm tắt chức năng

Người mua hủy order của chính mình khi đơn còn PendingPayment. API tìm order trong owner scope, sau đó handler khóa order rồi hold, đặt order thành Expired, release inventory và đặt hold thành Cancelled trong cùng transaction. Dù nghiệp vụ gọi là hủy đơn, trạng thái order lưu trong database là Expired; đơn đã thanh toán hoặc hold đã chuyển đổi không bị đảo ngược.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC11-06 |
| Name | Hủy đơn chưa thanh toán |
| Description | Hủy checkout đang chờ thanh toán và release inventory thuộc hold. |
| Actors | Người mua vé đã đăng nhập. |
| Priority | Must have |
| Trigger | POST /api/booking/orders/{id:guid}/cancel |
| Preconditions | Authenticated; order thuộc actor và chưa Paid/settled. |
| Postconditions | Order Expired; hold Cancelled; inventory release đúng một lần nếu có thể cancel. |
| Basic flow | Owner-scoped read order → BEGIN → lock order → lock hold → validate status → set order Expired → release ghế/GA → set hold Cancelled → COMMIT. |
| Alternative flow | Đơn/hold đã hết hạn hoặc đã bị hủy: trả trạng thái hết hiệu lực mà không release lần hai. |
| Exception flow | 401; 404 order không tồn tại/không thuộc actor; 409 order đã Paid/RefundPending/Refunded/LateSuccessRefundPending hoặc hold Converted; lỗi persistence rollback. |
| Business rules | PendingPayment hết hạn được chuyển Expired; trạng thái hủy của order dùng OrderStatus.Expired, không có Cancelled. |
| Non-functional requirements | Lock order trước hold như payment settlement; lock inventory theo thứ tự ổn định; owner scope không để lộ order actor khác. |

## 3. Sequence diagram

![UC11-06 — Hủy đơn chưa thanh toán](../diagrams/sequence/by-usecase/seq-UC11-06.png)

File chỉnh sửa: [seq-UC11-06.drawio](../diagrams/sequence/by-usecase/seq-UC11-06.drawio).

## 4. Bảng dữ liệu liên quan

### public.orders — full entity được load; Status có thể đổi

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK |
| HoldId | uuid | NOT NULL, UNIQUE; FK holds(Id) ON DELETE RESTRICT |
| ActorId | uuid | NOT NULL; Identity ID, không có FK liên module |
| Status | varchar(32) | NOT NULL; CHECK PendingPayment/Paid/Expired/LateSuccessRefundPending/Refunded/RefundPending; update sang Expired khi cancel |
| AmountMinor, TicketSubtotalMinor, PlatformFeeMinor, PlatformFeeRefundedMinor, VatOnFeeMinor, BuyerTotalMinor | bigint | NOT NULL; financial snapshot CHECK |
| Currency | varchar(10) | NOT NULL, DEFAULT VND |
| FeeBearer | varchar(24) | NOT NULL |
| FeePolicyId | uuid | NOT NULL; FK fee_policies(Id) ON DELETE RESTRICT |
| FeePolicyVersion | integer | NOT NULL |
| FeeCalculationParametersJson, RefundFeeRulesJson | jsonb NULL | Financial snapshots |
| FeeRoundingMode | varchar(24) NULL | Rounding snapshot |
| OrganizerPayableMinor | bigint NULL | Giá trị payout |
| PayoutStatus | varchar(32) NULL | Trạng thái payout |
| PayoutReconciledAt, PayoutScheduledAt, PayoutConfirmedAt | timestamptz NULL | Mốc payout |
| PayoutReconciledBy, PayoutScheduledBy, PayoutConfirmedBy | uuid NULL | Actor IDs, không có FK liên module |
| PayoutReference | varchar(200) NULL | Check bắt buộc khi payout confirmed |
| ExpiresAt, CreatedAt | timestamptz | NOT NULL |
| PaidAt, ShowStartAt | timestamptz NULL | Mốc paid và catalog snapshot |
| EventName | varchar(300) NULL | Snapshot Catalog |
| VenueName | varchar(200) NULL | Snapshot Catalog |
| VenueAddress | varchar(1000) NULL | Snapshot Catalog |
| BuyerFullName | varchar(200) NULL | Buyer PII snapshot |
| BuyerEmail | varchar(254) NULL | Buyer PII snapshot |
| BuyerPhone | varchar(20) NULL | Buyer PII snapshot |
| TermsAccepted | boolean NULL | Consent snapshot |
| TermsVersion | varchar(64) NULL | Consent snapshot |
| TermsAcceptedAt | timestamptz NULL | Consent snapshot |
| Checks / indexes | — | Financial/status/payout/buyer-consent CHECKs; UNIQUE HoldId |

### public.order_items, public.holds và public.hold_items — full entities

| Bảng / cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| order_items.Id | uuid | PK |
| order_items.OrderId | uuid | NOT NULL; FK orders(Id) ON DELETE CASCADE |
| order_items.TicketTypeId | uuid | NOT NULL; Catalog reference lỏng |
| order_items.TicketTypeName | varchar(200) NULL | Snapshot tên hạng vé |
| order_items.UnitPriceMinor | bigint | NOT NULL; CHECK >= 0 |
| order_items.Quantity | integer | NOT NULL; CHECK > 0 |
| holds.Id | uuid | PK |
| holds.ShowId, ActorId | uuid | NOT NULL; ID liên module |
| holds.Status | varchar(32) | NOT NULL; HoldStatus string; có thể đặt Cancelled |
| holds.ExpiresAt | timestamptz | NOT NULL |
| holds.IdempotencyKey | varchar(255) NULL | Key tạo hold |
| holds.CreatedAt | timestamptz | NOT NULL |
| hold_items.Id | uuid | PK |
| hold_items.HoldId | uuid | NOT NULL; FK holds(Id) ON DELETE CASCADE |
| hold_items.InventoryUnitId, BucketId | uuid NULL | Inventory references lỏng; CHECK đúng một target |
| hold_items.Quantity | integer | NOT NULL |
| hold_items.SelectionOrdinal | integer NULL | Ordinal ghế; unique partial theo hold/ordinal |

### Inventory release tables

| Bảng / cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| inventory_units.Id | uuid | PK; ghế được release |
| inventory_units.ShowId, TicketTypeId, SeatDefinitionId | uuid | NOT NULL; Catalog/MapDefinition IDs không có FK liên module |
| inventory_units.RowLabel, SeatNumber | varchar(50) | NOT NULL; seat snapshot |
| inventory_units.Status | varchar(32) | NOT NULL; release đặt Available |
| inventory_units.ActiveHoldId | uuid NULL | Booking ID lỏng; release đặt NULL |
| inventory_units.HoldExpiresAt, SoldAt | timestamptz NULL | Deadline hold và thời điểm sold; release clear deadline |
| inventory_units.Version | bigint | Concurrency token; tăng khi release |
| inventory_units.Check / indexes | — | Held cần ActiveHoldId+HoldExpiresAt; index (ShowId,Status), partial HoldExpiresAt khi Held, UNIQUE (ShowId,SeatDefinitionId) |
| inventory_bucket_holds.Id | uuid | PK; DEFAULT gen_random_uuid() |
| inventory_bucket_holds.HoldId, BucketId | uuid | NOT NULL; tham chiếu lỏng, không FK liên module |
| inventory_bucket_holds.Quantity | integer | NOT NULL; CHECK >0 |
| inventory_bucket_holds.ExpiresAt, CreatedAt | timestamptz | NOT NULL; CreatedAt DEFAULT now() |
| inventory_bucket_holds.Released | boolean | NOT NULL; chỉ allocation chưa release bị trừ |
| inventory_bucket_holds.SoldAt | timestamptz NULL | Thời điểm chuyển sold |
| inventory_bucket_holds.Indexes | — | Partial UNIQUE (HoldId,BucketId), partial indexes ExpiresAt/BucketId khi Released=false |
| inventory_buckets.Id | uuid | PK |
| inventory_buckets.ShowId, TicketTypeId | uuid | NOT NULL; Catalog IDs không có FK liên module |
| inventory_buckets.SellableCapacity, SoldQuantity, HeldQuantity | integer | NOT NULL; CHECK không âm và Held+Sold<=Capacity |
| inventory_buckets.Version | bigint | NOT NULL DEFAULT 0; tăng khi counter thay đổi |
| inventory_buckets.Indexes | — | UNIQUE TicketTypeId |

Quan hệ vật lý: orders.HoldId FK holds; order_items.OrderId FK orders; hold_items.HoldId FK holds. Inventory HoldId/BucketId/ActiveHoldId không có FK liên module.

## 5. Mapping hành động người dùng và database

### 5.1 Hủy order → POST /api/booking/orders/{id:guid}/cancel

- Handler: `BookingPublicEndpoints.CancelOrderAsync` → owner-scoped `BookingQueries.GetOrderAsync` → `CancelHoldHandler.CancelPendingOrderAsync`.
- Access: authenticated session; actor từ `ICurrentUserContext`; write rate limit.
- Request: route `{id}` là OrderId UUID; không có body.
- Response: 200 `{ orderId, status: "Expired" }`.
- Errors: 401; 404 không tồn tại/không thuộc actor; 409 OrderAlreadyCreated nếu order còn payable/đã settled hoặc hold Converted.
- Đọc/ghi theo thứ tự: SELECT order + order_items WHERE Id=@orderId AND ActorId=@actorId → BEGIN → SELECT orders theo HoldId FOR UPDATE → SELECT holds theo Id + ActorId FOR UPDATE → load hold_items → nếu PendingPayment quá deadline thì đổi Status thành Expired; nếu còn được cancel thì release inventory, ghi order Expired và hold Cancelled.

~~~sql
-- Read đầu route là owner-scoped; handler khóa theo thứ tự order rồi hold.
SELECT * FROM "orders" WHERE "Id"=@orderId AND "ActorId"=@actorId;
SELECT "Id" FROM "orders" WHERE "HoldId"=@holdId FOR UPDATE;
SELECT "Id" FROM "holds" WHERE "Id"=@holdId AND "ActorId"=@actorId FOR UPDATE;
UPDATE "orders" SET "Status"='Expired' WHERE "HoldId"=@holdId;
-- Release inventory_units/inventory_bucket_holds + decrement inventory_buckets;
UPDATE "holds" SET "Status"='Cancelled' WHERE "Id"=@holdId;
~~~

- Transaction/lock/rollback: status order, release inventory và hold status cùng cross-module UoW transaction. Nếu lỗi trước COMMIT rollback tất cả. Nếu order/hold đã hết hạn, không release lần hai; endpoint vẫn trả trạng thái order Expired.
