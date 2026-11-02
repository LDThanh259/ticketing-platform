# UC11-03 — Xem báo giá, phí và tổng tiền máy chủ

## 1. Tóm tắt chức năng

Người mua yêu cầu báo giá cho hold của mình. Backend xác nhận hold còn Active, chưa quá hạn, chưa có order và show còn mở; sau đó đọc inventory metadata, giá ticket type và fee policy hiện hành để tính subtotal, phí nền tảng, VAT và tổng tiền. API chỉ đọc, không khóa inventory, không tạo order và không ghi database.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC11-03 |
| Name | Xem báo giá, phí và tổng tiền máy chủ |
| Description | Tính báo giá dựa trên lựa chọn trong hold, giá Catalog và fee policy áp dụng tại thời điểm truy vấn. |
| Actors | Người mua vé đã đăng nhập. |
| Priority | Must have |
| Trigger | GET /api/booking/holds/{id:guid}/quote |
| Preconditions | Authenticated session; hold thuộc actor hiện tại, Active và chưa hết hạn. |
| Postconditions | Không thay đổi dữ liệu; trả tổng theo currency và fee policy hiện hành. |
| Basic flow | Resolve actor → load hold/items owner-scoped → kiểm tra status/expiry/order/show → resolve ticket type → đọc fee policy → tính quote → trả response. |
| Alternative flow | Không có. |
| Exception flow | 401 actor thiếu; 404 hold không tồn tại/không thuộc actor/không khả dụng; 409 order đã tồn tại, show/ticket type không bán, inventory metadata thiếu, currency mismatch hoặc fee không hợp lệ; 503 nếu không có fee policy phù hợp. |
| Business rules | Giá server là authoritative; mọi ticket type trong order phải dùng cùng currency; policy phải Active và nằm trong effective window. |
| Non-functional requirements | Query owner-scoped; quote không reserve thêm inventory và không tin giá từ client. |

## 3. Sequence diagram

![UC11-03 — Xem báo giá, phí và tổng tiền máy chủ](../diagrams/sequence/by-usecase/seq-UC11-03.png)

File chỉnh sửa: [seq-UC11-03.drawio](../diagrams/sequence/by-usecase/seq-UC11-03.drawio).

## 4. Bảng dữ liệu liên quan

### public.holds và public.hold_items — entity đầy đủ

| Bảng / cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| holds.Id | uuid | PK |
| holds.ShowId, ActorId | uuid | NOT NULL; tham chiếu lỏng tới Catalog/Identity |
| holds.Status | varchar(32) | NOT NULL; HoldStatus string |
| holds.ExpiresAt | timestamptz | NOT NULL |
| holds.IdempotencyKey | varchar(255) NULL | Key tạo hold |
| holds.CreatedAt | timestamptz | NOT NULL |
| hold_items.Id | uuid | PK |
| hold_items.HoldId | uuid | NOT NULL; FK holds(Id) ON DELETE CASCADE |
| hold_items.InventoryUnitId, BucketId | uuid NULL | Tham chiếu lỏng Inventory; CHECK đúng một target |
| hold_items.Quantity | integer | NOT NULL |
| hold_items.SelectionOrdinal | integer NULL | Thứ tự ghế; unique partial theo hold/ordinal |

### public.orders — kiểm tra order theo HoldId

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| HoldId | uuid | NOT NULL, UNIQUE; FK holds(Id) ON DELETE RESTRICT; query kiểm tra order đã tạo |

### public.fee_policies — full entity đọc bởi FeePolicyService

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK |
| Version | integer | UNIQUE |
| Status | varchar(16) | NOT NULL; FeePolicyStatus string; UNIQUE partial khi Active |
| EffectiveFrom | timestamptz | NOT NULL; thời điểm bắt đầu hiệu lực |
| EffectiveTo | timestamptz NULL | NULL nghĩa là chưa kết thúc |
| FeeType | varchar(24) NULL | Loại phí |
| PercentageRate | numeric NULL | CHECK NULL hoặc trong [0,100] |
| FixedPerOrderMinor | bigint NULL | CHECK NULL hoặc >=0 |
| MinimumFeeMinor | bigint NULL | CHECK NULL hoặc >=0 |
| MaximumFeeMinor | bigint NULL | CHECK NULL hoặc >=0 |
| VatRate | numeric NULL | CHECK NULL hoặc trong [0,100] |
| VatEnabled | boolean NULL | Cấu hình bật VAT |
| RoundingMode | varchar(24) | NOT NULL |
| CurrencyCodesJson | jsonb | NOT NULL; danh sách currency hỗ trợ |
| FeeBearer | varchar(24) NULL | Bên chịu phí |
| RefundFeeRulesJson | jsonb NULL | Cấu hình phí hoàn |
| CreatedBy | uuid NULL | Actor ID; không có FK liên module |
| PublishedBy | uuid NULL | Actor ID; không có FK liên module |
| CreatedAt | timestamptz | NOT NULL; thời điểm tạo |
| PublishedAt | timestamptz NULL | Thời điểm publish |
| ChangeNote | varchar(1000) NULL | Ghi chú |
| Checks / indexes | — | CHECK rate/VAT trong [0,100], số tiền không âm; UNIQUE Version và partial UNIQUE Status=Active |

