# Inventory

## Chức năng

1. Đọc snapshot availability hiện tại của show (`production/backend/src/Modules/Ticketing.Inventory/Api/InventoryEndpoints.cs:24-97`).
2. Stream availability qua SSE legacy trong khi client chuyển sang SignalR (`production/backend/src/Modules/Ticketing.Inventory/Api/InventoryEndpoints.cs:99-141`).

Availability là số lượng có thể bán tại thời điểm truy vấn. Với ghế đánh số, response phản ánh trạng thái từng inventory unit; với vé khu vực đứng/ngồi tự do (GA), response phản ánh capacity, sold và held của bucket. Hold đã hết hạn được tính như thể đã giải phóng trong kết quả, nhưng thao tác đọc không cập nhật trạng thái hold trong database (`production/backend/src/Modules/Ticketing.Inventory/Api/InventoryEndpoints.cs:40-85`). SSE là kênh đẩy thay đổi cho client đang kết nối; endpoint này được đánh dấu legacy/deprecated và phản hồi mỗi lần broadcaster phát snapshot/update (`production/backend/src/Modules/Ticketing.Inventory/Api/InventoryEndpoints.cs:14-20,112-138`).

## Endpoints

| Method / path | Handler, mục đích; request → response | Quyền, lỗi và thay đổi |
|---|---|---|
| GET `/api/inventory/shows/{showId}/availability` | Lambda trong `InventoryEndpoints.MapInventoryEndpoints`; `showId` là ID của show; không có body. Trả `ShowId`, `SnapshotVersion`, thời điểm `ServerTime`, danh sách ghế `Seats` và nhóm vé GA `Buckets`. Mỗi ghế cho biết inventory unit cùng trạng thái/số ghế; mỗi bucket cho biết capacity còn lại theo dữ liệu đang bán (`production/backend/src/Modules/Ticketing.Inventory/Api/InventoryEndpoints.cs:24-97`). | Nếu show không được `IShowAccessibilityChecker` cho phép truy cập thì trả 404. Endpoint chỉ đọc: lấy giờ từ database, đọc ghế/bucket và cộng số lượng hold GA hết hạn trở lại vào availability tính toán; không giải phóng hold bằng UPDATE (`production/backend/src/Modules/Ticketing.Inventory/Api/InventoryEndpoints.cs:37-85`). |
| GET `/api/inventory/shows/{showId}/availability-stream` | Lambda SSE; `showId` trên path, không có body. Mở response dạng event stream, gửi event `connected` lúc bắt đầu rồi đẩy các payload availability từ `IAvailabilityBroadcaster` cho đến khi client đóng kết nối (`production/backend/src/Modules/Ticketing.Inventory/Api/InventoryEndpoints.cs:99-141`). | Show không thể subscribe trả 404. Method không gắn authorization; subscription được giải phóng trong `finally` khi kết nối kết thúc/hủy. Response có `Deprecation: true` và `Link` trỏ tới hub SignalR thay thế (`production/backend/src/Modules/Ticketing.Inventory/Api/InventoryEndpoints.cs:112-138`). |

## Luồng xử lý

REST: route kiểm tra show qua `IShowAccessibilityChecker`, lấy giờ database, truy vấn inventory units/buckets và hold còn hiệu lực, rồi dựng snapshot response. SSE: route lặp lại kiểm tra show, subscribe vào `IAvailabilityBroadcaster`, serialize sự kiện thành SSE và dispose subscription khi response bị hủy; không có repository write ở hai route này (`production/backend/src/Modules/Ticketing.Inventory/Api/InventoryEndpoints.cs:31-140`). Chú thích module xác nhận stream SSE là transport legacy, SignalR là hướng đích (`production/backend/src/Modules/Ticketing.Inventory/Api/InventoryEndpoints.cs:14-20`).

## Schema liên quan

Đây là cấu trúc hiện hành theo EF mapping/snapshot; dấu ? là nullable. Quan hệ Show/TicketType/Seat/Booking được biểu diễn bằng ID liên module, không có FK được khai báo trong Inventory context (production/backend/src/Modules/Ticketing.Inventory/Infrastructure/Persistence/InventoryDbContext.cs:11-90).

