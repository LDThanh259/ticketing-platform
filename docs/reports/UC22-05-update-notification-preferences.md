# UC22-05 — Cập nhật kênh và tùy chọn nhận thông báo

## Tóm tắt chức năng

Người dùng đăng nhập cập nhật một preference theo NotificationType. Service đọc row theo user và type, tạo default row nếu thiếu, áp dụng các boolean có giá trị rồi cập nhật UpdatedAt. Khi thiếu row có hai lần SaveChanges và không có explicit transaction giữa insert mặc định với update.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC22-05 |
| Tên | Cập nhật kênh và tùy chọn nhận thông báo |
| Mô tả | Cập nhật các tùy chọn App, Web và Email cho một loại thông báo. |
| Actors | Người dùng đã đăng nhập. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Người dùng lưu một thay đổi preference. |
| Preconditions | Đã đăng nhập và request có NotificationType. |
| Postconditions | Preference của current user được tạo hoặc các cờ được chỉ định được cập nhật. |
| Basic flow | 1. Nhận NotificationType và các boolean nullable. 2. Tìm row theo current UserId và type. 3. Nếu thiếu, tạo default bật cả ba và lưu. 4. Chỉ thay đổi cờ có giá trị, cập nhật UpdatedAt, lưu và trả true. |
| Alternative flow | Giá trị boolean null được giữ nguyên; row mới bắt đầu với cả ba kênh true. |
| Exception flow | 401 nếu thiếu UserId; lỗi database khi lưu thất bại. Unique race trong đường tạo chưa được bắt tại service này. |
| Business rules | Cặp UserId/NotificationType duy nhất; các trường null không ghi đè tùy chọn hiện tại. |
| Non-functional requirements | Không có transaction bao hai lần SaveChanges trên nhánh tạo mới. |

## Sequence diagram

![SEQ-UC22-05 — Cập nhật kênh và tùy chọn nhận thông báo](../diagrams/sequence/by-usecase/seq-UC22-05.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC22-05.drawio)

## Bảng dữ liệu liên quan

### `UserNotificationPreferences`

Tìm kiếm và cập nhật load entity đầy đủ. Nếu chưa có, row được insert trước khi áp dụng request.

| Cột | Kiểu / ràng buộc | Mục đích |
|---|---|---|
| `Id` | uuid, PK | ID preference. |
| `UserId` | uuid, NOT NULL | Current user; không có FK cấu hình trong module. |
| `NotificationType` | text, NOT NULL | Enum lưu dạng chuỗi. |
| `EnableApp` | boolean, NOT NULL | Cập nhật nếu request khác null. |
| `EnableWeb` | boolean, NOT NULL | Cập nhật nếu request khác null. |
| `EnableEmail` | boolean, NOT NULL | Cập nhật nếu request khác null. |
| `CustomSettings` | jsonb | Giữ nguyên; default object rỗng khi tạo mới. |
| `CreatedAt` | timestamptz, NOT NULL | Giữ nguyên khi update. |
| `UpdatedAt` | timestamptz NULL | Đặt UTC now. |

UNIQUE (`UserId`, `NotificationType`); không có FK được cấu hình.

## Mapping hành động người dùng và database

### 1. Cập nhật kênh và tùy chọn nhận thông báo

- **Handler:** `PreferencesController.UpdatePreference` → `UserPreferenceService.UpdatePreferenceAsync`.
- **Access:** `[Authorize]`; UserId lấy từ claims/context, không nhận từ body.
- **Request:** JSON `NotificationType` và các trường nullable `EnableApp?`, `EnableWeb?`, `EnableEmail?`.
- **Response:** 200 `ApiResponse<bool>` với `true`.
- **Errors:** 401 khi thiếu UserId; lỗi ghi không được controller bắt riêng.
- **Database behavior theo thứ tự:** SELECT theo UserId/type. Nếu không có, INSERT preference mặc định với ba cờ true và SaveChanges lần một. Sau đó chỉ áp dụng cờ request khác null, đặt UpdatedAt=UTC now và SaveChanges lần hai. Nếu đã có row, chỉ có lần SaveChanges cập nhật. Không có explicit transaction bao hai lần lưu.

SQL tương đương minh họa EF:

```sql
SELECT * FROM "UserNotificationPreferences"
WHERE "UserId" = :user_id AND "NotificationType" = :type
LIMIT 1;
-- Nếu thiếu: INSERT defaults, rồi cập nhật row vừa tạo.
UPDATE "UserNotificationPreferences"
SET "EnableApp" = COALESCE(:enable_app, "EnableApp"),
    "EnableWeb" = COALESCE(:enable_web, "EnableWeb"),
    "EnableEmail" = COALESCE(:enable_email, "EnableEmail"),
    "UpdatedAt" = :now
WHERE "UserId" = :user_id AND "NotificationType" = :type;
```
