# UC11-07 — Xem lịch sử đơn mua vé

## 1. Tóm tắt chức năng

Người mua xem lịch sử order của chính mình theo trang. Backend lọc actor trước khi đếm và phân trang, sắp xếp CreatedAt giảm dần rồi Id giảm dần để thứ tự ổn định. Response chỉ project dữ liệu đơn và các dòng vé được phép hiển thị, không lấy buyer PII; endpoint chỉ SELECT.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC11-07 |
| Name | Xem lịch sử đơn mua vé |
| Description | Trả danh sách order của actor hiện tại kèm tổng số và thông tin phân trang. |
| Actors | Người mua vé đã đăng nhập. |
| Priority | Must have |
| Trigger | GET /api/booking/orders |
| Preconditions | Authenticated session. |
| Postconditions | Không thay đổi dữ liệu; totalCount chỉ tính order thuộc actor. |
| Basic flow | Resolve actor → chuẩn hóa page/pageSize → COUNT theo actor → SELECT trang theo sort ổn định kèm item projection → đọc DB time → tính effective status → trả page. |
| Alternative flow | page thiếu/nhỏ hơn 1 thành 1; pageSize thiếu/không dương dùng 20; pageSize tối đa 100. |
| Exception flow | 401 thiếu actor; 400 page vượt int.MaxValue hoặc query parse lỗi. |
| Business rules | Order PendingPayment quá ExpiresAt được hiển thị effective status Expired dù row chưa được sweep. |
| Non-functional requirements | Owner scope được áp trước COUNT; page lớn ngoài phạm vi không chạy query lấy rows. |

## 3. Sequence diagram

![UC11-07 — Xem lịch sử đơn mua vé](../diagrams/sequence/by-usecase/seq-UC11-07.png)

File chỉnh sửa: [seq-UC11-07.drawio](../diagrams/sequence/by-usecase/seq-UC11-07.drawio).

## 4. Bảng dữ liệu liên quan

### public.orders — projection cho danh sách, không load entity đầy đủ

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK; tie-break khi sort |
| HoldId | uuid | NOT NULL, UNIQUE; FK holds(Id) |
| ActorId | uuid | NOT NULL; WHERE ActorId=@actorId |
| Status | varchar(32) | NOT NULL; dùng tính effective status |
| AmountMinor | bigint | NOT NULL |
| Currency | varchar(10) | NOT NULL, DEFAULT VND |
| ExpiresAt, CreatedAt | timestamptz | NOT NULL; sort/deadline |
| PaidAt | timestamptz NULL | Thời điểm payment |
| TicketSubtotalMinor, PlatformFeeMinor, VatOnFeeMinor, BuyerTotalMinor | bigint | Snapshot tiền |
| FeeBearer | varchar(24) | Snapshot bên chịu phí |
| FeePolicyId | uuid | FK fee_policies |
| FeePolicyVersion | integer | Version snapshot |
| EventName, VenueName | varchar(300/200) NULL | Catalog snapshot |
| ShowStartAt | timestamptz NULL | Catalog snapshot |
| VenueAddress | varchar(1000) NULL | Catalog snapshot |
| Indexes / constraints | — | UNIQUE HoldId; status/financial/buyer checks được enforce ở bảng |

### public.order_items — projection các dòng vé

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK; không trả trong OrderItemView |
| OrderId | uuid | FK orders(Id) ON DELETE CASCADE |
| TicketTypeId | uuid | Catalog reference |
| TicketTypeName | varchar(200) NULL | Tên hiển thị snapshot |
| UnitPriceMinor | bigint | NOT NULL; CHECK >= 0 |
| Quantity | integer | NOT NULL; CHECK > 0 |

Quan hệ vật lý: order_items.OrderId → orders.Id; orders.HoldId → holds.Id. Query không đọc bảng buyer profile hoặc bảng thanh toán.

## 5. Mapping hành động người dùng và database

### 5.1 Liệt kê order → GET /api/booking/orders

- Handler: `BookingPublicEndpoints.ListOrdersAsync` → `BookingQueries.ListOrdersAsync`.
- Access: authenticated session; actor từ `ICurrentUserContext`; read rate limit.
- Request: query `page?` (long), `pageSize?` (int).
- Response: 200 `OrderPageResponse { items, totalCount, page, pageSize }`; item dùng OrderView và OrderItemView, không gồm buyer PII.
- Errors: 401 thiếu actor; 400 page > int.MaxValue hoặc model binding/query parse lỗi.
- Đọc/ghi theo thứ tự: COUNT orders WHERE ActorId=@actor → nếu offset < totalCount thì SELECT projection orders + order_items ORDER BY CreatedAt DESC, Id DESC OFFSET/LIMIT → SELECT CURRENT_TIMESTAMP. Không có DML.

~~~sql
SELECT COUNT(*) FROM "orders" WHERE "ActorId"=@actorId;
SELECT o."Id", o."HoldId", o."Status", o."AmountMinor", o."Currency",
       o."ExpiresAt", o."CreatedAt", o."PaidAt", o."TicketSubtotalMinor",
       o."PlatformFeeMinor", o."VatOnFeeMinor", o."BuyerTotalMinor",
       o."FeeBearer", o."FeePolicyId", o."FeePolicyVersion", o."EventName",
       o."ShowStartAt", o."VenueName", o."VenueAddress"
FROM "orders" o
WHERE o."ActorId"=@actorId
ORDER BY o."CreatedAt" DESC, o."Id" DESC OFFSET @offset LIMIT @pageSize;
-- EF loads item projection for the selected page of orders.
SELECT "OrderId", "TicketTypeId", "Quantity", "UnitPriceMinor", "TicketTypeName"
FROM "order_items" WHERE "OrderId" = ANY(@pageOrderIds);
~~~

- Transaction/lock/rollback: SELECT-only, không mở transaction hoặc row lock. `effectivePage=max(1,page)`, size default 20 và clamp 1..100; offset tính bằng long để tránh int overflow.
