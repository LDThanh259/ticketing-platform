# UC21-08 — Upload bytes qua URL local có chữ ký

## Tóm tắt chức năng

Storage provider Local trả URL upload nội bộ để client gửi raw bytes khi không thể dùng presigned URL của object storage. Endpoint kiểm tra đăng nhập, token chữ ký gắn với key/purpose/method, provider Local, asset Pending, actor tạo asset, organization và permission upload hiện tại. Bytes được ghi trực tiếp vào local storage; endpoint không thay đổi Media database. Sau đó client vẫn cần confirm asset qua UC21-03.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC21-08 |
| Tên | Upload bytes qua URL local có chữ ký |
| Mô tả | Nhận raw bytes tại Local storage transport endpoint đã được ký. |
| Actors | Ban tổ chức: owner hoặc thành viên có quyền upload trong organization. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Client PUT bytes tới URL fallback do upload intent trả về. |
| Preconditions | Authenticated asset creator; token hợp lệ cho key, purpose `upload`, method PUT; Local provider; asset Pending; đúng org và permission upload. |
| Postconditions | Object bytes được lưu tại key; metadata DB chưa đổi. |
| Basic flow | 1. Xác thực user/token. 2. Resolve key để chặn path traversal. 3. Validate chữ ký. 4. Đọc asset theo StorageKey và kiểm tra trạng thái/owner/org/quyền. 5. Stream request body vào local storage. |
| Alternative flow | Không áp dụng cho provider khác Local; trả 404 để không biến route thành storage proxy chung. |
| Exception flow | 401 thiếu auth/token; 400 key/token format sai; 403 token/quyền/owner/status sai; 404 provider/key/asset không có; 500 lỗi I/O. |
| Business rules | Upload chỉ nhận asset Pending; organization và `media.assets.upload.org` được kiểm tra lại tại thời điểm PUT để membership bị thu hồi có hiệu lực; token phải khớp key, purpose và HTTP method. |
| Non-functional requirements | Body limit 100 MiB; `no-store`, `no-referrer`; key được resolve an toàn trước truy cập filesystem; streaming, không buffer toàn body vào database. |

## Sequence diagram

![SEQ-UC21-08 — Upload bytes qua URL local có chữ ký](../diagrams/sequence/by-usecase/seq-UC21-08.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC21-08.drawio)

## Bảng dữ liệu liên quan

### `media_assets`

Đọc row theo `StorageKey`; query tải full entity nhưng không Include variants. Không ghi cột nào.

| Cột | Kiểu / constraint | Mục đích |
|---|---|---|
| `Id` | uuid PK | Asset identity. |
| `OwnerModule` | varchar(64) NOT NULL | Nạp entity. |
| `OwnerEntityId` | uuid NULL | Nạp entity; không FK. |
| `FileName` | varchar(512) NOT NULL | Nạp entity. |
| `ContentType` | varchar(128) NOT NULL | Content type dùng khi Save storage. |
| `SizeBytes` | bigint NOT NULL | Nạp entity. |
| `Checksum` | varchar(64) NULL | Nạp entity. |
| `FailureReason` | varchar(1000) NULL | Nạp entity. |
| `Kind` | varchar(32) NOT NULL | Nạp entity. |
| `StorageProvider` | varchar(32) NOT NULL | Phải `Local`. |
| `StorageKey` | varchar(1024) NOT NULL | Filter bằng key route. |
| `Status` | varchar(32) NOT NULL | Phải `Pending`. |
| `Visibility` | varchar(16) NULL | Nạp entity. |
| `PublicMapVersionId` | uuid NULL | Nạp entity; loose reference. |
| `CreatedBy` | uuid NULL | Phải bằng actor. |
| `CreatedOrganizationId` | uuid NULL | Phải khớp org header; bắt buộc cho upload. |
| `CreatedAt` | timestamptz NOT NULL | Nạp entity. |
| `DeletedAt` | timestamptz NULL | Asset Deleted bị từ chối. |

Index `(OwnerModule, OwnerEntityId)` và `Status`; không có index khai báo riêng cho `StorageKey`.

## Mapping hành động người dùng và database

### 1. Gửi object bytes — `PUT /api/media/internal-upload/{**key}`

- **Handler:** `MediaController.InternalUpload` → `InternalTransfer(key, token, "upload")`.
- **Access:** signed token query `token`, authenticated user là CreatedBy; org header và permission `media.assets.upload.org`.
- **Request:** raw request body; route key; query token; tối đa 100 MiB.
- **Response:** 200 `ApiResponse<bool>` true.
- **Errors:** 401, 400 invalid path/token format, 403 invalid signature/scope/status, 404 non-Local/missing asset, 500 I/O.
- **Database behavior theo thứ tự:** chỉ SELECT `media_assets` theo `StorageKey`; signer/path validation không dùng database. Nếu asset hợp lệ, ghi request stream qua `IStorageProvider.SaveAsync(key, body, asset.ContentType)`. Không có DML và không có DB transaction; lỗi storage không cần database rollback.

SQL tương đương:

```sql
SELECT * FROM media_assets WHERE "StorageKey" = :key LIMIT 1;
-- Không có INSERT/UPDATE/DELETE; bytes được ghi vào Local storage.
```
