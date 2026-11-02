# UC21-13 — Hoàn tất ghép các phần upload

## Tóm tắt chức năng

Owner yêu cầu provider ghép các multipart part thành object cuối. Media xác thực session/asset, xác minh đủ part liên tục từ 1..TotalParts, kích thước từng part và tổng size bằng metadata asset, rồi complete upload tại storage. Sau đó asset được finalize (Ready, hoặc Processing cho video) và session được cập nhật Completed. Các thao tác storage, asset update, RabbitMQ và session update không nằm trong một transaction phân tán; một lỗi giữa chừng có thể để storage/object và DB ở các bước khác nhau.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC21-13 |
| Tên | Hoàn tất ghép các phần upload |
| Mô tả | Validate multipart metadata, yêu cầu storage complete và finalize Media asset/session. |
| Actors | Ban tổ chức: owner hoặc thành viên có quyền upload trong organization. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Client báo đã gửi hết part và yêu cầu complete. |
| Preconditions | Đăng nhập; session thuộc owner/org; quyền upload còn hiệu lực; session không Aborted/Expired; đủ parts hợp lệ. |
| Postconditions | Multipart object hoàn tất; asset Ready hoặc Processing/Failed theo nhánh; session Completed. |
| Basic flow | 1. Load session, asset và parts. 2. Nếu session đã Completed thì replay session. 3. Kiểm tra toàn bộ part number/size. 4. Gửi ordered ETags cho provider complete. 5. Finalize asset. 6. Mark session Completed và trả status asset. |
| Alternative flow | Session Completed trả lại session; controller vẫn đọc asset để trả status. `ExpiresAt` không được kiểm tra trực tiếp trong complete; session InProgress phụ thuộc worker chuyển status sang Expired. Video được đưa Processing và publish transcode; nếu publish thất bại asset được đánh dấu Failed nhưng complete call vẫn có thể tiếp tục ghi session Completed. |
| Exception flow | 404 session/asset; 403 owner/quyền; Conflict session Aborted/Expired; Validation nếu thiếu/duplicate/sai size part; lỗi provider/DB/RabbitMQ theo nhánh. |
| Business rules | Parts phải có đúng `TotalParts`, số thứ tự chính xác 1..N, size dương; mọi part trừ cuối đúng `ChunkSizeBytes`; sum bằng `media_assets.SizeBytes`. |
| Non-functional requirements | Không có transaction xuyên storage/database/RabbitMQ; Finalize asset và update session là hai lần repository SaveChanges riêng. |

## Sequence diagram

![SEQ-UC21-13 — Hoàn tất ghép các phần upload](../diagrams/sequence/by-usecase/seq-UC21-13.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC21-13.drawio)

## Bảng dữ liệu liên quan

### `media_upload_sessions`

Load full entity, sau đó update `Status`:

| Cột | Kiểu / constraint | Mục đích |
|---|---|---|
| `Id` | uuid PK | Session. |
| `MediaAssetId` | uuid NOT NULL | Asset link logic, không FK. |
| `UploadId` | varchar(1024) NOT NULL | ID gửi provider. |
| `ChunkSizeBytes` | bigint NOT NULL | Validate size. |
| `TotalParts` | integer NOT NULL | Validate danh sách. |
| `Status` | varchar(32) NOT NULL | Update sang Completed. |
| `ExpiresAt`, `CreatedAt` | timestamptz NOT NULL | Đọc entity. |

### `media_upload_parts`

Đọc full rows theo session, sắp xếp tăng dần: `Id uuid PK`; `UploadSessionId uuid NOT NULL` FK session cascade; `PartNumber integer NOT NULL`; `ETag varchar(128) NULL`; `SizeBytes bigint NOT NULL`; `UploadedAt timestamptz NOT NULL`; UNIQUE `(UploadSessionId, PartNumber)`.

### `media_assets` và `media_variants`

`media_assets` full entity: `Id uuid PK`; `OwnerModule varchar(64) NOT NULL`; `OwnerEntityId uuid NULL`; `FileName varchar(512) NOT NULL`; `ContentType varchar(128) NOT NULL`; `SizeBytes bigint NOT NULL`; `Checksum varchar(64) NULL`; `FailureReason varchar(1000) NULL`; `Kind varchar(32) NOT NULL`; `StorageProvider varchar(32) NOT NULL`; `StorageKey varchar(1024) NOT NULL`; `Status varchar(32) NOT NULL`; `Visibility varchar(16) NULL`; `PublicMapVersionId uuid NULL`; `CreatedBy uuid NULL`; `CreatedOrganizationId uuid NULL`; `CreatedAt timestamptz NOT NULL`; `DeletedAt timestamptz NULL`. Indexes `(OwnerModule, OwnerEntityId)`, `Status`; update status/failure during finalize.

`media_variants`: `Id uuid PK`; `MediaAssetId uuid NOT NULL` FK asset cascade/index; `VariantType varchar(48) NOT NULL`; `StorageKey varchar(1024) NOT NULL`; `Width`, `Height integer NULL`; `SizeBytes bigint NOT NULL`. Repository Include loads variants, but this complete path does not generate a thumbnail or modify `media_variants`; public thumbnail can fall back to the original image.

## Mapping hành động người dùng và database

### 1. Complete multipart — `POST /api/media/large-upload/{sessionId:guid}/complete`

- **Handler:** `LargeMediaUploadController.Complete` → `MediaService.CompleteChunkedUploadAsync` → `FinalizeUploadAsync`.
- **Access:** authenticated owner/org; permission upload org. Controller sau complete đọc asset metadata lại, yêu cầu owner scope.
- **Request:** route session GUID; body rỗng.
- **Response:** 200 `CompleteUploadResponse`: sessionId, mediaId, status asset.
- **Errors:** 404 session/asset; Forbidden scope/quyền; Conflict session Aborted/Expired; Validation thiếu/sai part; lỗi storage/DB/transcode theo exception path.
- **Database behavior theo thứ tự:** SELECT session; check Completed/Aborted/Expired; SELECT asset+variants; verify owner; SELECT parts theo session ordered. Nếu part hợp lệ, storage Complete với ETags theo part number; finalize asset bằng `UpdateAsync` (và insert variant nếu image); session MarkCompleted rồi `UpdateSessionAsync`; controller gọi `GetAssetAsync` lần nữa. Không có transaction chung; storage complete có thể đã thành công trước DB failure.

SQL tương đương minh họa:

```sql
SELECT * FROM media_upload_sessions WHERE "Id" = :session_id;
SELECT a.*, v.* FROM media_assets a LEFT JOIN media_variants v ON v."MediaAssetId" = a."Id"
WHERE a."Id" = :media_asset_id;
SELECT * FROM media_upload_parts WHERE "UploadSessionId" = :session_id ORDER BY "PartNumber";
UPDATE media_assets SET "Status" = :ready_or_processing WHERE "Id" = :media_asset_id;
UPDATE media_upload_sessions SET "Status" = 'Completed' WHERE "Id" = :session_id;
```