### Cross-module reads qua contract

| Bảng / cột được đọc | Kiểu | Mục đích và ràng buộc |
|---|---|---|
| inventory_units.Id, ShowId, TicketTypeId | uuid | Resolve ghế và hạng vé; không có FK liên module |
| inventory_units.RowLabel, SeatNumber | varchar(50) | Metadata ghế |
| inventory_buckets.Id, ShowId, TicketTypeId | uuid | Resolve GA bucket/hạng vé; không có FK liên module |
| ticket_types.Id | uuid | PK; reader materialize full entity |
| ticket_types.ShowId | uuid | NOT NULL; FK shows(Id) ON DELETE CASCADE |
| ticket_types.SeatMapSectionId | uuid NULL | ID map section, không FK vật lý |
| ticket_types.Name | varchar(200) | NOT NULL |
| ticket_types.Price | numeric(18,2) | NOT NULL; giá hạng vé |
| ticket_types.Capacity | integer | NOT NULL |
| ticket_types.MinPerOrder, MaxPerOrder | integer | NOT NULL; giới hạn số lượng |
| ticket_types.Description | varchar(1000) NULL | Mô tả |
| ticket_types.ImageMediaId | uuid NULL | Media reference lỏng |
| ticket_types.SaleStartAt, SaleEndAt | timestamptz | NOT NULL; cửa sổ mở bán |
| ticket_types.Status | varchar(32) | NOT NULL; enum lưu dạng string |
| ticket_types.CreatedAt, UpdatedAt | timestamptz | NOT NULL |
| ticket_types.Revision | integer | NOT NULL; default 1 |
| ticket_type_seat_allocations.ShowId, SeatDefinitionId | uuid | PK ghép; allocation theo map version không có FK |
| ticket_type_seat_allocations.TicketTypeId | uuid | FK ghép (TicketTypeId, ShowId) → ticket_types(Id, ShowId) ON DELETE CASCADE |
| shows.Id, EventId | uuid | PK show; EventId FK events(Id) ON DELETE CASCADE |
| shows.StartAt | timestamptz | Thời gian bắt đầu dùng trong quote snapshot |
| events.Id | uuid | PK event |
| events.Currency | varchar(10) | NOT NULL; currency tính giá |
| events.Title | varchar(300) | NOT NULL; snapshot tên event |
| events.VenueId | uuid NULL | Venue reference |
| venues.Id | uuid | PK venue |
| venues.Name | varchar(300) | NOT NULL |
| venues.Province, District, Ward | varchar(100) NULL | Thành phần địa chỉ snapshot |
| venues.AddressDetail | varchar(500) NULL | Địa chỉ chi tiết |

Catalog reader load full entity `ticket_types`; `SeatAllocations` được AutoInclude từ `ticket_type_seat_allocations`. Các cột còn lại là các cột được reader join/project. Chỉ đọc; ID liên module từ Booking/Inventory không có FK vật lý.

Quan hệ: holds 1:N hold_items; orders.HoldId tham chiếu holds; FeePolicyId trên order tham chiếu fee_policies.

## 5. Mapping hành động người dùng và database

### 5.1 Tính quote → GET /api/booking/holds/{id:guid}/quote

- Handler: `BookingPublicEndpoints.GetQuoteAsync` → `CreateOrderHandler.GetQuoteAsync` → `PriceAsync` / `FeePolicyService.GetActiveForCurrencyAsync`.
- Access: authenticated session; actor lấy từ `ICurrentUserContext`; read rate limit.
- Request: route `{id}` là UUID; không có body.
- Response: 200 `FeeQuoteResponse { ticketSubtotalMinor, platformFeeMinor, vatOnFeeMinor, buyerTotalMinor, currency, feeBearer, feePolicyId, feePolicyVersion }`.
- Errors: 401; 404 hold không tồn tại, thuộc actor khác hoặc đã inactive/expired; 409 OrderAlreadyCreated, TicketTypeNotActive, InventoryUnavailable, CurrencyMismatch hoặc FeeExceedsTicketSubtotal; 503 FeePolicyUnavailable.
- Đọc/ghi theo thứ tự: SELECT holds + hold_items theo Id + ActorId → SELECT DB time → EXISTS orders theo HoldId → check Catalog show → project inventory metadata → SELECT Catalog ticket type và joined snapshot → SELECT fee_policies có Status=Active, EffectiveFrom<=dbNow và (EffectiveTo IS NULL OR >dbNow), rồi lọc currency trong CurrencyCodesJson. Không ghi bảng nào.

~~~sql
-- Tương đương EF/LINQ; các bước Catalog/Inventory chạy qua module contracts.
SELECT * FROM "holds" WHERE "Id"=@holdId AND "ActorId"=@actorId;
SELECT EXISTS(SELECT 1 FROM "orders" WHERE "HoldId"=@holdId);
SELECT * FROM "fee_policies"
WHERE "Status"='Active' AND "EffectiveFrom"<=@dbNow
  AND ("EffectiveTo" IS NULL OR "EffectiveTo">@dbNow);
~~~

- Transaction/lock/rollback: Không mở transaction hoặc row lock; đây là quote không bảo lưu giá hay inventory. Giá có thể đổi trước bước POST tạo order.
