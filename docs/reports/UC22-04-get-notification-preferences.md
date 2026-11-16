# UC22-04 — Xem tùy chọn nhận thông báo

## Tóm tắt chức năng

Người dùng đăng nhập đọc cấu hình cho từng NotificationType. Service duyệt toàn bộ enum; preference chưa tồn tại được tạo với các kênh bật mặc định, nên GET này có thể ghi nhiều row. Unique index theo UserId và NotificationType xử lý race bằng cách đọc lại sau DbUpdateException.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC22-04 |
| Tên | Xem tùy chọn nhận thông báo |
| Mô tả | Trả cấu hình App, Web và Email của từng loại thông báo cho user hiện tại. |
| Actors | Người dùng đã đăng nhập. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Client yêu cầu tùy chọn nhận notification. |
| Preconditions | Đã đăng nhập và có UserId. |
| Postconditions | Trả preference cho tất cả NotificationType; loại chưa có sẽ được khởi tạo với ba kênh bật. |
| Basic flow | 1. Duyệt từng NotificationType. 2. Đọc preference theo UserId và type. 3. Nếu thiếu, tạo mặc định và lưu; khi insert cạnh tranh thất bại thì đọc row đã được request khác tạo. 4. Trả các cờ EnableApp, EnableWeb, EnableEmail. |
| Alternative flow | Nếu request khác đã tạo cùng cặp khóa, bắt DbUpdateException rồi đọc lại. |
| Exception flow | 401 nếu thiếu UserId; lỗi database khác lỗi unique-race được chuyển qua xử lý lỗi chung. |
| Business rules | Mặc định bật App, Web, Email; unique(UserId, NotificationType). Đọc GET có side effect khởi tạo. |
| Non-functional requirements | Mỗi lần lưu mặc định là một SaveChanges riêng theo từng NotificationType; không có transaction bao toàn bộ danh sách. |

## Sequence diagram

![SEQ-UC22-04 — Xem tùy chọn nhận thông báo](../diagrams/sequence/by-usecase/seq-UC22-04.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC22-04.drawio)

## Bảng dữ liệu liên quan

### `UserNotificationPreferences`

Service load entity đầy đủ để tìm preference; nếu thiếu thì insert row mặc định.

| Cột | Kiểu / ràng buộc | Mục đích |
|---|---|---|
| `Id` | uuid, PK | ID preference. |
| `UserId` | uuid, NOT NULL | User hiện tại; không có FK cấu hình trong module. |
| `NotificationType` | text, NOT NULL | Enum được lưu dạng chuỗi. |
| `EnableApp` | boolean, NOT NULL | Mặc định true. |
| `EnableWeb` | boolean, NOT NULL | Mặc định true. |
| `EnableEmail` | boolean, NOT NULL | Mặc định true. |
| `CustomSettings` | jsonb | Mặc định object rỗng. |
| `CreatedAt` | timestamptz, NOT NULL | Thời điểm khởi tạo. |
| `UpdatedAt` | timestamptz NULL | Thời điểm cập nhật, giá trị tạo ban đầu là now. |

UNIQUE (`UserId`, `NotificationType`). Không có FK được cấu hình.

## Mapping hành động người dùng và database

### 1. Xem tùy chọn nhận thông báo

- **Handler:** `PreferencesController.GetPreferences` → `UserPreferenceService.GetPreferenceAsync`.
- **Access:** `[Authorize]`; UserId từ current-user context.
- **Request:** `GET /api/preferences`.
- **Response:** 200 danh sách gồm `NotificationType`, `EnableApp`, `EnableWeb`, `EnableEmail`.
- **Errors:** 401 khi thiếu UserId.
- **Database behavior theo thứ tự:** Với từng enum value, SELECT theo `UserId` và `NotificationType`, materialize entity. Nếu thiếu, INSERT defaults rồi SaveChanges. Nếu SaveChanges ném DbUpdateException, service SELECT lại cùng khóa để xử lý race. Không có transaction bao trùm vòng lặp; lỗi giữa chừng có thể để lại các preference đã tạo trước đó.

SQL tương đương minh họa EF:

```sql
SELECT * FROM "UserNotificationPreferences"
WHERE "UserId" = :user_id AND "NotificationType" = :type
LIMIT 1;
-- Chỉ khi chưa có:
INSERT INTO "UserNotificationPreferences"
  ("Id", "UserId", "NotificationType", "EnableApp", "EnableWeb", "EnableEmail",
   "CustomSettings", "CreatedAt", "UpdatedAt")
VALUES (:id, :user_id, :type, TRUE, TRUE, TRUE, '{}'::jsonb, :now, :now);
-- Khi insert cạnh tranh: đọc lại cặp khóa sau DbUpdateException.
```
