# UC11-05 — Tạo đơn mua vé từ giữ chỗ

## 1. Tóm tắt chức năng

Người mua tạo order từ hold của chính mình, kèm snapshot buyer và bằng chứng chấp thuận điều khoản. Backend khóa hold, kiểm tra thời hạn và tình trạng bán, tính lại giá/phí từ Catalog và fee policy, rồi ghi order, order items và snapshot ghế. Order và idempotency record commit cùng transaction; inventory vẫn Held cho tới khi payment được xác nhận.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC11-05 |
| Name | Tạo đơn mua vé từ giữ chỗ |
| Description | Tạo PendingPayment order từ hold còn hiệu lực và giá server đã được buyer xác nhận. |
| Actors | Người mua vé đã đăng nhập. |
| Priority | Must have |
| Trigger | POST /api/booking/orders |
| Preconditions | Authenticated; có Idempotency-Key; hold thuộc actor, Active, chưa hết hạn, chưa có order; terms được chấp thuận. |
| Postconditions | Order PendingPayment và order items/snapshot được lưu; hold/inventory vẫn được giữ tới deadline gốc. |
| Basic flow | Validate request → BEGIN/dbNow → idempotency → khóa owner-scoped hold → kiểm tra Catalog/show → validate buyer/terms → tính lại giá/phí → so sánh giá buyer chấp nhận → ghi order/items/seat allocations → complete idempotency → COMMIT. |
| Alternative flow | Giá hoặc fee policy đã đổi: trả PRICE_CHANGED cùng giá server để buyer xác nhận lại; idempotent replay trả order cũ. |
| Exception flow | 400 body/header/buyer/terms; 401 actor thiếu; 404 hold không tồn tại/không thuộc actor; 409 hold hết hạn, order đã tạo, giá đổi, currency/fee/inventory conflict hoặc key conflict; 503 fee policy unavailable. |
| Business rules | BuyerFullName/Email/Phone/TermsVersion phải đủ; TermsAccepted=true; AmountMinor tính bằng currency minor unit; mỗi Hold chỉ có một Order; checkout không gia hạn hold. |
| Non-functional requirements | Row/advisory locks; UNIQUE HoldId làm hàng rào race; financial snapshot và consent commit nguyên tử; response không trả buyer PII. |

## 3. Sequence diagram

![UC11-05 — Tạo đơn mua vé từ giữ chỗ](../diagrams/sequence/by-usecase/seq-UC11-05.png)

File chỉnh sửa: [seq-UC11-05.drawio](../diagrams/sequence/by-usecase/seq-UC11-05.drawio).

## 4. Bảng dữ liệu liên quan

### public.holds và public.hold_items — đọc full entity, chỉ đọc

| Bảng / cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| holds.Id | uuid | PK |
| holds.ShowId, ActorId | uuid | NOT NULL; ID Catalog/Identity, không có FK liên module |
| holds.Status | varchar(32) | NOT NULL; HoldStatus string |
| holds.ExpiresAt | timestamptz | NOT NULL; order kế thừa deadline này |
| holds.IdempotencyKey | varchar(255) NULL | Key tạo hold |
| holds.CreatedAt | timestamptz | NOT NULL |
| hold_items.Id | uuid | PK |
| hold_items.HoldId | uuid | NOT NULL; FK holds(Id) ON DELETE CASCADE |
| hold_items.InventoryUnitId, BucketId | uuid NULL | Tham chiếu lỏng tới Inventory; CHECK đúng một target |
| hold_items.Quantity | integer | NOT NULL |
| hold_items.SelectionOrdinal | integer NULL | Thứ tự ghế; unique partial theo HoldId/ordinal |

