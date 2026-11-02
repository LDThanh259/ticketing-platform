# UC24-05 — Xem danh mục khóa cấu hình thông báo

## Tóm tắt chức năng

Caller có quyền cấu hình xem notification keys, biến hợp lệ và capabilities theo scope. Danh sách lấy từ NotificationKeyCatalog trong memory; quyền được hỏi qua Identity authorization service. Không đọc hoặc ghi Notification database.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC24-05 |
| Tên | Xem danh mục khóa cấu hình thông báo |
| Mô tả | Liệt kê key system/event mà caller được phép xem. |
| Actors | Quản trị viên có quyền global hoặc organizer có EventTemplates. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Caller cần danh mục key trước khi cấu hình. |
| Preconditions | Đã xác thực; có ít nhất một trong SystemTemplates, EventDefaultTemplates, EventTemplates. |
| Postconditions | Trả nhóm key và capability phù hợp quyền. |
| Basic flow | 1. Resolve permissions global và organization. 2. Nếu không có quyền trả Forbid. 3. Lọc key catalog theo capabilities. 4. Trả groups/capabilities. |
| Alternative flow | Chỉ trả nhóm được caller có permission. |
| Exception flow | 401 nếu current user không xác định; 403 nếu không có capability. |
| Business rules | Key catalog tĩnh; không trả nhóm caller không được quản lý. |
| Non-functional requirements | Không cần Notification database; permission resolution qua Identity. |

## Sequence diagram

![SEQ-UC24-05 — Xem danh mục khóa cấu hình thông báo](../diagrams/sequence/by-usecase/seq-UC24-05.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC24-05.drawio)

## Bảng dữ liệu liên quan

Không có bảng Notification được đọc/ghi. Keys lấy từ NotificationKeyCatalog trong memory. Permission evaluation gọi IAuthorizationDecisionService do Identity sở hữu; bảng vật lý permission không được truy cập trực tiếp bởi controller Notification.

## Mapping hành động người dùng và database

### 1. Xem danh mục khóa cấu hình thông báo

- **Handler:** `NotificationConfigController.GetKeys`.
- **Access:** `[Authorize]`; kiểm SystemTemplates/EventDefaultTemplates global và EventTemplates theo X-Organization-Id nếu có.
- **Request:** `GET /api/notification-config/keys`.
- **Response:** 200 object gồm `groups` và `capabilities`.
- **Errors:** 401 current user không xác định; 403 cả ba capability false.
- **Database behavior theo thứ tự:** Resolve permissions qua Identity abstraction; lọc key catalog trong memory. Notification không chạy SQL/ghi DB.

```sql
-- Không có SQL Notification module cho endpoint này.
-- Permission data do Identity abstraction đọc; key catalog nằm trong memory.
```
