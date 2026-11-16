# UC21-10 — Khởi tạo phiên upload tệp lớn

## Tóm tắt chức năng

Ban tổ chức khởi tạo multipart upload cho file lớn hơn ngưỡng presigned single. Media kiểm tra quyền, file metadata và provider hỗ trợ chunk; provider mở multipart upload trước khi database ghi asset Pending và session InProgress. Session lưu upload ID, chunk size, số part và thời hạn. Ba hệ thống storage, asset row và session row không nằm trong một transaction chung nên lỗi ở bước sau có thể để lại upload/asset dở dang.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC21-10 |
| Tên | Khởi tạo phiên upload tệp lớn |
| Mô tả | Tạo object multipart và session metadata để upload file theo nhiều part. |
| Actors | Ban tổ chức: owner hoặc thành viên có quyền upload trong organization. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Client cần upload file vượt ngưỡng presigned single. |
| Preconditions | Đăng nhập; org header; upload permission; file metadata/content type/size hợp lệ; storage provider hỗ trợ chunked upload. |
| Postconditions | Có Pending media asset, InProgress upload session và storage multipart upload ID. |
| Basic flow | 1. Validate actor/org/permission và request. 2. Mở multipart upload ở provider. 3. Tính total parts và expiry. 4. Insert media asset. 5. Insert session. 6. Trả session/media IDs và chunk geometry. |
| Alternative flow | Provider không hỗ trợ chunked upload thì request lỗi trước khi tạo DB rows. |
| Exception flow | 403 organization/quyền; Validation khi dưới ngưỡng, sai metadata hoặc size; provider error; DB error có thể để lại multipart upload hoặc asset không có session. |
| Business rules | `SizeBytes` phải lớn hơn `PresignedSingleMaxBytes`; `TotalParts=ceil(SizeBytes/ChunkSizeBytes)`; session bắt đầu `InProgress`; expiry theo `SessionExpiryHours`. |
| Non-functional requirements | Không có distributed transaction; triển khai cleanup worker cho session hết hạn; file bytes không đi qua endpoint khởi tạo. |

## Sequence diagram

![SEQ-UC21-10 — Khởi tạo phiên upload tệp lớn](../diagrams/sequence/by-usecase/seq-UC21-10.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC21-10.drawio)

## Bảng dữ liệu liên quan

### `media_assets`

Insert entity mới: `Id uuid PK`; `OwnerModule varchar(64) NOT NULL`; `OwnerEntityId uuid NULL`; `FileName varchar(512) NOT NULL`; `ContentType varchar(128) NOT NULL`; `SizeBytes bigint NOT NULL`; `Checksum varchar(64) NULL`; `FailureReason varchar(1000) NULL`; `Kind varchar(32) NOT NULL`; `StorageProvider varchar(32) NOT NULL`; `StorageKey varchar(1024) NOT NULL`; `Status varchar(32) NOT NULL` (`Pending`); `Visibility varchar(16) NULL`; `PublicMapVersionId uuid NULL`; `CreatedBy uuid NULL`; `CreatedOrganizationId uuid NULL`; `CreatedAt timestamptz NOT NULL`; `DeletedAt timestamptz NULL`. Indexes `(OwnerModule, OwnerEntityId)`, `Status`; owner/version IDs không có FK xuyên module.

### `media_upload_sessions`

Insert entity mới; `MediaAssetId` là liên kết logic, migration không định nghĩa FK.

| Cột | Kiểu / constraint | Mục đích |
|---|---|---|
| `Id` | uuid, PK | Session ID. |
| `MediaAssetId` | uuid, NOT NULL | ID asset liên quan, không FK. |
| `UploadId` | varchar(1024), NOT NULL | ID multipart do storage provider tạo. |
| `ChunkSizeBytes` | bigint, NOT NULL | Kích thước chuẩn của part không cuối. |
| `TotalParts` | integer, NOT NULL | Tổng part tính từ request size. |
| `Status` | varchar(32), NOT NULL | `InProgress`. |
| `ExpiresAt` | timestamptz, NOT NULL | Thời hạn session. |
| `CreatedAt` | timestamptz, NOT NULL | Thời điểm tạo. |

Không có index bổ sung được khai báo cho session.

## Mapping hành động người dùng và database

### 1. Khởi tạo upload — `POST /api/media/large-upload/init`

- **Handler:** `LargeMediaUploadController.InitChunked` → `MediaService.InitiateChunkedUploadAsync`.
- **Access:** đăng nhập; `X-Organization-Id`; quyền `media.assets.upload.org`.
- **Request:** JSON `ownerModule`, `ownerEntityId?`, `fileName`, `contentType`, `sizeBytes`.
- **Response:** 200 `InitChunkedUploadResponse`: `sessionId`, `mediaId`, `chunkSizeBytes`, `totalParts`, `expiresAt`.
- **Errors:** 403 context/quyền; validation metadata/size/threshold; unsupported provider hoặc storage/database errors.
- **Database behavior theo thứ tự:** provider `InitiateMultipartUploadAsync`; tạo storage key, tính part count/expiry; `MediaRepository.AddAsync` INSERT asset + SaveChanges; `AddSessionAsync` INSERT session + SaveChanges. Hai insert không chung transaction; nếu session insert lỗi asset và storage multipart còn tồn tại.

SQL tương đương minh họa:

```sql
INSERT INTO media_assets
  ("Id", "OwnerModule", "OwnerEntityId", "FileName", "ContentType", "SizeBytes",
   "Checksum", "FailureReason", "Kind", "StorageProvider", "StorageKey", "Status",
   "Visibility", "PublicMapVersionId", "CreatedBy", "CreatedOrganizationId", "CreatedAt", "DeletedAt")
VALUES
  (:media_id, :owner_module, :owner_id, :file_name, :content_type, :size_bytes,
   NULL, NULL, :kind, :provider, :storage_key, 'Pending',
   :visibility, NULL, :actor_id, :organization_id, :now, NULL);
INSERT INTO media_upload_sessions
  ("Id", "MediaAssetId", "UploadId", "ChunkSizeBytes", "TotalParts", "Status", "ExpiresAt", "CreatedAt")
VALUES (:session_id, :media_id, :storage_upload_id, :chunk_size, :total_parts, 'InProgress', :expires, :now);
```
