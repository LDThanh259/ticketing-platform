# UC22-09 — Đánh dấu thông báo đã đọc

## Tóm tắt chức năng

Người dùng đăng nhập đánh dấu một notification thuộc tài khoản mình là đã đọc. Service truy vấn theo cả notification ID và UserId, lưu trạng thái đọc trước rồi yêu cầu SignalR gửi sự kiện NotificationRead. Database update và fanout không nằm trong một transaction phân tán.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC22-09 |
| Tên | Đánh dấu thông báo đã đọc |
| Mô tả | Đặt IsRead và ReadAt cho notification của current user. |
| Actors | Người dùng đã đăng nhập. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Người dùng mở notification hoặc yêu cầu đánh dấu đã đọc. |
| Preconditions | Đã đăng nhập; notification thuộc current user. |
| Postconditions | Notification có IsRead=true; nếu trước đó chưa đọc thì ReadAt và UpdatedAt được đặt UTC now. |
| Basic flow | 1. Tìm notification theo ID và UserId. 2. Nếu thiếu thì trả NotFound. 3. MarkAsRead và SaveChanges. 4. Sau khi lưu, gọi SignalR NotifyNotificationReadAsync. 5. Trả true. |
| Alternative flow | Nếu đã đọc, domain không đổi ReadAt/UpdatedAt nhưng service vẫn lưu rồi gọi SignalR. |
| Exception flow | 401 nếu thiếu UserId; 404 nếu không tìm thấy notification của user. |
| Business rules | Không thể đánh dấu notification của user khác; persistence hoàn tất trước SignalR fanout. |
| Non-functional requirements | Database và realtime fanout không có transaction chung. |

## Sequence diagram

![SEQ-UC22-09 — Đánh dấu thông báo đã đọc](../diagrams/sequence/by-usecase/seq-UC22-09.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC22-09.drawio)

## Bảng dữ liệu liên quan

### `Notifications`

Service load entity đầy đủ theo `Id` và `UserId`. Chỉ cột đọc được cập nhật khi chưa đọc là `IsRead`, `ReadAt`, `UpdatedAt`.

| Cột | Kiểu / ràng buộc | Mục đích |
|---|---|---|
| `Id` | uuid, PK | Điều kiện notification. |
| `UserId` | uuid, NOT NULL | Điều kiện current user. |
| `TemplateId` | uuid NULL, FK → `NotificationTemplates.Id`, RESTRICT | Được load cùng entity. |
| `Content` | jsonb, owned | Được load cùng entity. |
| `Type` | text, NOT NULL | Được load cùng entity. |
| `Data` | jsonb | Được load cùng entity. |
| `ActionCode` | varchar(100) NULL | Được load cùng entity. |
| `Payload` | jsonb | Được load cùng entity. |
| `Status` | text, NOT NULL | Được load cùng entity. |
| `Priority` | text, NOT NULL | Được load cùng entity. |
| `ExpiredAt` | timestamptz NULL | Được load cùng entity. |
| `IsRead` | boolean, NOT NULL | Đặt true nếu chưa đọc. |
| `ReadAt` | timestamptz NULL | Đặt UTC now nếu chuyển trạng thái. |
| `CreatedAt` | timestamptz, NOT NULL | Được load cùng entity. |
| `UpdatedAt` | timestamptz NULL | Đặt UTC now nếu chuyển trạng thái. |

Indexes: `UserId`, `Status`, (`UserId`, `IsRead`), `CreatedAt`, `ExpiredAt`. SignalR không ghi bảng Notification.

## Mapping hành động người dùng và database

### 1. Đánh dấu thông báo đã đọc

- **Handler:** `NotificationsController.MarkAsRead` → `NotificationService.MarkAsReadAsync`.
- **Access:** `[Authorize]`; service giới hạn truy vấn theo user ID lấy từ context.
- **Request:** `PUT /api/notifications/{notificationId:guid}/read`, không có body.
- **Response:** 200 `ApiResponse<bool>` với `true`.
- **Errors:** 401 nếu thiếu UserId; business NotFound được controller chuyển thành problem response 404.
- **Database behavior theo thứ tự:** SELECT entity đầy đủ WHERE `Id`=:notificationId AND `UserId`=:userId. Nếu không có, dừng. Nếu có, đặt `IsRead=true`; khi chuyển từ unread, đặt `ReadAt`/`UpdatedAt`=UTC now; SaveChanges. Sau commit của SaveChanges, gọi SignalR; không có transaction chung và không có rollback DB nếu fanout lỗi.

SQL tương đương minh họa EF:

```sql
SELECT * FROM "Notifications"
WHERE "Id" = :notification_id AND "UserId" = :user_id
LIMIT 1;
UPDATE "Notifications"
SET "IsRead" = TRUE, "ReadAt" = :now, "UpdatedAt" = :now
WHERE "Id" = :notification_id AND "UserId" = :user_id;
-- Sau SaveChanges: SignalR fanout, ngoài transaction database.
```