| Bảng | Cột và kiểu lưu | Khóa, quan hệ, constraint/index |
|---|---|---|
| **inventory_units** | Id, ShowId, TicketTypeId, SeatDefinitionId UUID; RowLabel, SeatNumber varchar(50); Status varchar(32); ActiveHoldId UUID?; HoldExpiresAt, SoldAt timestamp?; Version concurrency token | PK Id; unique (ShowId,SeatDefinitionId); check trạng thái Held phải có ActiveHoldId và HoldExpiresAt; index (ShowId,Status), HoldExpiresAt (InventoryDbContext.cs:19-43). |
| **inventory_buckets** | Id, ShowId, TicketTypeId UUID; SellableCapacity, SoldQuantity, HeldQuantity integer; Version bigint default 0 | PK Id; unique TicketTypeId; check các số lượng không âm và Held + Sold <= Capacity (InventoryDbContext.cs:45-62). |
| **inventory_bucket_holds** | Id, HoldId, BucketId UUID; Quantity integer; ExpiresAt, CreatedAt timestamp; Released bool; SoldAt timestamp? | PK Id; check Quantity > 0; unique có điều kiện (HoldId,BucketId) khi chưa release; index BucketId, ExpiresAt (InventoryDbContext.cs:64-90). |

Mô hình khái niệm: bucket-hold liên kết một Booking hold với inventory bucket và số lượng đã giữ; seat-unit hold áp dụng tương tự cho một ghế. Đây là liên kết logic qua UUID, không có FK liên module trong mapping trên.

### Sơ đồ quan hệ bảng

```mermaid
erDiagram
    INVENTORY_BUCKETS ||--o{ INVENTORY_BUCKET_HOLDS : bucket_id
    INVENTORY_UNITS {
        uuid id PK
        uuid show_id
        uuid ticket_type_id
        uuid seat_definition_id
        string status
        uuid active_hold_id
        timestamptz hold_expires_at
    }
    INVENTORY_BUCKETS {
        uuid id PK
        uuid show_id
        uuid ticket_type_id
        int sellable_capacity
        int sold_quantity
        int held_quantity
        bigint version
    }
    INVENTORY_BUCKET_HOLDS {
        uuid id PK
        uuid hold_id
        uuid bucket_id
        int quantity
        bool released
        timestamptz expires_at
    }
```

Chỉ `inventory_bucket_holds.bucket_id` có FK nội bộ tới bucket. `hold_id`, `show_id`, `ticket_type_id`, seat definition và active hold là UUID liên module/tham chiếu logic, không có FK theo mapping Inventory. Bảng schema phía trên liệt kê đầy đủ cột và check/index.

### Diễn biến schema qua migrations

| Mốc | Thay đổi cấu trúc |
|---|---|
| Khởi tạo | **Trước:** chưa có bảng Inventory. **Sau:** inventory_buckets và inventory_units với unique/index cho show, trạng thái và hold expiry (20260823120909_InitialInventorySchema.cs:14-72). |
| Giữ vé GA | **Trước:** chỉ có bucket tổng và seat unit, chưa có dòng giữ số lượng theo hold. **Sau:** tạo inventory_bucket_holds (HoldId, BucketId, Quantity, ExpiresAt, CreatedAt, Released) cùng index bucket/expiry/hold (20260825143813_AddInventoryBucketHolds.cs:14-47). |
| Chống ghi đồng thời | **Trước:** inventory_buckets chưa có phiên bản để phát hiện cập nhật đồng thời. **Sau:** thêm Version bigint default 0 và cấu hình thành concurrency token (20260926094115_AddInventoryBucketVersion.cs:11-19). |
| Siết dữ liệu bán/giữ | **Trước:** thiếu thời điểm bán cho bucket hold và các check còn lỏng. **Sau:** thêm SoldAt; thay check để seat ở trạng thái Held luôn gắn hold/expiry và bucket không cho HeldQuantity + SoldQuantity vượt SellableCapacity (20261010120000_HardenInventoryConstraints.cs:14-40). |

Migrations và snapshot là lịch sử/định nghĩa schema có thể kiểm tra trong production/backend/src/Modules/Ticketing.Inventory/Infrastructure/Persistence/Migrations/.

## Ghi dữ liệu / side effect

| Endpoint | Database operation | Điều kiện và kết quả |
|---|---|---|
| GET inventory snapshot | SELECT inventory_units / inventory_buckets | Nếu hold hết hạn, chỉ tính lại availability trong response; endpoint không UPDATE/release row (production/backend/src/Modules/Ticketing.Inventory/Api/InventoryEndpoints.cs:42-85). |
| GET availability stream (SSE) | Không ghi database; đọc snapshot và broadcaster subscription | Giữ HTTP stream tới khi client disconnect; không ghi hold (InventoryEndpoints.cs:112-138). |

Các mutation inventory được gọi từ Booking reservation service, không thuộc hai endpoint đã rà soát. Trong phạm vi module API này không có INSERT/UPDATE/DELETE.

## Chưa rõ

SSE có đánh dấu deprecated nhưng không có lịch xóa trong runtime code; trạng thái hỗ trợ thực tế còn tùy rollout client (`production/backend/src/Modules/Ticketing.Inventory/Api/InventoryEndpoints.cs:18-20`).