### public.orders — full entity được INSERT

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK |
| HoldId | uuid | NOT NULL, UNIQUE; FK holds(Id) ON DELETE RESTRICT |
| ActorId | uuid | NOT NULL; Identity ID, không có FK liên module |
| Status | varchar(32) | NOT NULL; CHECK PendingPayment/Paid/Expired/LateSuccessRefundPending/Refunded/RefundPending |
| AmountMinor, TicketSubtotalMinor, PlatformFeeMinor, PlatformFeeRefundedMinor, VatOnFeeMinor, BuyerTotalMinor | bigint | NOT NULL; amount nonnegative; financial snapshot CHECK nhất quán |
| Currency | varchar(10) | NOT NULL, DEFAULT VND |
| FeeBearer | varchar(24) | NOT NULL theo entity; snapshot bên chịu phí |
| FeePolicyId | uuid | NOT NULL; FK fee_policies(Id) ON DELETE RESTRICT |
| FeePolicyVersion | integer | NOT NULL |
| FeeCalculationParametersJson, RefundFeeRulesJson | jsonb NULL | Snapshot tham số tính và hoàn phí |
| FeeRoundingMode | varchar(24) NULL | Snapshot rounding |
| OrganizerPayableMinor | bigint NULL | Số tiền phải trả organizer |
| PayoutStatus | varchar(32) NULL | Trạng thái payout |
| PayoutReconciledAt, PayoutScheduledAt, PayoutConfirmedAt | timestamptz NULL | Mốc payout |
| PayoutReconciledBy, PayoutScheduledBy, PayoutConfirmedBy | uuid NULL | Actor ID, không có FK liên module |
| PayoutReference | varchar(200) NULL | Check bắt buộc reference/actor/time khi PayoutConfirmed |
| ExpiresAt, CreatedAt | timestamptz | NOT NULL; ExpiresAt = hold deadline, CreatedAt = dbNow |
| PaidAt, ShowStartAt | timestamptz NULL | Thời điểm paid và show snapshot |
| EventName | varchar(300) NULL | Snapshot từ Catalog |
| VenueName | varchar(200) NULL | Snapshot từ Catalog |
| VenueAddress | varchar(1000) NULL | Snapshot địa chỉ |
| BuyerFullName | varchar(200) NULL | Buyer snapshot; order mới phải có đủ buyer fields |
| BuyerEmail | varchar(254) NULL | Buyer snapshot |
| BuyerPhone | varchar(20) NULL | Buyer snapshot |
| TermsAccepted | boolean NULL | Order mới ghi true |
| TermsVersion | varchar(64) NULL | Phiên bản điều khoản |
| TermsAcceptedAt | timestamptz NULL | dbNow; CHECK consent yêu cầu buyer/terms đủ hoặc toàn bộ nullable |
| Checks / indexes | — | chk_order_amount_nonnegative; chk_order_financial_snapshot; chk_order_status; chk_order_payout_confirmation; chk_order_buyer_consent; UNIQUE HoldId |

### public.order_items và public.order_item_seat_allocations

| Bảng / cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| order_items.Id | uuid | PK |
| order_items.OrderId | uuid | NOT NULL; FK orders(Id) ON DELETE CASCADE |
| order_items.TicketTypeId | uuid | NOT NULL; Catalog reference lỏng, không FK |
| order_items.TicketTypeName | varchar(200) NULL | Tên hạng vé snapshot |
| order_items.UnitPriceMinor | bigint | NOT NULL; CHECK >= 0 |
| order_items.Quantity | integer | NOT NULL; CHECK > 0 |
| seat_allocations.Id | uuid | PK |
| seat_allocations.OrderItemId | uuid | NOT NULL; FK order_items(Id) ON DELETE CASCADE |
| seat_allocations.TicketOrdinal | integer | NOT NULL; CHECK > 0 |
| seat_allocations.InventoryUnitId, SectionId, MapVersionId | uuid | NOT NULL; Inventory/MapDefinition references lỏng |
| seat_allocations.SeatLabel | text | Ghế snapshot lúc checkout |
| Indexes | — | UNIQUE (OrderItemId, TicketOrdinal), UNIQUE (OrderItemId, InventoryUnitId), index InventoryUnitId |

