# UC21-12 — Xem các phần đã upload để tiếp tục phiên

## Tóm tắt chức năng

Owner xem part metadata đã nhận để tiếp tục upload. API xác thực session qua asset owner/org và quyền upload còn hiệu lực, sau đó chỉ cho liệt kê khi session vẫn InProgress. Part rows được đọc theo session và sắp xếp tăng dần theo PartNumber, response chỉ gồm số part và size. Đây là luồng read-only và không kiểm tra ExpiresAt ở controller.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC21-12 |
| Tên | Xem các phần đã upload để tiếp tục phiên |
| Mô tả | Trả danh sách part metadata của session đang InProgress. |
| Actors | Ban tổ chức: owner hoặc thành viên có quyền upload trong organization. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Client resume session cần đồng bộ part đã ghi nhận. |
| Preconditions | Đăng nhập; session/asset thuộc owner và organization; permission upload còn hiệu lực; session InProgress. |
| Postconditions | Trả các `partNumber` và `sizeBytes` theo thứ tự tăng; database không đổi. |
| Basic flow | 1. Nạp session, asset và kiểm tra owner/quyền. 2. Kiểm tra session status. 3. Query parts theo session, sort PartNumber. 4. Map response DTO. |
| Alternative flow | Session InProgress nhưng đã quá ExpiresAt vẫn qua kiểm tra status nếu cleanup chưa đổi status; endpoint không tự đổi trạng thái. |
| Exception flow | 404 session hoặc asset; 409 status khác InProgress; 401/403 auth/scope/quyền. |
| Business rules | Part list chỉ đọc `media_upload_parts`; không tự hỏi storage provider về danh sách bytes, chỉ trả metadata DB. |
| Non-functional requirements | EF read-only query; response không lộ ETag hoặc storage UploadId. |

## Sequence diagram

![SEQ-UC21-12 — Xem các phần đã upload để tiếp tục phiên](../diagrams/sequence/by-usecase/seq-UC21-12.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC21-12.drawio)

## Bảng dữ liệu liên quan

### `media_upload_sessions`

`GetUploadSessionAsync` đọc full entity theo `Id`: `Id uuid PK`; `MediaAssetId uuid NOT NULL` (liên kết logic, không FK); `UploadId varchar(1024) NOT NULL`; `ChunkSizeBytes bigint NOT NULL`; `TotalParts integer NOT NULL`; `Status varchar(32) NOT NULL`; `ExpiresAt`, `CreatedAt timestamptz NOT NULL`. Không có index khác được khai báo.

### `media_assets` và `media_variants`

`media_assets` full entity + variants được Include để kiểm tra scope: `Id uuid PK`; `OwnerModule varchar(64) NOT NULL`; `OwnerEntityId uuid NULL`; `FileName varchar(512) NOT NULL`; `ContentType varchar(128) NOT NULL`; `SizeBytes bigint NOT NULL`; `Checksum varchar(64) NULL`; `FailureReason varchar(1000) NULL`; `Kind varchar(32) NOT NULL`; `StorageProvider varchar(32) NOT NULL`; `StorageKey varchar(1024) NOT NULL`; `Status varchar(32) NOT NULL`; `Visibility varchar(16) NULL`; `PublicMapVersionId uuid NULL`; `CreatedBy uuid NULL`; `CreatedOrganizationId uuid NULL`; `CreatedAt timestamptz NOT NULL`; `DeletedAt timestamptz NULL`. Indexes `(OwnerModule, OwnerEntityId)`, `Status`; owner/version IDs không FK.

`media_variants`: `Id uuid PK`; `MediaAssetId uuid NOT NULL` FK asset cascade/index; `VariantType varchar(48) NOT NULL`; `StorageKey varchar(1024) NOT NULL`; `Width`, `Height integer NULL`; `SizeBytes bigint NOT NULL`. Được Include nhưng không sửa.

### `media_upload_parts`

`Id uuid PK`; `UploadSessionId uuid NOT NULL` FK session cascade; `PartNumber integer NOT NULL`; `ETag varchar(128) NULL`; `SizeBytes bigint NOT NULL`; `UploadedAt timestamptz NOT NULL`. UNIQUE `(UploadSessionId, PartNumber)`. Query theo UploadSessionId và order PartNumber.

## Mapping hành động người dùng và database

### 1. Liệt kê parts — `GET /api/media/large-upload/{sessionId:guid}/parts`

- **Handler:** `LargeMediaUploadController.ListParts` → `MediaService.GetUploadSessionAsync` → `MediaRepository.GetPartsAsync`.
- **Access:** authenticated owner/org; permission `media.assets.upload.org`.
- **Request:** route session GUID.
- **Response:** 200 `ApiResponse<List<UploadedPartDto>>`; mỗi item có part number và size.
- **Errors:** 404 session/asset; 409 session không InProgress; 401/403 auth hoặc scope.
- **Database behavior theo thứ tự:** SELECT session by ID; SELECT asset+variants by asset ID và validate owner/quyền; controller check status; SELECT parts filtered session, ORDER BY PartNumber. Không DML hoặc rollback.

SQL tương đương minh họa:

```sql
SELECT * FROM media_upload_sessions WHERE "Id" = :session_id;
SELECT a.*, v.* FROM media_assets a LEFT JOIN media_variants v ON v."MediaAssetId" = a."Id"
WHERE a."Id" = :media_asset_id;
SELECT * FROM media_upload_parts WHERE "UploadSessionId" = :session_id ORDER BY "PartNumber";
```
