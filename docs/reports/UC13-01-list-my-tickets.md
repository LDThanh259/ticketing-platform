# UC13-01 — Xem ví vé và chi tiết vé đã mua

## 1. Tóm tắt chức năng

Người mua đã đăng nhập xem danh sách vé thuộc tài khoản của mình theo cursor. Ticketing lọc owner ngay trong SQL, dùng keyset pagination theo `CreatedAt DESC, Id DESC`, rồi gọi Booking để bổ sung order/event metadata cho đúng trang. API chỉ đọc dữ liệu; không phát hành QR, ghi database hay lấy row lock. Cursor sai định dạng hoặc không thuộc phạm vi người dùng trả trang rỗng để không tiết lộ vé của người khác.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC13-01 |
| Name | Xem ví vé và chi tiết vé đã mua |
| Description | Liệt kê vé của người dùng hiện tại theo cursor và trả metadata vé/order được phép hiển thị. |
| Actors | Người mua vé đã đăng nhập. |
| Priority | **Cần xác nhận** — catalog use case không ghi priority. |
| Trigger | GET `/api/v1/me/tickets` |
| Preconditions | Route yêu cầu authorization; session phải resolve thành UserId dạng Guid. |
| Postconditions | Trả `items`, `nextCursor`, `hasMore`; không thay đổi dữ liệu. |
| Basic flow | Resolve actor từ session → chuẩn hóa limit → kiểm tra cursor anchor theo actor nếu có → đọc `limit + 1` vé → lấy order metadata theo các OrderItemId của trang → tạo nextCursor và response. |
| Alternative flow | Không truyền limit hoặc limit < 1 dùng 20; limit > 100 bị cap ở 100. Không có vé trả `items=[]`, `nextCursor=null`, `hasMore=false`. Nếu Booking không trả metadata cho một OrderItemId, `orderId` dùng Guid.Empty và metadata event/venue giữ snapshot ticket hoặc null. |
| Exception flow | Không resolve được user ID trả 401. Cursor sai định dạng hoặc anchor không thuộc actor/không tồn tại trả trang rỗng, không trả 400/404. |
| Business rules | Owner filter luôn nằm trong query Ticket. Thứ tự keyset là `CreatedAt DESC, Id DESC`; cursor mã hóa timestamp round-trip và ticket UUID dạng N. Response không chứa PII, dữ liệu thanh toán hoặc QR token. |
| Non-functional requirements | `AsNoTracking`; lấy thêm tối đa một row để xác định `hasMore`; Booking metadata được đọc theo batch của trang, không query từng vé. |

## 3. Sequence diagram

![UC13-01 — Xem ví vé và chi tiết vé đã mua](../diagrams/sequence/by-usecase/seq-UC13-01.png)

File chỉnh sửa: [seq-UC13-01.drawio](../diagrams/sequence/by-usecase/seq-UC13-01.drawio).

## 4. Bảng dữ liệu liên quan

### tickets — vé thuộc actor và dữ liệu trang

Các query dùng projection, không materialize entity đầy đủ. Các cột dưới đây được lọc, sắp xếp hoặc đọc để tạo `TicketView`/cursor.

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK; cursor anchor, sort tie-break và response TicketId |
| ActorId | uuid | NOT NULL; owner filter; không có FK Identity được cấu hình |
| OrderItemId | uuid | NOT NULL; FK `order_items(Id)` ON DELETE RESTRICT; liên kết logic sang Booking order item |
| Ordinal | integer | NOT NULL; CHECK > 0; response |
| ShowId | uuid | NOT NULL; ID Catalog không có FK được cấu hình; response |
| Status | varchar(32) | NOT NULL; CHECK Issued/Revoked; response |
| TokenVersion | integer | NOT NULL; CHECK >= 1; response |
| SeatLabel | text NULL | Snapshot ghế; response |
| SectionId | uuid NULL | Snapshot section; response |
| CreatedAt | timestamptz | NOT NULL; keyset filter/sort và response |
| EventName | varchar(300) NULL | Snapshot hiển thị; response, ưu tiên giá trị này rồi fallback Booking |
| ShowStartAt | timestamptz NULL | Snapshot hiển thị; response, fallback Booking |
| VenueName | varchar(200) NULL | Snapshot hiển thị; response, fallback Booking |
| Indexes | — | UNIQUE (OrderItemId, Ordinal); index (ActorId, CreatedAt); index ShowId; UNIQUE partial (ShowId, InventoryUnitId) khi InventoryUnitId IS NOT NULL; index (ShowId, Status) |

