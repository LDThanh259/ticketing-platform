# UC22-08 — Xem danh sách thông báo của mình

## Tóm tắt chức năng

Người dùng đăng nhập xem hộp thư của chính mình với filter tùy chọn theo IsRead và phân trang. Endpoint load entity Notification đầy đủ, sort CreatedAt giảm dần rồi map sang response. Chỉ đọc Notifications; không dùng read model riêng.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC22-08 |
| Tên | Xem danh sách thông báo của mình |
| Mô tả | Liệt kê notification của current user, có thể lọc đã đọc/chưa đọc. |
| Actors | Người dùng đã đăng nhập. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Client mở hoặc tải lại hộp thư. |
| Preconditions | Đã đăng nhập và current-user context có UserId. |
| Postconditions | Trả trang notification; database không đổi. |
| Basic flow | 1. Lọc Notifications theo UserId hiện tại. 2. Thêm IsRead nếu query có giá trị. 3. Đếm tổng, chuẩn hóa paging, load entity theo CreatedAt giảm dần. 4. Map sang NotificationResponse. |
| Alternative flow | Không truyền IsRead thì lấy cả đã đọc và chưa đọc. |
| Exception flow | 401 nếu thiếu UserId; lỗi truy vấn database qua xử lý lỗi chung. |
| Business rules | Không trả notification của user khác; mặc định page=1/pageSize=20. |
| Non-functional requirements | Read-only; entity được load đầy đủ trước mapping. |

## Sequence diagram

![SEQ-UC22-08 — Xem danh sách thông báo của mình](../diagrams/sequence/by-usecase/seq-UC22-08.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC22-08.drawio)

## Bảng dữ liệu liên quan

### `Notifications`

`ToListAsync` materialize toàn bộ mapped entity columns; không có `Include` cho bảng con.

| Cột | Kiểu / ràng buộc | Mục đích |
|---|---|---|
| `Id` | uuid, PK | ID notification. |
| `UserId` | uuid, NOT NULL | Filter theo user. |
| `TemplateId` | uuid NULL, FK | Template đã render. FK → `NotificationTemplates.Id`, RESTRICT. |
| `Content` | jsonb, owned | Snapshot nội dung các kênh. |
| `Type` | text, NOT NULL | Loại notification. |
| `Data` | jsonb | Dữ liệu render. |
| `ActionCode` | varchar(100) NULL | Mã hành động. |
| `Payload` | jsonb | Payload. |
| `Status` | text, NOT NULL | Trạng thái gửi. |
| `Priority` | text, NOT NULL | Mức ưu tiên. |
| `ExpiredAt` | timestamptz NULL | Hạn notification. |
| `IsRead` | boolean, NOT NULL | Filter tùy chọn và response. |
| `ReadAt` | timestamptz NULL | Thời điểm đọc. |
| `CreatedAt` | timestamptz, NOT NULL | Sort giảm dần. |
| `UpdatedAt` | timestamptz NULL | Thời điểm cập nhật. |

Indexes: `UserId`, `Status`, (`UserId`, `IsRead`), `CreatedAt`, `ExpiredAt`. `Logs` và `Attachments` là navigation, không được Include ở query này.

## Mapping hành động người dùng và database

### 1. Xem danh sách thông báo của mình

- **Handler:** `NotificationsController.GetUserNotifications`.
- **Access:** `[Authorize]`; helper lấy UserId từ current-user context.
- **Request:** `GET /api/notifications?isRead=&page=1&pageSize=20`.
- **Response:** 200 `ApiResponse<PagedResult<NotificationResponse>>`.
- **Errors:** 401 nếu không có UserId.
- **Database behavior theo thứ tự:** SELECT COUNT theo `UserId` và tùy chọn `IsRead`; sau đó SELECT entity đầy đủ với cùng filter, ORDER BY `CreatedAt DESC`, OFFSET/LIMIT. Map response trong ứng dụng. Không có DML và không có application-level DML để rollback.

SQL tương đương minh họa EF:

```sql
SELECT COUNT(*) FROM "Notifications"
WHERE "UserId" = :user_id
  AND (:is_read IS NULL OR "IsRead" = :is_read);
SELECT * FROM "Notifications"
WHERE "UserId" = :user_id
  AND (:is_read IS NULL OR "IsRead" = :is_read)
ORDER BY "CreatedAt" DESC OFFSET :skip LIMIT :page_size;
```
