# Báo cáo chức năng — UC07-06: Theo dõi thay đổi tồn kho qua SSE legacy

## 1. Tóm tắt chức năng

Khách hoặc người mua vé mở SSE stream để nhận thay đổi availability của một show đang được phép truy cập. Endpoint kiểm tra show qua Catalog, đăng ký reader với availability broadcaster, gửi event connected ban đầu rồi stream từng payload JSON. Đây là transport legacy được đánh dấu deprecated, có Link tới SignalR hub; endpoint không truy vấn hay ghi Inventory tables trong thời gian stream. Khi stream kết thúc hoặc client ngắt kết nối, reader được unsubscribe trong finally.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| UC ID | UC07-06 |
| UC Name | Theo dõi thay đổi tồn kho qua SSE legacy |
| Description | Nhận availability changes của một show qua Server-Sent Events. |
| Actor(s) | Khách chưa đăng nhập, người mua vé. |
| Priority | Cần xác nhận; endpoint đang ở giai đoạn migration và được đánh dấu deprecated. |
| Trigger | GET /api/inventory/shows/{showId}/availability-stream |
| Pre-Condition(s) | Event Published; show Scheduled hoặc Ongoing; client hỗ trợ SSE. |
| Post-Condition(s) | Kết nối được đóng và broadcaster reader được unsubscribe; không đổi database. |
| Basic Flow | 1. Client kết nối bằng showId.<br>2. Catalog checker xác nhận event/show.<br>3. API đặt SSE headers và đăng ký broadcaster reader.<br>4. Gửi event connected.<br>5. Stream mỗi payload thành data JSON cho đến khi kết nối kết thúc.<br>6. Unsubscribe reader trong finally. |
| Alternative Flow | Không có payload mới thì kết nối tiếp tục chờ; stream data không đặt event name riêng nên dùng loại message mặc định của SSE. |
| Exception Flow | Show không tồn tại/không public trả 404 trước khi mở stream. Client cancellation hoặc write failure vẫn chạy unsubscribe; lỗi transport khác: Cần xác nhận cách middleware xử lý sau khi response bắt đầu. |
| Business Rule(s) | Checker chỉ chấp nhận event Published và show Scheduled/Ongoing. Response có Deprecation=true và Link alternate tới /hubs/availability trong thời gian migration. |
| Non-Functional Requirement | Long-lived HTTP response dùng text/event-stream, no-cache, keep-alive; stream dựa trên broadcaster và không bảo đảm event durable. |

## 3. Sequence diagram

![UC07-06 — Theo dõi thay đổi tồn kho qua SSE legacy](../diagrams/sequence/by-usecase/seq-UC07-06.png)

File chỉnh sửa: [seq-UC07-06.drawio](../diagrams/sequence/by-usecase/seq-UC07-06.drawio).

## 4. Bảng dữ liệu liên quan

### Catalog — kiểm tra show trước khi đăng ký stream

| Bảng | Mục đích | Cột đọc | Ràng buộc / quan hệ |
|---|---|---|---|
| public.events | Trạng thái event chứa show | Id uuid; Status varchar(32) | Id PK; Status NOT NULL, enum dạng chuỗi. |
| public.shows | Trạng thái show được yêu cầu | Id uuid; EventId uuid; Status varchar(32) | Id PK; EventId NOT NULL FK events(Id) ON DELETE CASCADE; Status NOT NULL, enum dạng chuỗi; index EventId. |

CatalogShowAccessibilityChecker đọc show/event bằng projection; show phải Scheduled/Ongoing và event phải Published. Quan hệ vật lý là events 1:N shows qua FK.

Inventory endpoint không gọi InventoryDbContext và không SELECT/INSERT/UPDATE/DELETE bảng Inventory trong lúc stream. IAvailabilityBroadcaster.Subscribe/Unsubscribe quản lý reader của realtime broadcaster, không phải bảng database.

## 5. Mapping hành động người dùng và database

### 5.1 Mở stream availability → GET /api/inventory/shows/{showId}/availability-stream

- Handler: InventoryEndpoints.MapInventoryEndpoints, GET lambda tại route availability-stream.
- Access: public/anonymous; gọi IShowAccessibilityChecker trước khi ghi headers.
- Request: showId dạng GUID trong route; không body/query.
- Response: HTTP 200 stream với Content-Type=text/event-stream, Cache-Control=no-cache, Connection=keep-alive, Deprecation=true và Link: </hubs/availability>; rel="alternate"; title="SignalR availability hub". Payload đầu là event connected với data {}; các payload tiếp theo là data: <JSON>.
- Errors: 404 nếu show không tồn tại, event không Published hoặc show không Scheduled/Ongoing. Disconnect/write failure đóng reader qua finally; lỗi khác sau khi response bắt đầu: Cần xác nhận.
- Thứ tự: Catalog SELECT show join event để validate; đặt response headers; broadcaster.Subscribe(showId); ghi/flush connected; await reader.ReadAllAsync(ct), serialize/flush payload; finally broadcaster.Unsubscribe(showId, reader).

~~~sql
-- SQL tương đương cho accessibility check; stream không truy vấn Inventory DB.
SELECT (s."Status" IN ('Scheduled','Ongoing') AND e."Status"='Published')
FROM public.shows s
JOIN public.events e ON e."Id"=s."EventId"
WHERE s."Id"=@showId;
~~~

Transaction/lock/rollback: Chỉ có một Catalog SELECT khi mở kết nối; không transaction, row lock hoặc DML. Subscribe/unsubscribe là thao tác broadcaster trong memory; nếu client ngắt giữa stream thì finally dọn reader.
