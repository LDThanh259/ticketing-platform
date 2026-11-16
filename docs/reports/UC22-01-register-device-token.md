# UC22-01 — Đăng ký / cập nhật thiết bị nhận push

## Tóm tắt chức năng

Người dùng đã đăng nhập đăng ký token FCM để nhận push. API lấy UserId từ claims, tra token toàn cục rồi chèn mới hoặc cập nhật thời điểm sử dụng và kích hoạt lại token cũ. Không có transaction bao ngoài một lần SaveChanges; token có unique index.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC22-01 |
| Tên | Đăng ký / cập nhật thiết bị nhận push |
| Mô tả | Đăng ký token FCM của thiết bị hiện tại hoặc làm token đã tồn tại hoạt động trở lại. |
| Actors | Người dùng đã đăng nhập. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Ứng dụng gửi thông tin thiết bị để nhận push. |
| Preconditions | Đã đăng nhập và request có UserId trong current-user context. |
| Postconditions | Token mới được lưu active hoặc token trùng được cập nhật LastUsedAt và có thể được kích hoạt lại. |
| Basic flow | 1. Nhận Token, DeviceType, Platform, AppVersion. 2. Tìm token theo giá trị Token. 3. Nếu có thì cập nhật LastUsedAt, UpdatedAt và Reactivate khi đang inactive; nếu chưa có thì tạo row gắn UserId hiện tại. 4. Lưu và trả true. |
| Alternative flow | Token đã đăng ký: không tạo row mới. |
| Exception flow | 401 nếu không có UserId; lỗi database nếu vi phạm unique index hoặc SaveChanges thất bại. |
| Business rules | Token là duy nhất toàn bảng. Với token đã tồn tại, code không đổi UserId, DeviceType, Platform hoặc AppVersion; chỉ cập nhật thời điểm dùng và trạng thái active. |
| Non-functional requirements | Không ghi token thô vào log; API chỉ nhận người dùng đã xác thực. |

## Sequence diagram

![SEQ-UC22-01 — Đăng ký / cập nhật thiết bị nhận push](../diagrams/sequence/by-usecase/seq-UC22-01.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC22-01.drawio)

## Bảng dữ liệu liên quan

### `UserDeviceTokens`

Lưu thông tin token FCM. Truy vấn tìm token materialize entity đầy đủ; ghi mới hoặc cập nhật một số cột.

| Cột | Kiểu / ràng buộc | Mục đích |
|---|---|---|
| `Id` | uuid, PK | ID do ứng dụng sinh. |
| `UserId` | uuid, NOT NULL | User sở hữu lúc tạo; không có FK cấu hình trong module. |
| `Token` | varchar(500), NOT NULL, UNIQUE | Token FCM. |
| `DeviceType` | text, NOT NULL | Enum lưu dạng chuỗi. |
| `Platform` | varchar(50), NOT NULL | Nền tảng client. |
| `AppVersion` | varchar(50), non-nullable entity property | Phiên bản client. |
| `IsActive` | boolean, NOT NULL | Trạng thái nhận push. |
| `LastUsedAt` | timestamptz, NOT NULL | Thời điểm tạo hoặc đăng ký lại. |
| `CreatedAt` | timestamptz, NOT NULL | Thời điểm tạo row. |
| `UpdatedAt` | timestamptz NULL | Thời điểm đổi trạng thái/thời điểm sử dụng. |

Index: UNIQUE (`Token`); index `UserId`, (`UserId`, `IsActive`), `LastUsedAt`. Không cấu hình FK cho `UserId`.

## Mapping hành động người dùng và database

### 1. Đăng ký / cập nhật thiết bị nhận push

- **Handler:** `DeviceTokensController.RegisterToken`.
- **Access:** `[Authorize]`; UserId lấy từ current-user context.
- **Request:** JSON `Token`, `DeviceType`, `Platform`, `AppVersion`.
- **Response:** 200 `ApiResponse<bool>` với `true`.
- **Errors:** 401 nếu thiếu UserId; unique violation cạnh tranh hoặc lỗi lưu không được controller chuyển thành response nghiệp vụ riêng.
- **Database behavior theo thứ tự:** SELECT theo `Token` và materialize entity. Row có sẵn thì cập nhật `LastUsedAt`, `UpdatedAt`, và `IsActive` nếu cần; không đổi thông tin chủ sở hữu/cấu hình thiết bị. Row chưa có thì INSERT với `UserId` từ claims, active=true và timestamps hiện tại. SaveChanges một lần; không có explicit transaction bao ngoài.

SQL tương đương minh họa EF:

```sql
SELECT * FROM "UserDeviceTokens" WHERE "Token" = :token LIMIT 1;
-- Nếu tìm thấy:
UPDATE "UserDeviceTokens"
SET "LastUsedAt" = :now, "UpdatedAt" = :now, "IsActive" = TRUE
WHERE "Id" = :id;
-- Nếu không tìm thấy:
INSERT INTO "UserDeviceTokens"
  ("Id", "UserId", "Token", "DeviceType", "Platform", "AppVersion", "IsActive",
   "LastUsedAt", "CreatedAt", "UpdatedAt")
VALUES
  (:id, :current_user_id, :token, :device_type, :platform, :app_version,
   TRUE, :now, :now, :now);
```
