# UC22-10 — Xem thống kê thông báo cá nhân

## Tóm tắt chức năng

Người dùng đăng nhập xem thống kê notification của chính mình. Endpoint chạy các aggregate COUNT theo user, IsRead, Status và GROUP BY Type/Status trên bảng Notifications. Đây là read-only query trực tiếp database.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC22-10 |
| Tên | Xem thống kê thông báo cá nhân |
| Mô tả | Tổng hợp số notification theo trạng thái đọc, trạng thái gửi và loại. |
| Actors | Người dùng đã đăng nhập. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Client yêu cầu thống kê notification cá nhân. |
| Preconditions | Đã đăng nhập và có UserId. |
| Postconditions | Trả total, unread, sent, failed, breakdown theo type/status; database không đổi. |
| Basic flow | 1. Lọc base query theo UserId hiện tại. 2. Đếm tổng, unread, sent, failed. 3. Group theo Type và Status. 4. Trả NotificationStatsResponse. |
| Alternative flow | Không có notification thì các tổng/breakdown rỗng hoặc bằng 0 theo kết quả aggregate. |
| Exception flow | 401 nếu thiếu UserId; lỗi aggregate database qua xử lý lỗi chung. |
| Business rules | Thống kê chỉ bao gồm row có UserId hiện tại. |
| Non-functional requirements | Read-only; aggregate được thực hiện trong database. |

## Sequence diagram

![SEQ-UC22-10 — Xem thống kê thông báo cá nhân](../diagrams/sequence/by-usecase/seq-UC22-10.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC22-10.drawio)

## Bảng dữ liệu liên quan

### `Notifications`

Aggregate chỉ cần đọc `UserId`, `IsRead`, `Status`, `Type` và PK để đếm.

| Cột | Kiểu / ràng buộc | Mục đích |
|---|---|---|
| `Id` | uuid, PK | Đếm row. |
| `UserId` | uuid, NOT NULL | Giới hạn phạm vi. |
| `IsRead` | boolean, NOT NULL | Đếm unread. |
| `Status` | text, NOT NULL | Đếm Sent/Failed và group. |
| `Type` | text, NOT NULL | Group theo loại. |

Indexes `UserId`, `Status`, (`UserId`, `IsRead`), `CreatedAt`, `ExpiredAt`. Không có DML.

## Mapping hành động người dùng và database

### 1. Xem thống kê thông báo cá nhân

- **Handler:** `NotificationsController.GetStats`.
- **Access:** `[Authorize]`; UserId lấy từ current-user context.
- **Request:** `GET /api/notifications/stats`.
- **Response:** 200 `ApiResponse<NotificationStatsResponse>` với TotalNotifications, UnreadCount, SentCount, FailedCount, ByType, ByStatus.
- **Errors:** 401 nếu thiếu UserId.
- **Database behavior theo thứ tự:** SELECT COUNT theo UserId; chạy count riêng cho unread, Sent và Failed; sau đó GROUP BY Type và Status trong cùng phạm vi user. Không có DML và không có application-level DML để rollback.

SQL tương đương minh họa EF:

```sql
SELECT COUNT(*) FROM "Notifications" WHERE "UserId" = :user_id;
SELECT COUNT(*) FROM "Notifications" WHERE "UserId" = :user_id AND NOT "IsRead";
SELECT COUNT(*) FROM "Notifications" WHERE "UserId" = :user_id AND "Status" = 'Sent';
SELECT COUNT(*) FROM "Notifications" WHERE "UserId" = :user_id AND "Status" = 'Failed';
SELECT "Type", COUNT(*) FROM "Notifications" WHERE "UserId" = :user_id GROUP BY "Type";
SELECT "Status", COUNT(*) FROM "Notifications" WHERE "UserId" = :user_id GROUP BY "Status";
```
