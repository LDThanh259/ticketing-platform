# UC21-03 — Xác nhận upload qua URL đã ký

## Tóm tắt chức năng

Owner xác nhận object đã upload bằng presigned URL để Media kiểm tra file và finalize asset. Service tải asset cùng variants, xác thực actor/organization/quyền, đọc object trong storage và đối chiếu kích thước nếu stream seekable cùng MIME sniff. Khi file hợp lệ, image được tạo thumbnail; asset được chuyển Ready, hoặc Processing nếu là video. Nếu kiểm tra size/MIME thất bại, asset được ghi Failed trước khi validation error trả về.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC21-03 |
| Tên | Xác nhận upload qua URL đã ký |
| Mô tả | Xác thực object được upload theo intent và hoàn tất metadata/thumbnail/transcode. |
| Actors | Ban tổ chức: owner hoặc thành viên có quyền upload trong organization. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Client đã PUT object tới URL intent và gửi confirm theo `mediaId`. |
| Preconditions | Đăng nhập; asset tồn tại; asset do actor tạo trong organization hiện tại; actor vẫn còn quyền upload org. |
| Postconditions | Asset Ready với thumbnail nếu image; hoặc Processing và có yêu cầu transcode nếu video. Object sai size/MIME làm asset Failed. |
| Basic flow | 1. Tải asset và variants theo ID. 2. Xác thực owner, organization và permission. 3. Đọc object, kiểm tra size/MIME. 4. Tạo thumbnail nếu image. 5. Finalize asset và trả metadata. |
| Alternative flow | Khi stream không seekable, size không được kiểm tra tại nhánh length; MIME chỉ bị reject khi sniffer trả ra loại khác khai báo. |
| Exception flow | 401 chưa đăng nhập; 403 asset ngoài owner/org hoặc thiếu upload permission; 404 asset không có; validation nếu kích thước/MIME sai; storage/image/transcode lỗi có thể làm request lỗi hoặc asset Failed tùy giai đoạn. |
| Business rules | Chỉ owner hoặc quyền `media.assets.read.global` trong organization mới đọc asset; confirm còn yêu cầu upload permission. MIME mismatch/size mismatch cập nhật `Status=Failed`, `FailureReason` rồi mới ném validation error. |
| Non-functional requirements | Object storage và DB không có distributed transaction; việc tạo thumbnail đồng bộ trước khi finalize. |

## Sequence diagram

![SEQ-UC21-03 — Xác nhận upload qua URL đã ký](../diagrams/sequence/by-usecase/seq-UC21-03.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC21-03.drawio)

## Bảng dữ liệu liên quan

### `media_assets`

`GetByIdAsync` tải toàn entity cùng variants; update các trường trạng thái và failure khi cần.

| Cột | Kiểu / ràng buộc | Vai trò |
|---|---|---|
| `Id` | uuid, PK | Tìm asset. |
| `OwnerModule` | varchar(64), NOT NULL | Scope owner. |
| `OwnerEntityId` | uuid NULL | Owner entity logic. |
| `FileName` | varchar(512), NOT NULL | Metadata response. |
| `ContentType` | varchar(128), NOT NULL | MIME đối chiếu/sniff. |
| `SizeBytes` | bigint, NOT NULL | Size mong đợi. |
| `Checksum` | varchar(64) NULL | Metadata checksum. |
| `FailureReason` | varchar(1000) NULL | Ghi lý do size/MIME mismatch. |
| `Kind` | varchar(32), NOT NULL | Chọn xử lý image/video/document. |
| `StorageProvider` | varchar(32), NOT NULL | Metadata provider. |
| `StorageKey` | varchar(1024), NOT NULL | Key đọc object. |
| `Status` | varchar(32), NOT NULL | Pending → Ready/Processing/Failed. |
| `Visibility` | varchar(16) NULL | Giữ nguyên. |
| `PublicMapVersionId` | uuid NULL | Giữ nguyên tham chiếu logic. |
| `CreatedBy` | uuid NULL | Xác thực owner. |
| `CreatedOrganizationId` | uuid NULL | Xác thực tenant/quyền. |
| `CreatedAt` | timestamptz, NOT NULL | Metadata response. |
| `DeletedAt` | timestamptz NULL | Giữ nguyên. |

Index `(OwnerModule, OwnerEntityId)`, `Status`.

### `media_variants`

Load toàn bộ variants của asset; image confirm thêm variant thumbnail. `Id uuid` PK; `MediaAssetId uuid NOT NULL` FK tới `media_assets.Id` cascade và có index; `VariantType varchar(48) NOT NULL`; `StorageKey varchar(1024) NOT NULL`; `Width`, `Height integer NULL`; `SizeBytes bigint NOT NULL`.

## Mapping hành động người dùng và database

### 1. Confirm — `POST /api/media/{id:guid}/confirm`

- **Handler:** `MediaController.ConfirmPresigned` → `MediaService.ConfirmPresignedUploadAsync` → `FinalizeUploadAsync`.
- **Access:** service yêu cầu đăng nhập, owner/org match hoặc `media.assets.read.global` scoped tới org, và `media.assets.upload.org`.
- **Request:** `id` GUID; body rỗng.
- **Response:** 200 `ApiResponse<MediaAssetResponse>`.
- **Errors:** Unauthorized, Forbidden, NotFound, Validation; storage/image processing/transcode failures propagate through API exception handling.
- **Database behavior theo thứ tự:** `SELECT media_assets` by Id with `media_variants`; check storage object. Size/MIME mismatch: update `Status=Failed`, `FailureReason`, SaveChanges, sau đó throw. Image: write thumbnail object, add variant. Finalize non-video updates asset Ready; video updates Processing, publishes RabbitMQ request, and on publish failure marks asset Failed. Update asset/variant bằng repository SaveChanges; không có transaction bao object storage.

SQL tương đương minh họa:

```sql
SELECT a.*, v.*
FROM media_assets AS a
LEFT JOIN media_variants AS v ON v."MediaAssetId" = a."Id"
WHERE a."Id" = :media_id;
UPDATE media_assets SET "Status" = 'Failed', "FailureReason" = :reason WHERE "Id" = :media_id;
-- Nhánh finalize thành công:
UPDATE media_assets SET "Status" = :ready_or_processing, "FailureReason" = NULL WHERE "Id" = :media_id;
INSERT INTO media_variants ("Id", "MediaAssetId", "VariantType", "StorageKey", "Width", "Height", "SizeBytes")
VALUES (:id, :media_id, 'Thumbnail_200', :key, :width, :height, :size);
```
