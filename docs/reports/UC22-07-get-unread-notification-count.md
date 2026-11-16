# UC22-07 — Xem số thông báo chưa đọc

## Tóm tắt chức năng

Người dùng đăng nhập lấy tổng notification chưa đọc của mình. API thực hiện COUNT trên Notifications với UserId hiện tại và IsRead=false. Endpoint chỉ đọc, không có transaction ghi hoặc side effect nghiệp vụ.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC22-07 |
| Tên | Xem số thông báo chưa đọc |
| Mô tả | Đếm notification chưa đọc thuộc current user. |
| Actors | Người dùng đã đăng nhập. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Client yêu cầu badge count chưa đọc. |
| Preconditions | Đã đăng nhập và có UserId. |
| Postconditions | Trả một số nguyên; database không đổi. |
| Basic flow | 1. Lấy UserId hiện tại. 2. Đếm các row của user có IsRead=false. 3. Trả count. |
| Alternative flow | Không có row phù hợp thì trả 0. |
| Exception flow | 401 nếu thiếu UserId; lỗi truy vấn database qua xử lý lỗi chung. |
| Business rules | Không đếm notification của user khác. |
| Non-functional requirements | Read-only; dùng index composite UserId/IsRead. |

## Sequence diagram

![SEQ-UC22-07 — Xem số thông báo chưa đọc](../diagrams/sequence/by-usecase/seq-UC22-07.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC22-07.drawio)

## Bảng dữ liệu liên quan

### `Notifications`

Chỉ đọc `UserId` và `IsRead` trong phép COUNT.

| Cột | Kiểu / ràng buộc | Mục đích |
|---|---|---|
| `UserId` | uuid, NOT NULL | Điều kiện current user. |
| `IsRead` | boolean, NOT NULL | Điều kiện chưa đọc. |
| `Id` | uuid, PK | Được đếm bởi COUNT(*). |

Index (`UserId`, `IsRead`); các index khác của bảng không tham gia trực tiếp. Không có DML.

## Mapping hành động người dùng và database

### 1. Xem số thông báo chưa đọc

- **Handler:** `NotificationQueryController.GetUnreadCount`.
- **Access:** `[Authorize]`; UserId từ current-user context.
- **Request:** `GET /api/notifications/query/unread-count`.
- **Response:** 200 `ApiResponse<int>`.
- **Errors:** 401 khi thiếu UserId.
- **Database behavior theo thứ tự:** Một COUNT lọc `UserId` hiện tại và `IsRead=false`. Không có DML và không có application-level DML để rollback.

SQL tương đương minh họa EF:

```sql
SELECT COUNT(*)
FROM "Notifications"
WHERE "UserId" = :current_user_id AND "IsRead" = FALSE;
```
