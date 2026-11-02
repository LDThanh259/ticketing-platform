# UC21-11 — Upload một phần của tệp lớn

## Tóm tắt chức năng

Owner gửi một part của multipart session bằng raw request body. API kiểm tra session thuộc owner, còn InProgress/chưa hết hạn, part number nằm trong range, và Content-Length hợp lệ trước khi upload bytes tới storage. Sau khi storage trả ETag, Media thay metadata part cũ cùng cặp session/part (nếu retry) bằng row mới. Storage write và database write tách rời; nếu lưu ETag thất bại, object part có thể đã tồn tại ở provider.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC21-11 |
| Tên | Upload một phần của tệp lớn |
| Mô tả | Gửi một part theo số thứ tự vào multipart upload đang hoạt động. |
| Actors | Ban tổ chức: owner hoặc thành viên có quyền upload trong organization. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Client gửi part N của session multipart. |
| Preconditions | Đăng nhập; session thuộc owner/org; permission upload còn hiệu lực; session InProgress và chưa hết hạn; part number hợp lệ. |
| Postconditions | Bytes được gửi cho provider và `media_upload_parts` chứa ETag/size của part. |
| Basic flow | 1. Load session/asset và xác thực owner. 2. Kiểm tra session, part range và Content-Length. 3. Stream body tới provider. 4. Ghi hoặc thay metadata part. 5. Trả part number và size. |
| Alternative flow | Retry cùng part number xóa row metadata cũ rồi insert row mới sau khi storage upload hoàn tất. |
| Exception flow | 404 session; 409 session không InProgress/hết hạn; 400 part range hoặc Content-Length sai; 403 owner/org/quyền; provider hoặc DB lỗi. |
| Business rules | Part number từ 1 đến TotalParts; content length >0 và <= ChunkSizeBytes; mọi part trừ part cuối phải đúng ChunkSizeBytes. Part metadata unique theo `(UploadSessionId, PartNumber)`. |
| Non-functional requirements | Request limit 100 MiB; stream body; metadata lưu sau provider upload; không có transaction phân tán storage/database. |

## Sequence diagram

![SEQ-UC21-11 — Upload một phần của tệp lớn](../diagrams/sequence/by-usecase/seq-UC21-11.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC21-11.drawio)

## Bảng dữ liệu liên quan

### `media_upload_sessions`

`GetUploadSessionAsync` tải full entity theo PK.

| Cột | Kiểu / constraint | Mục đích |
|---|---|---|
| `Id` | uuid PK | Session route ID. |
| `MediaAssetId` | uuid NOT NULL | Asset link logic; không FK khai báo. |
| `UploadId` | varchar(1024) NOT NULL | Storage multipart upload ID. |
| `ChunkSizeBytes` | bigint NOT NULL | Content length limit. |
| `TotalParts` | integer NOT NULL | Part number range. |
| `Status` | varchar(32) NOT NULL | Phải InProgress. |
| `ExpiresAt` | timestamptz NOT NULL | Phải lớn hơn giờ hiện tại. |
| `CreatedAt` | timestamptz NOT NULL | Session creation time. |

### `media_assets`

Repository tải toàn entity cùng variants theo `MediaAssetId`: `Id uuid PK`; `OwnerModule varchar(64) NOT NULL`; `OwnerEntityId uuid NULL`; `FileName varchar(512) NOT NULL`; `ContentType varchar(128) NOT NULL`; `SizeBytes bigint NOT NULL`; `Checksum varchar(64) NULL`; `FailureReason varchar(1000) NULL`; `Kind varchar(32) NOT NULL`; `StorageProvider varchar(32) NOT NULL`; `StorageKey varchar(1024) NOT NULL`; `Status varchar(32) NOT NULL`; `Visibility varchar(16) NULL`; `PublicMapVersionId uuid NULL`; `CreatedBy uuid NULL`; `CreatedOrganizationId uuid NULL`; `CreatedAt timestamptz NOT NULL`; `DeletedAt timestamptz NULL`. Indexes `(OwnerModule, OwnerEntityId)`, `Status`. Chỉ đọc trong endpoint.

`media_variants`: `Id uuid PK`; `MediaAssetId uuid NOT NULL` FK asset cascade/index; `VariantType varchar(48) NOT NULL`; `StorageKey varchar(1024) NOT NULL`; `Width`, `Height integer NULL`; `SizeBytes bigint NOT NULL`. Load qua Include, không sửa.

### `media_upload_parts`

| Cột | Kiểu / constraint | Mục đích |
|---|---|---|
| `Id` | uuid PK | Row metadata mới. |
| `UploadSessionId` | uuid NOT NULL; FK `media_upload_sessions.Id` ON DELETE CASCADE | Session. |
| `PartNumber` | integer NOT NULL | Part index; UNIQUE cùng UploadSessionId. |
| `ETag` | varchar(128) NULL | ETag từ provider. |
| `SizeBytes` | bigint NOT NULL | Request Content-Length. |
| `UploadedAt` | timestamptz NOT NULL | Thời điểm row tạo. |

## Mapping hành động người dùng và database

### 1. Upload một part — `PUT /api/media/large-upload/{sessionId:guid}/parts/{partNumber:int}`

- **Handler:** `LargeMediaUploadController.UploadPart` → `MediaService.GetUploadSessionAsync` → chunked provider / `MediaRepository.AddPartAsync`.
- **Access:** authenticated owner; org header match; permission `media.assets.upload.org`.
- **Request:** raw body, route `sessionId`, `partNumber`; Content-Length bắt buộc; limit 100 MiB.
- **Response:** 200 `UploadedPartDto` gồm `partNumber`, `sizeBytes`.
- **Errors:** 404 session; 409 status/expiry; 400 invalid range/length; 403 scope/quyền; provider/DB errors.
- **Database behavior theo thứ tự:** service SELECT session rồi SELECT asset + variants để check owner/org/permission; controller đọc asset+variants lần nữa để lấy storage key. Sau khi validate request, provider UploadPart lưu bytes và trả ETag. Repository SELECT existing part theo `(UploadSessionId, PartNumber)`; nếu có thì DELETE row cũ, rồi INSERT row mới và SaveChanges. Không có transaction bao storage và DB.

SQL tương đương minh họa:

```sql
SELECT * FROM media_upload_sessions WHERE "Id" = :session_id;
SELECT a.*, v.* FROM media_assets a LEFT JOIN media_variants v ON v."MediaAssetId" = a."Id"
WHERE a."Id" = :media_asset_id;
-- Controller đọc lại asset sau khi GetUploadSessionAsync đã validate owner.
SELECT a.*, v.* FROM media_assets a LEFT JOIN media_variants v ON v."MediaAssetId" = a."Id"
WHERE a."Id" = :media_asset_id;
SELECT * FROM media_upload_parts
WHERE "UploadSessionId" = :session_id AND "PartNumber" = :part_number;
DELETE FROM media_upload_parts
WHERE "UploadSessionId" = :session_id AND "PartNumber" = :part_number;
INSERT INTO media_upload_parts ("Id", "UploadSessionId", "PartNumber", "ETag", "SizeBytes", "UploadedAt")
VALUES (:id, :session_id, :part_number, :etag, :size_bytes, :now);
```
