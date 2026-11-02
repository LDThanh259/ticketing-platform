# UC21-01 — Tải trực tiếp ảnh / tệp media

## Tóm tắt chức năng

Ban tổ chức gửi file nhỏ trực tiếp lên Media, kèm owner module/entity và organization đang thao tác. Service kiểm tra đăng nhập, quyền upload, metadata, loại nội dung và kích thước; file được ghi vào storage trước khi lưu metadata. Ảnh được tạo thumbnail và video được đưa vào trạng thái xử lý rồi gửi yêu cầu transcode. Nếu MIME sniff phát hiện nội dung khác loại khai báo, object vừa ghi bị xóa và request bị từ chối.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC21-01 |
| Tên | Tải trực tiếp ảnh / tệp media |
| Mô tả | Upload multipart trực tiếp file tối đa 10 MiB qua API và tạo Media asset. |
| Actors | Ban tổ chức: owner hoặc thành viên có quyền upload trong organization. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Người dùng gửi file cần gắn với owner module/entity. |
| Preconditions | Đăng nhập; `X-Organization-Id` hợp lệ; có `media.assets.upload.org`; file không rỗng. |
| Postconditions | Metadata asset được lưu; image có thumbnail; video được lưu trạng thái Processing để transcode. Object được lưu trong storage. |
| Basic flow | 1. Nhận multipart file và owner metadata. 2. Kiểm tra actor, organization, quyền và file metadata. 3. Tạo storage key, ghi object, sniff MIME. 4. Nếu image tạo thumbnail. 5. Lưu asset và variant; với video gửi yêu cầu transcode. 6. Trả response metadata. |
| Alternative flow | Content type lạ nhưng qua whitelist/config sẽ được phân loại image/video/document theo prefix; nếu sniffer không nhận dạng được thì không bị reject chỉ vì kết quả null. |
| Exception flow | 400 file thiếu/rỗng hoặc metadata/content type/size không hợp lệ; 401 chưa đăng nhập; 403 thiếu organization/quyền; storage hoặc thumbnail lỗi làm request thất bại. MIME mismatch sẽ xóa object gốc trước khi ném validation error. |
| Business rules | Route giới hạn request 10 MiB; service áp dụng `MaxFileSizeBytes` và whitelist cấu hình. Filename không được chứa path; owner module không được chứa slash/backslash/control character. Asset mới có status Pending; finalize đánh dấu Ready trừ video chuyển Processing. |
| Non-functional requirements | Stream file, không đưa storage key vào response; validate magic bytes khi có thể; object storage và database không nằm trong một transaction phân tán. |

## Sequence diagram

![SEQ-UC21-01 — Tải trực tiếp ảnh / tệp media](../diagrams/sequence/by-usecase/seq-UC21-01.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC21-01.drawio)

## Bảng dữ liệu liên quan

### `media_assets`

Metadata asset; insert một entity mới. Các kiểu là PostgreSQL.

| Cột | Kiểu / ràng buộc | Mục đích |
|---|---|---|
| `Id` | uuid, PK | ID asset do domain tạo. |
| `OwnerModule` | varchar(64), NOT NULL | Module sở hữu. |
| `OwnerEntityId` | uuid NULL | ID owner; liên kết logic, không FK xuyên module. |
| `FileName` | varchar(512), NOT NULL | Tên file đã validate. |
| `ContentType` | varchar(128), NOT NULL | MIME khai báo. |
| `SizeBytes` | bigint, NOT NULL | Độ dài file. |
| `Checksum` | varchar(64) NULL | Checksum nếu có. |
| `FailureReason` | varchar(1000) NULL | Lý do lỗi; ban đầu NULL. |
| `Kind` | varchar(32), NOT NULL | Image, Video hoặc Document. |
| `StorageProvider` | varchar(32), NOT NULL | Provider cấu hình. |
| `StorageKey` | varchar(1024), NOT NULL | Key sinh từ owner module, thời điểm, GUID và extension. |
| `Status` | varchar(32), NOT NULL | `Ready`, hoặc `Processing` với video. |
| `Visibility` | varchar(16) NULL | Khởi tạo theo owner module trong domain. |
| `PublicMapVersionId` | uuid NULL | Tham chiếu logic tới Map Definition, ban đầu NULL. |
| `CreatedBy` | uuid NULL | Actor hiện tại. |
| `CreatedOrganizationId` | uuid NULL | Organization từ header đã được Identity permission check. |
| `CreatedAt` | timestamptz, NOT NULL | Thời điểm tạo. |
| `DeletedAt` | timestamptz NULL | Ban đầu NULL. |

