# UC22-03 — Xem thiết bị nhận push đang hoạt động

## Tóm tắt chức năng

Người dùng đã đăng nhập xem danh sách thiết bị active thuộc tài khoản của mình. Truy vấn materialize các entity token rồi chỉ trả ID, thông tin thiết bị, lần dùng cuối và TokenHint đã mask. Endpoint chỉ đọc và không trả token thô.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC22-03 |
| Tên | Xem thiết bị nhận push đang hoạt động |
| Mô tả | Liệt kê thiết bị active được đăng ký cho user hiện tại. |
| Actors | Người dùng đã đăng nhập. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Client yêu cầu danh sách thiết bị nhận push. |
| Preconditions | Đã đăng nhập và có UserId trong current-user context. |
| Postconditions | Trả danh sách thiết bị active thuộc current user; database không đổi. |
| Basic flow | 1. Lấy UserId từ current-user context. 2. Đọc các row có UserId đó và IsActive=true. 3. Mask token trong ứng dụng và trả các trường quản lý thiết bị. |
| Alternative flow | Token dài tối đa 12 ký tự được hiển thị thành ****; token dài hơn hiển thị 4 ký tự đầu và cuối. |
| Exception flow | 401 nếu thiếu UserId; lỗi truy vấn database qua xử lý lỗi chung. |
| Business rules | Chỉ trả token hint, không trả token FCM gốc; chỉ lấy row active của current user. |
| Non-functional requirements | Không ghi hoặc phát lộ secret token. |

## Sequence diagram

![SEQ-UC22-03 — Xem thiết bị nhận push đang hoạt động](../diagrams/sequence/by-usecase/seq-UC22-03.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC22-03.drawio)

## Bảng dữ liệu liên quan

### `UserDeviceTokens`

`ToListAsync` load entity đầy đủ; `Mask` chạy sau truy vấn ở ứng dụng.

| Cột | Kiểu / ràng buộc | Mục đích |
|---|---|---|
| `Id` | uuid, PK | ID client dùng để quản lý thiết bị. |
| `UserId` | uuid, NOT NULL | Filter theo current user. |
| `Token` | varchar(500), NOT NULL, UNIQUE | Đọc để tạo hint, không đưa token thô vào response. |
| `DeviceType` | text, NOT NULL | Enum lưu dạng chuỗi. |
| `Platform` | varchar(50), NOT NULL | Nền tảng. |
| `AppVersion` | varchar(50), non-nullable entity property | Phiên bản client. |
| `IsActive` | boolean, NOT NULL | Filter bằng true. |
| `LastUsedAt` | timestamptz, NOT NULL | Trả trong response. |
| `CreatedAt` | timestamptz, NOT NULL | Được load cùng entity, không trả. |
| `UpdatedAt` | timestamptz NULL | Được load cùng entity, không trả. |

Index: UNIQUE (`Token`); `UserId`, (`UserId`, `IsActive`), `LastUsedAt`. Không cấu hình FK cho `UserId`.

## Mapping hành động người dùng và database

### 1. Xem thiết bị nhận push đang hoạt động

- **Handler:** `DeviceTokensController.GetUserTokens`.
- **Access:** `[Authorize]`; chỉ đọc theo UserId hiện tại.
- **Request:** `GET /api/device-tokens`.
- **Response:** 200 danh sách trong `ApiResponse`; mỗi item có `Id`, `TokenHint`, `DeviceType`, `Platform`, `AppVersion`, `LastUsedAt`.
- **Errors:** 401 khi thiếu UserId.
- **Database behavior theo thứ tự:** SELECT entity theo `UserId` AND `IsActive`=true, không tracking. Không có DML và không có application-level DML để rollback; mask token thực hiện sau khi đọc.

SQL tương đương minh họa EF:

```sql
SELECT *
FROM "UserDeviceTokens"
WHERE "UserId" = :current_user_id AND "IsActive" = TRUE;
```
