# Báo cáo chức năng — UC07-05: Xem sức chứa / trạng thái ghế hiện tại

## 1. Tóm tắt chức năng

Khách hoặc người mua vé đọc snapshot inventory hiện tại của một show đang mở bán công khai. API kiểm tra show qua Catalog, ghim một mốc DB time rồi đọc seat units, GA buckets và các GA hold đã hết hạn để tính availability mà không sửa dữ liệu. Snapshot version là version lớn nhất trong seats/buckets; các truy vấn chạy riêng, không có transaction hay lock bao quanh toàn snapshot. Show không đủ điều kiện truy cập trả 404.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| UC ID | UC07-05 |
| UC Name | Xem sức chứa / trạng thái ghế hiện tại |
| Description | Lấy snapshot trạng thái seat và số chỗ GA còn khả dụng của show. |
| Actor(s) | Khách chưa đăng nhập, người mua vé. |
| Priority | Cần xác nhận theo product backlog. |
| Trigger | GET /api/inventory/shows/{showId}/availability |
| Pre-Condition(s) | Show tồn tại, event Published, show Scheduled hoặc Ongoing. |
| Post-Condition(s) | Trả snapshot, không thay đổi Inventory hoặc Catalog. |
| Basic Flow | 1. Client gửi showId.<br>2. Catalog checker xác nhận event/show được truy cập.<br>3. Inventory đọc DB time.<br>4. Đọc expired GA holds, seats và buckets; điều chỉnh availability trong response.<br>5. Tính snapshotVersion/serverTime và trả HTTP 200. |
| Alternative Flow | Show không có seat hoặc bucket: mảng tương ứng rỗng; nếu cả hai rỗng thì snapshotVersion=0. Hold GA hết hạn được cộng lại vào availability response trước khi worker reclaim. |
| Exception Flow | Show không public hoặc không tồn tại trả 404. Lỗi database trả lỗi hệ thống chung; không có DML cần rollback. |
| Business Rule(s) | Chỉ Published event và Scheduled/Ongoing show được đọc. Seat Held đã hết hạn được biểu diễn Available. GA availability = sellable − sold − held + quantity của hold chưa Released đã hết hạn. |
| Non-Functional Requirement | Public read; query dùng projection/no-tracking; không có transaction chung nên các phần snapshot không được đảm bảo cùng một thời điểm commit. |

## 3. Sequence diagram

![UC07-05 — Xem sức chứa / trạng thái ghế hiện tại](../diagrams/sequence/by-usecase/seq-UC07-05.png)

File chỉnh sửa: [seq-UC07-05.drawio](../diagrams/sequence/by-usecase/seq-UC07-05.drawio).

## 4. Bảng dữ liệu liên quan

### Inventory

| Bảng | Mục đích | Cột đọc | Ràng buộc / quan hệ |
|---|---|---|---|
| public.inventory_units | Trạng thái từng seat của một show | Id uuid; ShowId uuid; TicketTypeId uuid; SeatDefinitionId uuid; RowLabel varchar(50); SeatNumber varchar(50); Status varchar(32); HoldExpiresAt timestamptz NULL; Version bigint | Id PK; ShowId/TicketTypeId/SeatDefinitionId/RowLabel/SeatNumber/Status NOT NULL; Version là concurrency token; chk_inventory_unit_hold_state yêu cầu Held có ActiveHoldId và HoldExpiresAt, còn status khác Held thì ActiveHoldId NULL; index (ShowId,Status), partial HoldExpiresAt khi Status=Held, unique (ShowId,SeatDefinitionId). Các ID show/ticket/seat là loose refs liên module. |
| public.inventory_buckets | Counter sức chứa GA theo ticket type/show | Id uuid; ShowId uuid; TicketTypeId uuid; SellableCapacity integer; SoldQuantity integer; HeldQuantity integer; Version bigint | Id PK; ShowId/TicketTypeId/counters NOT NULL; Version NOT NULL DEFAULT 0; chk_bucket_capacity yêu cầu HeldQuantity + SoldQuantity <= SellableCapacity; chk_bucket_nonnegative yêu cầu các counter không âm; UNIQUE TicketTypeId. Available là phép tính, không phải cột DB. |
| public.inventory_bucket_holds | Chi tiết lượng GA giữ theo từng Booking hold để reclaim khi hết hạn | BucketId uuid; Quantity integer; ExpiresAt timestamptz; Released boolean | Đọc hold chưa Released có ExpiresAt <= dbNow, group theo BucketId và sum Quantity. Id PK DEFAULT gen_random_uuid(); HoldId/BucketId/Quantity/ExpiresAt/Released NOT NULL; Quantity CHECK > 0; CreatedAt NOT NULL DEFAULT now(); SoldAt nullable. Không có FK vật lý tới Booking hold hay inventory bucket; partial unique (HoldId,BucketId) khi Released=false; partial index ExpiresAt và BucketId khi Released=false. |

