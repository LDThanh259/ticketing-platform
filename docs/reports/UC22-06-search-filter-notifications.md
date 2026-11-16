# UC22-06 — Tìm kiếm / lọc thông báo của mình

## Tóm tắt chức năng

Người dùng đăng nhập tìm và lọc notification của mình qua query trực tiếp trên Notifications. Bộ lọc gồm text, trạng thái đọc và type; kết quả sắp xếp CreatedAt giảm dần và phân trang. Đây không phải truy vấn Elasticsearch hay một read model riêng.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC22-06 |
| Tên | Tìm kiếm / lọc thông báo của mình |
| Mô tả | Tìm kiếm/lọc hộp thư theo nội dung, trạng thái đọc, loại thông báo và trang. |
| Actors | Người dùng đã đăng nhập. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Client gửi truy vấn lọc hộp thư. |
| Preconditions | Đã đăng nhập và có UserId. |
| Postconditions | Trả PagedResult phù hợp bộ lọc; database không đổi. |
| Basic flow | 1. Bắt đầu query với UserId hiện tại. 2. Nếu có search, dùng ILIKE trên PushTitle/PushContent; áp dụng isRead nếu có. 3. Chỉ áp dụng type khi chuỗi parse được thành NotificationType. 4. Đếm tổng, chuẩn hóa paging, lấy trang theo CreatedAt giảm dần. |
| Alternative flow | Type không parse được bị bỏ qua; page/pageSize được chuẩn hóa bởi PageRequest. |
| Exception flow | 401 nếu thiếu UserId; lỗi query database qua xử lý lỗi chung. |
| Business rules | Mọi truy vấn đều giới hạn UserId; search dùng mẫu %search%; chỉ projection kết quả cần cho query item. |
| Non-functional requirements | Read-only; database có index UserId và CreatedAt, cùng index UserId/IsRead. |

## Sequence diagram

![SEQ-UC22-06 — Tìm kiếm / lọc thông báo của mình](../diagrams/sequence/by-usecase/seq-UC22-06.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC22-06.drawio)

## Bảng dữ liệu liên quan

### `Notifications`

Endpoint project DTO, không materialize NotificationEntity đầy đủ. Đọc `UserId`, nội dung JSONB `Content.PushTitle`/`PushContent`/`PushImageUrl`, `IsRead`, `Type`, `Status`, `ActionCode`, `CreatedAt`; COUNT cũng lọc theo các cột này.

| Cột | Kiểu / ràng buộc | Mục đích |
|---|---|---|
| `Id` | uuid, PK | ID item trong response. |
| `UserId` | uuid, NOT NULL | Cô lập dữ liệu theo user. |
| `Content` | jsonb, owned | Tìm PushTitle/PushContent và trả title/content/image. |
| `Type` | text, NOT NULL | Filter tùy chọn và response. |
| `Status` | text, NOT NULL | Response. |
| `IsRead` | boolean, NOT NULL | Filter tùy chọn và response. |
| `ActionCode` | varchar(100) | Response. |
| `CreatedAt` | timestamptz, NOT NULL | Sort và response. |

PK `Id`. Index: `UserId`, `Status`, (`UserId`, `IsRead`), `CreatedAt`, `ExpiredAt`. FK nullable `TemplateId` → `NotificationTemplates.Id`, ON DELETE RESTRICT.

## Mapping hành động người dùng và database

### 1. Tìm kiếm / lọc thông báo của mình

- **Handler:** `NotificationQueryController.GetNotifications`.
- **Access:** `[Authorize]`; điều kiện query luôn dùng UserId từ current-user context.
- **Request:** `GET /api/notifications/query?search=&isRead=&type=&page=1&pageSize=20`.
- **Response:** 200 `ApiResponse<PagedResult<NotificationQueryItem>>` gồm items và totalCount/page/pageSize.
- **Errors:** 401 khi thiếu UserId; type sai định dạng không phải lỗi, filter type được bỏ.
- **Database behavior theo thứ tự:** Tạo SELECT filter `UserId`. Search dùng ILIKE với pattern `%search%` trên hai trường JSON; thêm điều kiện `IsRead` nếu có và `Type` nếu parse enum thành công. Chạy COUNT, rồi SELECT projection ORDER BY `CreatedAt DESC` với OFFSET/LIMIT. Không có DML và không có application-level DML để rollback.

SQL tương đương minh họa EF; tên đường dẫn JSON phụ thuộc phép dịch Npgsql:

```sql
SELECT COUNT(*)
FROM "Notifications"
WHERE "UserId" = :user_id
  AND (:is_read IS NULL OR "IsRead" = :is_read)
  AND (:type IS NULL OR "Type" = :type)
  AND (:search IS NULL
       OR "Content" ->> 'PushTitle' ILIKE :search_pattern
       OR "Content" ->> 'PushContent' ILIKE :search_pattern);
SELECT "Id", "Content", "Type", "Status", "IsRead", "ActionCode", "CreatedAt"
FROM "Notifications"
WHERE "UserId" = :user_id
  AND (:is_read IS NULL OR "IsRead" = :is_read)
  AND (:type IS NULL OR "Type" = :type)
  AND (:search IS NULL
       OR "Content" ->> 'PushTitle' ILIKE :search_pattern
       OR "Content" ->> 'PushContent' ILIKE :search_pattern)
ORDER BY "CreatedAt" DESC OFFSET :skip LIMIT :page_size;
```
