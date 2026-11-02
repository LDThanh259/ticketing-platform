# UC21-02 — Tạo URL upload có chữ ký

## Tóm tắt chức năng

Ban tổ chức tạo một upload intent để gửi file trực tiếp tới storage bằng URL có chữ ký. Media xác thực actor, organization, quyền upload, metadata, content type và giới hạn kích thước, sau đó sinh key và yêu cầu provider cấp URL. Chỉ sau khi provider trả URL thành công, service mới insert asset ở trạng thái Pending. Object chưa được xác nhận và chưa có variant tại bước này.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC21-02 |
| Tên | Tạo URL upload có chữ ký |
| Mô tả | Tạo upload intent single-presigned và trả URL tạm để client upload object. |
| Actors | Ban tổ chức: owner hoặc thành viên có quyền upload trong organization. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Client cần upload file mà không stream bytes qua API. |
| Preconditions | Đăng nhập; header organization hợp lệ; quyền `media.assets.upload.org`; owner metadata và file metadata hợp lệ. |
| Postconditions | Có row `media_assets` Pending với storage key; response chứa `mediaId`, URL có chữ ký, thời hạn và strategy PresignedSingle. Chưa có object được xác nhận trong DB. |
| Basic flow | 1. Nhận owner module/entity, tên, content type và size. 2. Kiểm tra upload permission và metadata. 3. Sinh storage key, xin presigned URL từ provider. 4. Tạo và lưu asset Pending. 5. Trả URL cùng thời hạn. |
| Alternative flow | Storage provider Local có thể trả URL nội bộ có chữ ký; client sẽ gửi bytes qua UC21-08. Provider hỗ trợ presigned object upload nhận upload thẳng vào storage. |
| Exception flow | 403 thiếu organization/quyền; Validation khi content type, size hoặc metadata không hợp lệ; lỗi nếu provider không cấp URL thì không insert asset; lỗi DB sau khi URL đã sinh có thể để lại URL dùng được nhưng không có asset. |
| Business rules | Kích thước phải lớn hơn 0 và không vượt `MaxFileSizeBytes`; content type theo whitelist cấu hình; tên file không được là path; owner module tối đa 64 ký tự và không chứa slash/backslash/control character. Response strategy là PresignedSingle. |
| Non-functional requirements | URL có thời hạn theo cấu hình `PresignedUrlExpiryMinutes`; object key không được trả thành trường riêng; provider và DB không có transaction chung. |

## Sequence diagram

![SEQ-UC21-02 — Tạo URL upload có chữ ký](../diagrams/sequence/by-usecase/seq-UC21-02.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC21-02.drawio)

## Bảng dữ liệu liên quan

### `media_assets`

Insert entity mới; không đọc entity đầy đủ trong use case này.

| Cột | Kiểu / ràng buộc | Giá trị |
|---|---|---|
| `Id` | uuid, PK | GUID mới. |
| `OwnerModule` | varchar(64), NOT NULL | Request đã validate. |
| `OwnerEntityId` | uuid NULL | Request; liên kết logic, không FK. |
| `FileName` | varchar(512), NOT NULL | Request đã validate. |
| `ContentType` | varchar(128), NOT NULL | Request trong whitelist. |
| `SizeBytes` | bigint, NOT NULL | Request đã validate. |
| `Checksum` | varchar(64) NULL | NULL khi tạo. |
| `FailureReason` | varchar(1000) NULL | NULL khi tạo. |
| `Kind` | varchar(32), NOT NULL | Suy ra từ prefix `image/`, `video/`, hoặc loại khác. |
| `StorageProvider` | varchar(32), NOT NULL | Provider cấu hình. |
| `StorageKey` | varchar(1024), NOT NULL | Key mới do service sinh. |
| `Status` | varchar(32), NOT NULL | `Pending`. |
| `Visibility` | varchar(16) NULL | Giá trị khởi tạo theo owner module. |
| `PublicMapVersionId` | uuid NULL | NULL; liên kết logic. |
| `CreatedBy` | uuid NULL | Actor hiện tại. |
| `CreatedOrganizationId` | uuid NULL | Header organization sau permission check. |
| `CreatedAt` | timestamptz, NOT NULL | Thời điểm tạo. |
| `DeletedAt` | timestamptz NULL | NULL. |

Index: `(OwnerModule, OwnerEntityId)` và `Status`. Không có FK tới owner module/entity.

## Mapping hành động người dùng và database

### 1. Tạo intent — `POST /api/media/upload-intent`

- **Handler:** `MediaController.CreateUploadIntent` → `MediaService.CreateUploadIntentAsync`.
- **Access:** service yêu cầu đăng nhập; `X-Organization-Id` bắt buộc; quyền `media.assets.upload.org`.
- **Request:** JSON `ownerModule`, `ownerEntityId?`, `fileName`, `contentType`, `sizeBytes`.
- **Response:** 200 `ApiResponse<UploadIntentResponse>` với `mediaId`, `uploadUrl`, `expiresAt`, `strategy=PresignedSingle`.
- **Errors:** 403 context/quyền; validation metadata/content type/size; lỗi provider hoặc database được xử lý ở exception boundary API.
- **Database behavior theo thứ tự:** service xác thực và validate trước; xin URL từ storage provider; nếu không có URL thì ném lỗi và chưa ghi DB. Sau khi có URL, tạo `MediaAsset` và `AddAsync` insert row rồi SaveChanges. Không ghi `media_variants`; không có transaction với storage provider.

SQL tương đương minh họa:

```sql
INSERT INTO media_assets
  ("Id", "OwnerModule", "OwnerEntityId", "FileName", "ContentType", "SizeBytes",
   "Checksum", "FailureReason", "Kind", "StorageProvider", "StorageKey", "Status",
   "Visibility", "PublicMapVersionId", "CreatedBy", "CreatedOrganizationId", "CreatedAt", "DeletedAt")
VALUES
  (:id, :owner_module, :owner_id, :file_name, :content_type, :size_bytes,
   NULL, NULL, :kind, :provider, :storage_key, 'Pending',
   :visibility, NULL, :actor_id, :organization_id, :now, NULL);
```
