# UC21-14 — Hủy phiên upload tệp lớn

## Tóm tắt chức năng

Owner hủy một multipart session chưa hoàn tất. Service yêu cầu đăng nhập, đọc session và nếu session đã Completed/Aborted thì trả no-op; với session khác, nếu provider hỗ trợ chunked thì tải asset, xác thực owner/org/quyền và abort upload tại storage. Sau đó session được đánh dấu Aborted và persist. Asset metadata không bị soft-delete hoặc đổi trạng thái trong luồng này.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC21-14 |
| Tên | Hủy phiên upload tệp lớn |
| Mô tả | Abort multipart object và đặt trạng thái session Aborted. |
| Actors | Ban tổ chức: owner hoặc thành viên có quyền upload trong organization. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Client không tiếp tục upload và yêu cầu hủy session. |
| Preconditions | Đăng nhập; session tồn tại. Khi session chưa Completed/Aborted và provider hỗ trợ chunked, asset tồn tại thì actor phải có owner/org và permission upload. |
| Postconditions | Session chuyển Aborted trừ nhánh Completed/Aborted no-op; asset row không đổi; provider multipart bị abort nếu provider hỗ trợ. |
| Basic flow | 1. Load session. 2. Nếu Completed/Aborted thì no-op. 3. Với provider chunked, load asset và validate owner. 4. Abort storage multipart. 5. Mark session Aborted và update. |
| Alternative flow | Session Expired vẫn đi qua nhánh abort và được chuyển thành Aborted. Provider không implement chunked, hoặc asset không còn tồn tại, thì storage abort và owner check bị bỏ qua nhưng session vẫn được đánh dấu Aborted. |
| Exception flow | 404 session; 401 unauthenticated; 403 owner/org/quyền; storage abort hoặc DB update failure. |
| Business rules | Abort không xóa media asset và không xóa part metadata trực tiếp. Completed hoặc Aborted là idempotent no-op sau khi xác thực user, nhưng trước owner check. |
| Non-functional requirements | Storage và session DB update không nằm trong transaction chung; lỗi DB sau storage abort có thể để session row chưa phản ánh trạng thái provider. |

## Sequence diagram

![SEQ-UC21-14 — Hủy phiên upload tệp lớn](../diagrams/sequence/by-usecase/seq-UC21-14.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC21-14.drawio)

## Bảng dữ liệu liên quan

### `media_upload_sessions`

Load full entity theo ID, update `Status`:

| Cột | Kiểu / constraint | Mục đích |
|---|---|---|
| `Id` | uuid PK | Session ID. |
| `MediaAssetId` | uuid NOT NULL | Liên kết logic asset, không FK. |
| `UploadId` | varchar(1024) NOT NULL | ID dùng abort provider. |
| `ChunkSizeBytes` | bigint NOT NULL | Nạp entity. |
| `TotalParts` | integer NOT NULL | Nạp entity. |
| `Status` | varchar(32) NOT NULL | Đổi sang Aborted trừ no-op. |
| `ExpiresAt`, `CreatedAt` | timestamptz NOT NULL | Nạp entity. |

### `media_assets` và `media_variants`

Khi provider hỗ trợ chunked, `GetByIdAsync` tải full asset cùng variants để xác thực và lấy StorageKey. `media_assets`: `Id uuid PK`; `OwnerModule varchar(64) NOT NULL`; `OwnerEntityId uuid NULL`; `FileName varchar(512) NOT NULL`; `ContentType varchar(128) NOT NULL`; `SizeBytes bigint NOT NULL`; `Checksum varchar(64) NULL`; `FailureReason varchar(1000) NULL`; `Kind varchar(32) NOT NULL`; `StorageProvider varchar(32) NOT NULL`; `StorageKey varchar(1024) NOT NULL`; `Status varchar(32) NOT NULL`; `Visibility varchar(16) NULL`; `PublicMapVersionId uuid NULL`; `CreatedBy uuid NULL`; `CreatedOrganizationId uuid NULL`; `CreatedAt timestamptz NOT NULL`; `DeletedAt timestamptz NULL`. Indexes `(OwnerModule, OwnerEntityId)`, `Status`. `media_variants`: `Id uuid PK`; `MediaAssetId uuid NOT NULL` FK asset cascade/index; `VariantType varchar(48) NOT NULL`; `StorageKey varchar(1024) NOT NULL`; `Width`, `Height integer NULL`; `SizeBytes bigint NOT NULL`. Asset/variants read-only ở endpoint abort.

## Mapping hành động người dùng và database

### 1. Abort session — `DELETE /api/media/large-upload/{sessionId:guid}`

- **Handler:** `LargeMediaUploadController.Abort` → `MediaService.AbortChunkedUploadAsync`.
- **Access:** authenticated; owner/org and upload permission when a chunked provider and asset are present.
- **Request:** route session GUID.
- **Response:** 200 `ApiResponse<bool>` true.
- **Errors:** NotFound session; Unauthorized; Forbidden; storage or DB error.
- **Database behavior theo thứ tự:** SELECT session by Id; if Completed/Aborted return without write. Otherwise, when provider implements `IChunkedStorageProvider`, SELECT asset+variants, check owner and upload permission, call storage Abort. Mark session `Aborted`; repository `UpdateSessionAsync` SaveChanges. No DB transaction spans the storage operation.

SQL tương đương minh họa:

```sql
SELECT * FROM media_upload_sessions WHERE "Id" = :session_id;
SELECT a.*, v.* FROM media_assets a LEFT JOIN media_variants v ON v."MediaAssetId" = a."Id"
WHERE a."Id" = :media_asset_id;
UPDATE media_upload_sessions SET "Status" = 'Aborted' WHERE "Id" = :session_id;
```
