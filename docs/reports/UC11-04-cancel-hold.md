# UC11-04 — Hủy giữ chỗ

## 1. Tóm tắt chức năng

Người mua hủy hold của mình. Handler khóa order trước hold theo thứ tự settlement, kiểm tra trạng thái trong transaction rồi chỉ release inventory khi hold còn Active và chưa hết hạn. Hold đã hủy/đã hết hạn trả trạng thái hiện tại mà không release lần hai; hold đã chuyển đổi hoặc gắn với order còn hiệu lực trả conflict.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC11-04 |
| Name | Hủy giữ chỗ |
| Description | Đánh dấu hold của actor là Cancelled và trả inventory một lần nếu hold còn hiệu lực. |
| Actors | Người mua vé đã đăng nhập. |
| Priority | Must have |
| Trigger | DELETE /api/booking/holds/{id:guid} |
| Preconditions | Authenticated session; hold thuộc actor hiện tại. |
| Postconditions | Hold Cancelled hoặc trả effective current status; nếu cancel active hold thì ghế/GA được release trong cùng transaction. |
| Basic flow | BEGIN → lock order → lock owner-scoped hold → đọc hold/items/order → kiểm tra trạng thái/deadline → release inventory nếu Active → update hold → COMMIT. |
| Alternative flow | Hold Cancelled hoặc đã hết hạn: trả 200 status hiện hành, không release lặp. |
| Exception flow | 401 actor thiếu; 404 không tồn tại/không thuộc actor; 409 order đã thanh toán/đang còn hiệu lực hoặc hold đã Converted; lỗi persistence rollback. |
| Business rules | Expiry sweep sở hữu release hold hết hạn; cancel không release khi ExpiresAt<=dbNow để tránh double-release. |
| Non-functional requirements | Khóa theo thứ tự order → hold → seat IDs/bucket IDs tăng dần; hai DELETE đồng thời chỉ release một lần. |

## 3. Sequence diagram

![UC11-04 — Hủy giữ chỗ](../diagrams/sequence/by-usecase/seq-UC11-04.png)

File chỉnh sửa: [seq-UC11-04.drawio](../diagrams/sequence/by-usecase/seq-UC11-04.drawio).

## 4. Bảng dữ liệu liên quan

### public.holds và public.hold_items — full entities

| Bảng / cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| holds.Id | uuid | PK |
| holds.ShowId, ActorId | uuid | NOT NULL; tham chiếu lỏng liên module |
| holds.Status | varchar(32) | NOT NULL; HoldStatus string; status được update khi cancel/expire |
| holds.ExpiresAt | timestamptz | NOT NULL |
| holds.IdempotencyKey | varchar(255) NULL | Key tạo hold |
| holds.CreatedAt | timestamptz | NOT NULL |
| hold_items.Id | uuid | PK |
| hold_items.HoldId | uuid | NOT NULL; FK holds(Id) ON DELETE CASCADE |
| hold_items.InventoryUnitId, BucketId | uuid NULL | Tham chiếu lỏng Inventory; CHECK đúng một target |
| hold_items.Quantity | integer | NOT NULL |
| hold_items.SelectionOrdinal | integer NULL | Thứ tự lựa chọn ghế; unique partial theo hold/ordinal |

