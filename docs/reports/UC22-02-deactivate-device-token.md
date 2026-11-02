# UC22-02 — Hủy kích hoạt thiết bị nhận push của mình

## Tóm tắt chức năng

Người dùng đăng nhập vô hiệu hóa một device token thuộc tài khoản của mình. API lọc đồng thời theo ID token và UserId hiện tại, sau đó đặt IsActive=false và cập nhật UpdatedAt. Một lần SaveChanges ghi thay đổi; không xóa row.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC22-02 |
| Tên | Hủy kích hoạt thiết bị nhận push của mình |
| Mô tả | Ngừng gửi push đến một thiết bị do user hiện tại sở hữu. |
| Actors | Người dùng đã đăng nhập. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Người dùng yêu cầu hủy kích hoạt một device token. |
| Preconditions | Đã đăng nhập; token ID tồn tại và thuộc UserId hiện tại. |
| Postconditions | Token được giữ lại trong database nhưng IsActive=false. |
| Basic flow | 1. Nhận ID token trên route. 2. Tìm row với Id và UserId hiện tại. 3. Đặt inactive, lưu thay đổi và trả true. |
| Alternative flow | Không có. |
| Exception flow | 401 nếu không có UserId; 404 nếu ID không tồn tại hoặc thuộc user khác; lỗi lưu được chuyển qua xử lý lỗi chung. |
| Business rules | Không xóa token vật lý; phạm vi truy cập luôn gồm UserId hiện tại. |
| Non-functional requirements | Không ghi token FCM vào log hoặc response. |

## Sequence diagram

![SEQ-UC22-02 — Hủy kích hoạt thiết bị nhận push của mình](../diagrams/sequence/by-usecase/seq-UC22-02.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC22-02.drawio)

## Bảng dữ liệu liên quan

### `UserDeviceTokens`

API load entity đầy đủ bằng Id và UserId, sau đó cập nhật `IsActive` và `UpdatedAt`.

| Cột | Kiểu / ràng buộc | Mục đích |
|---|---|---|
| `Id` | uuid, PK | ID token. |
| `UserId` | uuid, NOT NULL | Chủ sở hữu; điều kiện cô lập dữ liệu, không có FK module. |
| `Token` | varchar(500), NOT NULL, UNIQUE | Token không được trả ra. |
| `DeviceType` | text, NOT NULL | Enum lưu dạng chuỗi. |
| `Platform` | varchar(50), NOT NULL | Nền tảng client. |
| `AppVersion` | varchar(50), non-nullable entity property | Phiên bản ứng dụng. |
| `IsActive` | boolean, NOT NULL | Cột cập nhật thành false. |
| `LastUsedAt` | timestamptz, NOT NULL | Thời điểm dùng gần nhất. |
| `CreatedAt` | timestamptz, NOT NULL | Thời điểm tạo. |
| `UpdatedAt` | timestamptz NULL | Đặt bằng UTC hiện tại. |

Index: UNIQUE (`Token`); `UserId`, (`UserId`, `IsActive`), `LastUsedAt`. Không cấu hình FK cho `UserId`.

## Mapping hành động người dùng và database

### 1. Hủy kích hoạt thiết bị nhận push của mình

- **Handler:** `DeviceTokensController.DeactivateToken`.
- **Access:** `[Authorize]`; chỉ row của current user được nhìn thấy.
- **Request:** `DELETE /api/device-tokens/{id:guid}`.
- **Response:** 200 `ApiResponse<bool>` với `true`.
- **Errors:** 401 khi thiếu UserId; 404 khi query không tìm thấy row thuộc user hiện tại.
- **Database behavior theo thứ tự:** SELECT entity theo `Id` AND `UserId`. Nếu không có row thì dừng, không ghi. Nếu có row, domain đặt `IsActive=false` và `UpdatedAt=UTC now` rồi SaveChanges một lần. Đây là cập nhật trạng thái, không phải DELETE.

SQL tương đương minh họa EF:

```sql
SELECT * FROM "UserDeviceTokens"
WHERE "Id" = :id AND "UserId" = :current_user_id
LIMIT 1;
UPDATE "UserDeviceTokens"
SET "IsActive" = FALSE, "UpdatedAt" = :now
WHERE "Id" = :id AND "UserId" = :current_user_id;
```