Snapshot chỉ project các cột nêu trên, không tải full entity. inventory_units.ActiveHoldId được dùng trong CHECK ở database nhưng không nằm trong response projection; Held rows hết hạn được phân loại Available theo HoldExpiresAt. Inventory không khai báo FK giữa inventory_units, inventory_buckets và inventory_bucket_holds; các ID show/ticket/seat/hold/bucket là loose references.

### Catalog — kiểm tra show được phép truy cập

| Bảng | Mục đích | Cột đọc | Ràng buộc / quan hệ |
|---|---|---|---|
| public.events | Trạng thái event chứa show | Id uuid; Status varchar(32) | Id PK; Status NOT NULL, enum lưu dạng chuỗi. |
| public.shows | Trạng thái show được yêu cầu | Id uuid; EventId uuid; Status varchar(32) | Id PK; EventId NOT NULL FK events(Id) ON DELETE CASCADE; Status NOT NULL, enum dạng chuỗi; index EventId. |

Checker yêu cầu event Status=Published và show Status=Scheduled hoặc Ongoing. Quan hệ Catalog là events 1:N shows qua FK; Inventory.ShowId không có FK liên module sang Catalog.

## 5. Mapping hành động người dùng và database

### 5.1 Đọc snapshot availability → GET /api/inventory/shows/{showId}/availability

- Handler: InventoryEndpoints.MapInventoryEndpoints, GET lambda tại route availability.
- Access: public/anonymous; trước khi đọc Inventory, gọi IShowAccessibilityChecker.
- Request: showId dạng GUID trong route; không body/query.
- Response: HTTP 200 JSON { showId, snapshotVersion, serverTime, seats[], buckets[] }. Seat item gồm id, ticketTypeId, seatDefinitionId, status, version, rowLabel, seatNumber. Bucket item gồm id, ticketTypeId, version, available.
- Errors: 404 nếu show không tồn tại, event không Published, hoặc show không ở Scheduled/Ongoing; lỗi query theo middleware chung.
- Thứ tự đọc: Catalog SELECT show join event; Inventory SELECT NOW() làm dbNow; SELECT inventory_bucket_holds WHERE Released=false AND ExpiresAt<=dbNow GROUP BY BucketId; SELECT seats WHERE ShowId=@showId; SELECT buckets WHERE ShowId=@showId; tính seat status, GA available và snapshotVersion trong memory.

~~~sql
-- SQL tương đương; các SELECT chạy riêng, không bọc transaction chung.
SELECT (s."Status" IN ('Scheduled','Ongoing') AND e."Status"='Published')
FROM public.shows s
JOIN public.events e ON e."Id"=s."EventId"
WHERE s."Id"=@showId;

SELECT NOW() AS "Value";
SELECT "BucketId", SUM("Quantity") AS "Quantity"
FROM public.inventory_bucket_holds
WHERE "Released"=false AND "ExpiresAt"<=@dbNow
GROUP BY "BucketId";
SELECT "Id","TicketTypeId","SeatDefinitionId","Status","HoldExpiresAt",
       "Version","RowLabel","SeatNumber"
FROM public.inventory_units WHERE "ShowId"=@showId;
SELECT "Id","TicketTypeId","Version",
       "SellableCapacity"-"SoldQuantity"-"HeldQuantity" AS "Available"
FROM public.inventory_buckets WHERE "ShowId"=@showId;
~~~

Transaction/lock/rollback: Endpoint chỉ SELECT, không mở transaction tường minh, không row lock và không DML. Nếu query lỗi, không có dữ liệu cần rollback; do các SELECT tách rời, seat/bucket snapshot có thể phản ánh các thời điểm đọc khác nhau.