### public.orders — full entity khi có order liên quan

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK |
| HoldId | uuid | NOT NULL, UNIQUE; FK holds(Id) ON DELETE RESTRICT |
| ActorId | uuid | NOT NULL; Identity ID, không có FK liên module |
| Status | varchar(32) | NOT NULL; CHECK tập trạng thái order |
| AmountMinor | bigint | NOT NULL; CHECK >=0 |
| Currency | varchar(10) | NOT NULL; currency order |
| TicketSubtotalMinor, PlatformFeeMinor, PlatformFeeRefundedMinor, VatOnFeeMinor, BuyerTotalMinor | bigint | NOT NULL; thuộc financial snapshot có CHECK nhất quán |
| FeeBearer | varchar(24) | NOT NULL; bên chịu phí |
| FeePolicyId | uuid | NOT NULL; FK fee_policies(Id) ON DELETE RESTRICT |
| FeePolicyVersion | integer | NOT NULL |
| FeeCalculationParametersJson | jsonb NULL | Snapshot tham số tính phí |
| FeeRoundingMode | varchar(24) NULL | Snapshot rounding mode |
| RefundFeeRulesJson | jsonb NULL | Snapshot quy tắc hoàn phí |
| OrganizerPayableMinor | bigint NULL | Số tiền phải trả organizer |
| PayoutStatus | varchar(32) NULL | Trạng thái payout |
| PayoutReconciledAt, PayoutScheduledAt, PayoutConfirmedAt | timestamptz NULL | Mốc payout |
| PayoutReconciledBy, PayoutScheduledBy, PayoutConfirmedBy | uuid NULL | Actor IDs, không có FK liên module |
| PayoutReference | varchar(200) NULL | Tham chiếu payout; CHECK payout confirmed yêu cầu reference/actor/time |
| ExpiresAt | timestamptz | NOT NULL; deadline order |
| PaidAt | timestamptz NULL | Thời điểm thanh toán |
| CreatedAt | timestamptz | NOT NULL |
| EventName | varchar(300) NULL | Snapshot Catalog |
| ShowStartAt | timestamptz NULL | Snapshot thời gian show |
| VenueName | varchar(200) NULL | Snapshot venue |
| VenueAddress | varchar(1000) NULL | Snapshot địa chỉ |
| BuyerFullName | varchar(200) NULL | Buyer PII snapshot |
| BuyerEmail | varchar(254) NULL | Buyer PII snapshot |
| BuyerPhone | varchar(20) NULL | Buyer PII snapshot |
| TermsAccepted | boolean NULL | Consent snapshot |
| TermsVersion | varchar(64) NULL | Phiên bản terms |
| TermsAcceptedAt | timestamptz NULL | Thời điểm chấp thuận |
| Checks / indexes | — | CHECK status, financial snapshot, payout confirmation và buyer consent; UNIQUE HoldId |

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

Quan hệ vật lý: holds 1:N hold_items; orders.HoldId FK tới holds. Inventory HoldId/BucketId/ActiveHoldId là tham chiếu lỏng, không có FK liên module.

## 5. Mapping hành động người dùng và database

### 5.1 Hủy hold → DELETE /api/booking/holds/{id:guid}

- Handler: `BookingPublicEndpoints.CancelHoldAsync` → `CancelHoldHandler.HandleAsync` → `InventoryReservationService.ReleaseHoldAsync`.
- Access: authenticated session; actor lấy từ `ICurrentUserContext`; write rate limit.
- Request: route `{id}` là UUID; không có body.
- Response: 200 `CancelHoldResponse { holdId, status }`, gồm Cancelled hoặc Expired.
- Errors: 401; 404 HoldNotOwned/không tồn tại; 409 OrderAlreadyCreated khi order đang còn hiệu lực hoặc hold Converted.
- Đọc/ghi theo thứ tự: BEGIN + dbNow → SELECT orders theo HoldId FOR UPDATE → SELECT holds theo Id + ActorId FOR UPDATE → load hold_items → load/lock inventory state; update active seat và GA allocations nếu hold còn Active → update holds.Status; nếu pending order hết hạn thì update orders.Status=Expired.

~~~sql
SELECT "Id" FROM "orders" WHERE "HoldId"=@holdId FOR UPDATE;
SELECT "Id" FROM "holds" WHERE "Id"=@holdId AND "ActorId"=@actorId FOR UPDATE;

UPDATE "inventory_units"
SET "Status"='Available', "ActiveHoldId"=NULL, "HoldExpiresAt"=NULL,
    "Version"="Version"+1
WHERE "ActiveHoldId"=@holdId AND "Status"='Held';
-- GA: set inventory_bucket_holds.Released=true, rồi trừ Quantity đã release
-- khỏi inventory_buckets.HeldQuantity theo BucketId trong cùng transaction.
UPDATE "holds" SET "Status"='Cancelled' WHERE "Id"=@holdId;
~~~

- Transaction/lock/rollback: Booking và Inventory dùng cùng UoW transaction. Nếu hold đã quá deadline, handler chỉ ghi status Expired và không release; sweep xử lý inventory. Nếu bất kỳ write nào lỗi thì rollback; trạng thái Cancelled không release thêm lần nữa.
