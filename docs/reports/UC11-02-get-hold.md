# UC11-02 — Xem giữ chỗ và thời hạn còn lại

## 1. Tóm tắt chức năng

Người mua xem hold của chính mình cùng trạng thái lưu, trạng thái hiệu lực, hạn giữ và các item ghế/GA. Query luôn lọc theo cả hold ID và actor ID; hold không tồn tại và hold thuộc người khác cùng trả 404. Đây là read-only flow, không gia hạn hold và không ghi database.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC11-02 |
| Name | Xem giữ chỗ và thời hạn còn lại |
| Description | Đọc hold cùng item và thời gian server để client hiển thị thời hạn hiệu lực. |
| Actors | Người mua vé đã đăng nhập. |
| Priority | Must have |
| Trigger | GET /api/booking/holds/{id:guid} |
| Preconditions | Authenticated session; hold thuộc actor hiện tại. |
| Postconditions | Không thay đổi dữ liệu; response chỉ chứa thông tin hold và item. |
| Basic flow | Resolve actor → SELECT hold owner-scoped kèm items → đọc CURRENT_TIMESTAMP từ DB → tính effective status → trả response. |
| Alternative flow | Không có. |
| Exception flow | 401 thiếu actor; 404 nếu hold không tồn tại hoặc thuộc actor khác. |
| Business rules | Hold Active nhưng ExpiresAt <= dbNow được trả effectiveStatus=Expired dù worker chưa cập nhật Status; GET không gia hạn hold. |
| Non-functional requirements | Owner filter áp ngay trong query; không lộ sự tồn tại của hold actor khác. |

## 3. Sequence diagram

![UC11-02 — Xem giữ chỗ và thời hạn còn lại](../diagrams/sequence/by-usecase/seq-UC11-02.png)

File chỉnh sửa: [seq-UC11-02.drawio](../diagrams/sequence/by-usecase/seq-UC11-02.drawio).

## 4. Bảng dữ liệu liên quan

### public.holds — entity được load đầy đủ

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK |
| ShowId, ActorId | uuid | NOT NULL; ID liên module, không có FK vật lý |
| Status | varchar(32) | NOT NULL; HoldStatus lưu dạng string |
| ExpiresAt | timestamptz | NOT NULL |
| IdempotencyKey | varchar(255) NULL | Key tạo hold |
| CreatedAt | timestamptz | NOT NULL |
| Indexes | — | ExpiresAt partial khi Status=Active; (ShowId), (ActorId, ShowId), (ActorId, ShowId, ExpiresAt) partial khi Active |

### public.hold_items — entity được load đầy đủ qua Include

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK |
| HoldId | uuid | NOT NULL; FK holds(Id) ON DELETE CASCADE |
| InventoryUnitId, BucketId | uuid NULL | Tham chiếu lỏng tới Inventory; CHECK chỉ một cột có giá trị |
| Quantity | integer | NOT NULL |
| SelectionOrdinal | integer NULL | Ordinal ghế; unique partial (HoldId, SelectionOrdinal) khi khác NULL |
| Index | — | Unique partial (HoldId, BucketId) khi BucketId khác NULL |

Quan hệ vật lý: holds 1:N hold_items. Inventory IDs, ShowId và ActorId không có FK liên module.

## 5. Mapping hành động người dùng và database

### 5.1 Đọc hold → GET /api/booking/holds/{id:guid}

- Handler: `BookingPublicEndpoints.GetHoldAsync` → `BookingQueries.GetHoldAsync`.
- Access: authenticated session; actor lấy từ `ICurrentUserContext`; read rate limit theo actor và IP.
- Request: route `{id}` là UUID.
- Response: 200 `HoldResponse { id, showId, status, effectiveStatus, expiresAt, serverTime, items[] }`; mỗi item gồm inventoryUnitId?, bucketId?, quantity.
- Errors: 401 thiếu actor; 404 `NOT_FOUND` cho không tồn tại hoặc không thuộc actor.
- Đọc/ghi theo thứ tự: SELECT holds theo Id + ActorId với Include hold_items → SELECT CURRENT_TIMESTAMP từ PostgreSQL; không có DML.

~~~sql
-- Tương đương EF Include; owner scope nằm trong WHERE.
SELECT h.*, i.*
FROM "holds" h
LEFT JOIN "hold_items" i ON i."HoldId" = h."Id"
WHERE h."Id" = @holdId AND h."ActorId" = @actorId;
SELECT CURRENT_TIMESTAMP AS "Value";
~~~

- Transaction/lock/rollback: Không mở application transaction, không lấy row lock và không có rollback vì chỉ SELECT. EffectiveStatus được tính trong memory từ Status, ExpiresAt và DB time.