### public.booking_idempotency_records — read/insert/update trong checkout

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK |
| Scope | varchar(100) | NOT NULL; giá trị `orders:create` |
| ActorId | uuid | NOT NULL; actor key, không có FK liên module |
| KeyHash | varchar(64) | NOT NULL; hash của Idempotency-Key |
| RequestFingerprint | varchar(128) | NOT NULL; phát hiện dùng lại key với payload khác |
| Status | varchar(32) | NOT NULL; trạng thái xử lý idempotency |
| ResourceId | uuid NULL | OrderId khi đã hoàn tất |
| ResponseStatus | integer NULL | HTTP status được lưu cho replay |
| CreatedAt, ExpiresAt | timestamptz | NOT NULL; retention 24 giờ do application |
| Indexes | — | UNIQUE (Scope,ActorId,KeyHash); index ExpiresAt |

### public.fee_policies — full entity đọc bởi FeePolicyService

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK |
| Version | integer | UNIQUE |
| Status | varchar(16) | NOT NULL; UNIQUE partial khi Active |
| EffectiveFrom | timestamptz | NOT NULL |
| EffectiveTo | timestamptz NULL | NULL nghĩa là chưa kết thúc |
| FeeType | varchar(24) NULL | Loại phí |
| PercentageRate, VatRate | numeric NULL | CHECK NULL hoặc trong [0,100] |
| FixedPerOrderMinor, MinimumFeeMinor, MaximumFeeMinor | bigint NULL | CHECK NULL hoặc >=0 |
| VatEnabled | boolean NULL | Cấu hình bật VAT |
| RoundingMode | varchar(24) | NOT NULL |
| CurrencyCodesJson | jsonb | NOT NULL; danh sách currency |
| FeeBearer | varchar(24) NULL | Bên chịu phí |
| RefundFeeRulesJson | jsonb NULL | Quy tắc phí hoàn |
| CreatedBy, PublishedBy | uuid NULL | Actor IDs, không có FK liên module |
| CreatedAt | timestamptz | NOT NULL |
| PublishedAt | timestamptz NULL | Thời điểm publish |
| ChangeNote | varchar(1000) NULL | Ghi chú thay đổi |
| Checks / indexes | — | CHECK rate trong [0,100], số tiền không âm; UNIQUE Version và partial UNIQUE Status=Active |

### Cross-module reads qua contract

| Bảng / cột được đọc | Kiểu | Mục đích và ràng buộc |
|---|---|---|
| inventory_units.Id, ShowId, TicketTypeId | uuid | Resolve ghế và hạng vé; không có FK liên module |
| inventory_units.RowLabel, SeatNumber | varchar(50) | Metadata ghế cho seat allocation snapshot |
| inventory_buckets.Id, ShowId, TicketTypeId | uuid | Resolve GA bucket/hạng vé; không có FK liên module |
| ticket_types.Id | uuid | PK; reader materialize full entity |
| ticket_types.ShowId | uuid | NOT NULL; FK shows(Id) ON DELETE CASCADE |
| ticket_types.SeatMapSectionId | uuid NULL | Map section reference |
| ticket_types.Name | varchar(200) | NOT NULL |
| ticket_types.Price | numeric(18,2) | NOT NULL; giá hiện hành |
| ticket_types.Capacity | integer | NOT NULL |
| ticket_types.MinPerOrder, MaxPerOrder | integer | NOT NULL; giới hạn số vé |
| ticket_types.Description | varchar(1000) NULL | Mô tả |
| ticket_types.ImageMediaId | uuid NULL | Media reference lỏng |
| ticket_types.SaleStartAt, SaleEndAt | timestamptz | NOT NULL; sale window |
| ticket_types.Status | varchar(32) | NOT NULL; enum lưu dạng string |
| ticket_types.CreatedAt, UpdatedAt | timestamptz | NOT NULL |
| ticket_types.Revision | integer | NOT NULL; default 1 |
| ticket_type_seat_allocations.ShowId, SeatDefinitionId | uuid | PK ghép |
| ticket_type_seat_allocations.TicketTypeId | uuid | FK ghép (TicketTypeId,ShowId) → ticket_types(Id,ShowId) ON DELETE CASCADE |
| shows.Id, EventId | uuid | PK show; EventId FK events(Id) ON DELETE CASCADE |
| shows.StartAt | timestamptz | Thời gian show snapshot |
| events.Id | uuid | PK event |
| events.Currency | varchar(10) | NOT NULL; tiền tệ giá vé |
| events.Title | varchar(300) | NOT NULL; snapshot order |
| events.VenueId | uuid NULL | Venue reference |
| venues.Id | uuid | PK venue |
| venues.Name | varchar(300) | NOT NULL |
| venues.Province, District, Ward | varchar(100) NULL | Các phần địa chỉ |
| venues.AddressDetail | varchar(500) NULL | Địa chỉ chi tiết |

