# UC11-08 — Xem trạng thái / chi tiết đơn mua vé

## 1. Tóm tắt chức năng

Người mua xem chi tiết order thuộc tài khoản của mình. Query lọc đồng thời theo OrderId và ActorId, load order/items rồi tính trạng thái hiệu lực bằng thời gian DB. Response gồm giá trị tài chính, catalog snapshot và các dòng vé; buyer PII, actor ID và thông tin thanh toán gateway không được trả ra.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC11-08 |
| Name | Xem trạng thái / chi tiết đơn mua vé |
| Description | Đọc một order và các dòng vé trong owner scope. |
| Actors | Người mua vé đã đăng nhập. |
| Priority | Must have |
| Trigger | GET /api/booking/orders/{id:guid} |
| Preconditions | Authenticated session. |
| Postconditions | Không thay đổi dữ liệu; trả order nếu actor sở hữu. |
| Basic flow | Resolve actor → SELECT order + items theo OrderId/ActorId → đọc CURRENT_TIMESTAMP → tính effective status → trả OrderView. |
| Alternative flow | PendingPayment quá deadline được biểu diễn effective status Expired dù row vẫn PendingPayment. |
| Exception flow | 401 actor thiếu; 404 order không tồn tại hoặc thuộc actor khác. |
| Business rules | Không trả BuyerFullName/Email/Phone, ActorId, gateway reference/token hoặc payment instrument. |
| Non-functional requirements | Owner filter nằm trong query; cùng response 404 cho order thiếu/không thuộc actor. |

## 3. Sequence diagram

![UC11-08 — Xem trạng thái / chi tiết đơn mua vé](../diagrams/sequence/by-usecase/seq-UC11-08.png)

File chỉnh sửa: [seq-UC11-08.drawio](../diagrams/sequence/by-usecase/seq-UC11-08.drawio).

## 4. Bảng dữ liệu liên quan

### public.orders — entity được load đầy đủ qua Include

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK |
| HoldId | uuid | NOT NULL, UNIQUE; FK holds(Id) ON DELETE RESTRICT |
| ActorId | uuid | NOT NULL; Identity reference lỏng; dùng owner filter |
| Status | varchar(32) | NOT NULL; CHECK PendingPayment/Paid/Expired/LateSuccessRefundPending/Refunded/RefundPending |
| AmountMinor, TicketSubtotalMinor, PlatformFeeMinor, PlatformFeeRefundedMinor, VatOnFeeMinor, BuyerTotalMinor | bigint | NOT NULL; check amount/snapshot |
| Currency | varchar(10) | NOT NULL, DEFAULT VND |
| FeeBearer | varchar(24) | NOT NULL; phí do Buyer/Organizer chịu |
| FeePolicyId | uuid | NOT NULL; FK fee_policies(Id) ON DELETE RESTRICT |
| FeePolicyVersion | integer | NOT NULL |
| FeeCalculationParametersJson, RefundFeeRulesJson | jsonb NULL | Financial snapshot |
| FeeRoundingMode | varchar(24) NULL | Rounding snapshot |
| OrganizerPayableMinor | bigint NULL | Payout amount |
| PayoutStatus | varchar(32) NULL | PayoutStatus string |
| PayoutReconciledAt, PayoutScheduledAt, PayoutConfirmedAt | timestamptz NULL | Payout timestamps |
| PayoutReconciledBy, PayoutScheduledBy, PayoutConfirmedBy | uuid NULL | Actor references lỏng |
| PayoutReference | varchar(200) NULL | Check bắt buộc cùng actor/time khi payout confirmed |
| ExpiresAt, CreatedAt | timestamptz | NOT NULL |
| PaidAt, ShowStartAt | timestamptz NULL | Payment/catalog times |
| EventName | varchar(300) NULL | Event snapshot |
| VenueName | varchar(200) NULL | Venue snapshot |
| VenueAddress | varchar(1000) NULL | Venue snapshot |
| BuyerFullName | varchar(200) NULL | Được load từ entity nhưng không project ra response |
| BuyerEmail | varchar(254) NULL | Được load nhưng không trả |
| BuyerPhone | varchar(20) NULL | Được load nhưng không trả |
| TermsAccepted | boolean NULL | Consent snapshot |
| TermsVersion | varchar(64) NULL | Consent snapshot |
| TermsAcceptedAt | timestamptz NULL | Consent timestamp |
| Checks / indexes | — | UNIQUE HoldId; financial, status, payout, buyer-consent CHECKs |

### public.order_items — entity được load đầy đủ

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK |
| OrderId | uuid | NOT NULL; FK orders(Id) ON DELETE CASCADE |
| TicketTypeId | uuid | NOT NULL; Catalog reference lỏng |
| TicketTypeName | varchar(200) NULL | Snapshot tên |
| UnitPriceMinor | bigint | NOT NULL; CHECK >= 0 |
| Quantity | integer | NOT NULL; CHECK > 0 |

Quan hệ vật lý: orders.HoldId → holds.Id; order_items.OrderId → orders.Id; FeePolicyId → fee_policies.Id.

## 5. Mapping hành động người dùng và database

### 5.1 Đọc chi tiết order → GET /api/booking/orders/{id:guid}

- Handler: `BookingPublicEndpoints.GetOrderAsync` → `BookingQueries.GetOrderAsync`.
- Access: authenticated session; actor lấy từ `ICurrentUserContext`; read rate limit.
- Request: route `{id}` là OrderId UUID.
- Response: 200 `OrderView { orderId, holdId, status, amountMinor, currency, expiresAt, createdAt, items, fee snapshot, event/show/venue snapshot, paidAt? }`.
- Errors: 401 thiếu actor; 404 cùng `NOT_FOUND` cho không tồn tại hoặc actor không sở hữu.
- Đọc/ghi theo thứ tự: EF SELECT full orders entity + Include order_items với WHERE Id=@orderId AND ActorId=@actorId → SELECT CURRENT_TIMESTAMP; không có DML.

~~~sql
-- Tương đương EF Include và projection sau khi entity được load.
SELECT o.*, i.*
FROM "orders" o
LEFT JOIN "order_items" i ON i."OrderId"=o."Id"
WHERE o."Id"=@orderId AND o."ActorId"=@actorId;
SELECT CURRENT_TIMESTAMP AS "Value";
~~~

- Transaction/lock/rollback: SELECT-only, không mở transaction hoặc lock. `OrderStatusRules.EffectiveStatus` chỉ đổi giá trị trả về; không update Status trong database.