Index: `(OwnerModule, OwnerEntityId)` và `Status`. `OwnerEntityId`, `PublicMapVersionId` không có FK xuyên module.

### `media_variants` (chỉ khi image)

Thumbnail object được ghi vào storage; variant được lưu cùng asset khi finalize.

| Cột | Kiểu / ràng buộc | Mục đích |
|---|---|---|
| `Id` | uuid, PK | ID variant. |
| `MediaAssetId` | uuid, NOT NULL; FK `media_assets.Id` ON DELETE CASCADE; index | Asset cha. |
| `VariantType` | varchar(48), NOT NULL | `Thumbnail_200`. |
| `StorageKey` | varchar(1024), NOT NULL | Key thumbnail. |
| `Width`, `Height` | integer NULL | Kích thước tạo bởi image processor. |
| `SizeBytes` | bigint, NOT NULL | Kích thước bytes thumbnail. |

## Mapping hành động người dùng và database

### 1. Upload trực tiếp — `POST /api/media`

- **Handler:** `MediaController.UploadDirect` → `MediaService.CreateDirectUploadAsync` → `FinalizeUploadAsync`.
- **Access:** controller không gắn `[Authorize]`; service tự yêu cầu đăng nhập và quyền `media.assets.upload.org` trong organization từ `X-Organization-Id`.
- **Request:** `multipart/form-data`: `OwnerModule`, `OwnerEntityId?`, `File`; body limit 10 MiB.
- **Response:** 200 `ApiResponse<MediaAssetResponse>` gồm ID, owner, filename, content type, size, kind, status, storage provider, created time và variants (không gồm StorageKey).
- **Errors:** file thiếu/rỗng trả 400; service có thể ném Unauthorized, Forbidden, Validation hoặc lỗi storage/image processor.
- **Database behavior theo thứ tự:** validate quyền/metadata; tạo key và lưu object trước; MIME mismatch thì xóa object rồi dừng, chưa ghi DB. Với image, lưu thumbnail object. Cuối cùng insert `media_assets` và `media_variants` (nếu có) bằng repository; không có transaction bao trùm storage. Video được persist Processing rồi publish `VideoTranscodeRequest`; nếu publish thất bại asset được cập nhật Failed.

SQL tương đương minh họa cho insert EF:

```sql
INSERT INTO media_assets
  ("Id", "OwnerModule", "OwnerEntityId", "FileName", "ContentType", "SizeBytes",
   "Checksum", "FailureReason", "Kind", "StorageProvider", "StorageKey", "Status",
   "Visibility", "PublicMapVersionId", "CreatedBy", "CreatedOrganizationId", "CreatedAt", "DeletedAt")
VALUES
  (:id, :owner_module, :owner_id, :file_name, :content_type, :size_bytes,
   NULL, NULL, :kind, :provider, :storage_key, :status,
   :visibility, NULL, :actor_id, :organization_id, :now, NULL);
-- Chỉ image: object thumbnail được lưu trước câu INSERT này.
INSERT INTO media_variants
  ("Id", "MediaAssetId", "VariantType", "StorageKey", "Width", "Height", "SizeBytes")
VALUES (:variant_id, :asset_id, 'Thumbnail_200', :thumbnail_key, :width, :height, :thumbnail_size);
```