Catalog reader load full entity `ticket_types`; navigation `SeatAllocations` được AutoInclude từ `ticket_type_seat_allocations`. Các cột show/event/venue còn lại được reader join/project; các ID liên module không có FK từ Booking.

## 5. Mapping hành động người dùng và database

### 5.1 Tạo order → POST /api/booking/orders

- Handler: `BookingPublicEndpoints.CreateOrderAsync` → `CreateOrderHandler.HandleAsync` → `PriceAsync`.
- Access: authenticated session; actor từ `ICurrentUserContext`; write rate limit.
- Request: `Idempotency-Key` 1–255 ký tự; body `{ holdId, buyer: { fullName, email, phone }, termsAccepted, termsVersion, acceptedTotal, acceptedFeePolicyVersion, acceptedCurrency? }`.
- Response: 201 Created và `OrderView`; replay trả 200. Buyer PII không được đưa vào `OrderView`.
- Errors: 400 JSON/header/holdId/buyer/terms; 401; 404 owner-scoped hold; 409 HOLD_EXPIRED/HOLD_NOT_ACTIVE/ORDER_ALREADY_CREATED/PRICE_CHANGED/INVENTORY_UNAVAILABLE/CURRENCY_MISMATCH/FEE_EXCEEDS_TICKET_SUBTOTAL/IDEMPOTENCY_KEY_REUSED/CONCURRENT_MODIFICATION; 503 FEE_POLICY_UNAVAILABLE.
- Đọc/ghi theo thứ tự: BEGIN/dbNow → idempotency scope orders:create → SELECT hold FOR UPDATE theo Id+ActorId, Include items → EXISTS order theo HoldId → Catalog accessibility → validate buyer → đọc inventory metadata, ticket types, fee policy → insert orders/order_items/seat allocations → hoàn tất idempotency → COMMIT. Inventory không đổi trạng thái trong checkout.

~~~sql
SELECT "Id" FROM "holds" WHERE "Id"=@holdId AND "ActorId"=@actorId FOR UPDATE;
SELECT EXISTS(SELECT 1 FROM "orders" WHERE "HoldId"=@holdId);

INSERT INTO "orders" ("Id","HoldId","ActorId","Status","AmountMinor","Currency",
  "TicketSubtotalMinor","PlatformFeeMinor","VatOnFeeMinor","BuyerTotalMinor",
  "FeeBearer","FeePolicyId","FeePolicyVersion","ExpiresAt","CreatedAt",
  "BuyerFullName","BuyerEmail","BuyerPhone","TermsAccepted","TermsVersion","TermsAcceptedAt")
VALUES (@id,@holdId,@actorId,'PendingPayment',@amount,@currency,@subtotal,@fee,@vat,@total,
  @bearer,@policyId,@policyVersion,@holdExpiry,@dbNow,@name,@email,@phone,TRUE,@termsVersion,@dbNow);
-- EF inserts order_items and reserved-seat snapshots in the same transaction.
~~~

- Transaction/lock/rollback: `ICrossModuleUnitOfWork` giữ hold lock và booking writes đến COMMIT. Mọi validation hoặc write failure trước commit rollback cả order, items, seat snapshots và idempotency. UNIQUE HoldId chặn checkout race; accepted money/version/currency lệch server quote trả PRICE_CHANGED kèm số tiền server để xác nhận lại.