### order_items — khóa để tra metadata Booking

Booking query lọc order item theo các ID của vé và join sang order; không materialize entity đầy đủ.

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK; lọc theo danh sách Ticket.OrderItemId |
| OrderId | uuid | NOT NULL; FK `orders(Id)` ON DELETE CASCADE; join để đọc order metadata |
| Constraints | — | Table checks: `Quantity > 0`, `UnitPriceMinor >= 0`; các cột này không được query trong use case |

### orders — metadata order/event trả cùng vé

Booking chỉ chiếu các cột dưới đây, không materialize entity đầy đủ.

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK; join và response OrderId |
| Status | varchar(32) | NOT NULL; trạng thái order được chuyển thành BookingTicketOrderDetails; use case không lọc theo status |
| PaidAt | timestamptz NULL | Được reader chiếu nhưng không đưa vào `TicketView` |
| EventName | varchar(300) NULL | Fallback khi ticket snapshot thiếu |
| ShowStartAt | timestamptz NULL | Fallback khi ticket snapshot thiếu |
| VenueName | varchar(200) NULL | Fallback khi ticket snapshot thiếu |

Quan hệ vật lý: `tickets.OrderItemId → order_items.Id` và `order_items.OrderId → orders.Id`. `tickets.ActorId` và `tickets.ShowId` là ID liên module không có FK được cấu hình. Không đọc bảng QR audit hoặc Catalog trong use case này.

## 5. Mapping hành động người dùng và database

### 5.1 Liệt kê vé của tôi → GET `/api/v1/me/tickets`

- Handler: `TicketingEndpoints.ListMyTickets`.
- Access: `RequireAuthorization`; actor được lấy từ `ICurrentUserContext.UserId`, không nhận actor ID từ client.
- Request: query `limit` (optional), `cursor` (optional).
- Response: 200 `{ items, nextCursor, hasMore }`. Mỗi item gồm ticketId, orderId, orderItemId, ordinal, showId, status, tokenVersion, seatLabel, sectionId, createdAt, eventName, showStartAt, venueName.
- Errors: 401 nếu user ID không phải Guid. Cursor lỗi/không thuộc actor trả 200 trang rỗng. Lỗi hạ tầng ở Booking/database theo xử lý lỗi chung.
- Trình tự: parse cursor Base64 chứa `createdAt|ticketIdN`; nếu có thì query anchor bằng `ActorId=@actor AND Id=@cursorId` để lấy CreatedAt. Sau đó query `tickets` với actor scope và keyset predicate, order giảm dần, lấy `effectiveLimit+1`. Nếu có thêm row thì bỏ row cuối và encode cursor từ vé cuối còn lại. Booking query join `order_items` với `orders` theo các OrderItemId của trang; khi snapshot ticket metadata null, dùng EventName/ShowStartAt/VenueName từ Booking. Status và DateTime được format ở memory.

~~~sql
-- SQL tương đương minh họa cho keyset page; cursor anchor là SELECT riêng nếu có cursor.
SELECT "Id", "OrderItemId", "Ordinal", "ShowId", "Status", "TokenVersion",
       "SeatLabel", "SectionId", "CreatedAt", "EventName", "ShowStartAt", "VenueName"
FROM tickets
WHERE "ActorId" = @actorId
  AND (@cursorCreatedAt IS NULL
       OR "CreatedAt" < @cursorCreatedAt
       OR ("CreatedAt" = @cursorCreatedAt AND "Id" < @cursorId))
ORDER BY "CreatedAt" DESC, "Id" DESC
LIMIT @effectiveLimitPlusOne;

-- Booking reader chạy riêng qua contract, cho các OrderItemId của page.
SELECT item."Id" AS "OrderItemId", orderRow."Id", orderRow."Status", orderRow."PaidAt",
       orderRow."EventName", orderRow."ShowStartAt", orderRow."VenueName"
FROM order_items item
JOIN orders orderRow ON item."OrderId" = orderRow."Id"
WHERE item."Id" = ANY(@orderItemIds);
~~~

- Transaction/lock/rollback: không có DML, transaction ghi hoặc row lock; không có gì để rollback.
