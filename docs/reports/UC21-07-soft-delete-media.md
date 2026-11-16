# UC21-07 — Xóa mềm media

## Tóm tắt chức năng

Owner xóa mềm asset sau khi Media xác thực quyền sở hữu và kiểm tra ảnh còn được map live hoặc snapshot tham chiếu hay không. Nếu còn reference (hoặc không thể parse một snapshot), API từ chối xóa để tránh làm hỏng sơ đồ. Khi cho phép, Media cập nhật trạng thái Deleted và DeletedAt, đồng thời ghi `media.deleted` vào outbox trong cùng database transaction. Object storage được dọn sau qua consumer, không bị xóa đồng bộ trong request.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC21-07 |
| Tên | Xóa mềm media |
| Mô tả | Đánh dấu asset đã xóa và phát event để dọn object sau, giữ an toàn các ảnh map đang được tham chiếu. |
| Actors | Ban tổ chức: owner hoặc thành viên có quyền read global trong organization. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Owner yêu cầu xóa media asset. |
| Preconditions | Đăng nhập; asset tồn tại; owner/org hoặc permission phù hợp; asset không được live map hay snapshot map tham chiếu. |
| Postconditions | `Status=Deleted`, `DeletedAt` được set và outbox event ghi cùng transaction. Object chưa bị xóa vật lý trong API call. |
| Basic flow | 1. Load asset/variants và validate owner. 2. Nếu đã Deleted thì trả thành công. 3. Đọc map live image URLs và snapshots để kiểm tra reference. 4. Đánh dấu asset Deleted. 5. Persist asset và outbox event trong cùng transaction. |
| Alternative flow | Lặp delete asset đã Deleted là no-op. Nếu asset MapDefinition mà reference reader không được đăng ký, fail closed. |
| Exception flow | 401 chưa đăng nhập; 403 ngoài owner/org; 404 asset không tồn tại; 409 map reference còn tồn tại hoặc không thể kiểm tra reference; DB/outbox lỗi rollback cả asset update và event. |
| Business rules | Scan reference không chỉ dựa `OwnerModule`; kiểm tra mọi live map image và mọi snapshot. JSON snapshot không parse được được coi là có thể đang tham chiếu. Storage keys gồm asset và variant được đính vào event để consumer dọn. |
| Non-functional requirements | Atomic commit giữa media metadata và outbox; object delete eventual qua consumer; không xóa bytes đồng bộ trong request. |

## Sequence diagram

![SEQ-UC21-07 — Xóa mềm media](../diagrams/sequence/by-usecase/seq-UC21-07.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC21-07.drawio)

## Bảng dữ liệu liên quan

### `media_assets` và `media_variants`

Repository load toàn bộ asset cùng variants. `media_assets`: `Id uuid PK`; `OwnerModule varchar(64) NOT NULL`; `OwnerEntityId uuid NULL`; `FileName varchar(512) NOT NULL`; `ContentType varchar(128) NOT NULL`; `SizeBytes bigint NOT NULL`; `Checksum varchar(64) NULL`; `FailureReason varchar(1000) NULL`; `Kind varchar(32) NOT NULL`; `StorageProvider varchar(32) NOT NULL`; `StorageKey varchar(1024) NOT NULL`; `Status varchar(32) NOT NULL`; `Visibility varchar(16) NULL`; `PublicMapVersionId uuid NULL`; `CreatedBy uuid NULL`; `CreatedOrganizationId uuid NULL`; `CreatedAt timestamptz NOT NULL`; `DeletedAt timestamptz NULL`. Indexes `(OwnerModule, OwnerEntityId)`, `Status`. Update logic changes `Status`, `DeletedAt`.

`media_variants`: `Id uuid PK`; `MediaAssetId uuid NOT NULL` FK tới `media_assets.Id` cascade, index; `VariantType varchar(48) NOT NULL`; `StorageKey varchar(1024) NOT NULL`; `Width`, `Height integer NULL`; `SizeBytes bigint NOT NULL`. Đọc StorageKey để đưa vào event.

### `map_venue_images`, `map_versions`

Reference reader query `map_venue_images.MapImageUrl varchar(1000) NOT NULL` từ tất cả venue, sau đó `map_versions.SnapshotJson jsonb NOT NULL` từ tất cả version nếu chưa tìm thấy live reference. `map_venue_images`: `Id uuid PK`, `CatalogVenueId uuid NOT NULL` unique index, `Rotation integer NOT NULL`, `CreatedAt timestamptz NOT NULL`. `map_versions`: `Id uuid PK`, `CatalogVenueId uuid NOT NULL` (loose Catalog ID), `VersionNumber integer NOT NULL`, `SchemaVersion integer NOT NULL`, `CreatedAt timestamptz NOT NULL`, unique `(CatalogVenueId, VersionNumber)`, DB trigger immutable. Tất cả chỉ đọc.

### `outbox_messages`

SQL raw insert chỉ ghi các cột: `id uuid PK`; `aggregate_type text NOT NULL`; `aggregate_id text NOT NULL`; `event_type text NOT NULL`; `payload_json jsonb NOT NULL`; `occurred_at timestamptz NOT NULL DEFAULT now()`; `published_at timestamptz NULL`; `attempts integer NOT NULL DEFAULT 0`; `next_attempt_at timestamptz NOT NULL DEFAULT now()`; `last_error text NULL`; `correlation_id text NULL`. Bảng còn các cột worker `lease_until`, `quarantined_at`, `quarantine_reason`, `dismissed_at`; index pending/retention. Ghi event `media.deleted` với asset ID, owner info, storage key và tập key variant. Không có FK tới media asset.

## Mapping hành động người dùng và database

### 1. Xóa mềm — `DELETE /api/media/{id:guid}`

- **Handler:** `MediaController.Delete` → `MediaService.DeleteAsync` → `MediaRepository.CommitWithOutboxAsync`.
- **Access:** đăng nhập; owner/org hoặc `media.assets.read.global` trong organization.
- **Request:** route `id` GUID.
- **Response:** 200 `ApiResponse<bool>` true; đã Deleted thì no-op vẫn trả thành công.
- **Errors:** Unauthorized, Forbidden, NotFound; Conflict khi reference còn tồn tại/guard thiếu; lỗi lưu DB/outbox làm rollback transaction.
- **Database behavior theo thứ tự:** load `media_assets` và variants, authorization; nếu chưa Deleted thì SELECT mọi `map_venue_images.MapImageUrl`; nếu không tìm thấy live reference, SELECT mọi `map_versions.SnapshotJson`, parse và so media ID. Khi không bị tham chiếu, cập nhật `Status` và `DeletedAt`; `CommitWithOutboxAsync` mở transaction, SaveChanges asset rồi INSERT `outbox_messages`; commit cả hai. Exception rollback. Không xóa object trong storage ở bước này.

SQL tương đương minh họa:

```sql
SELECT a.*, v.* FROM media_assets a
LEFT JOIN media_variants v ON v."MediaAssetId" = a."Id"
WHERE a."Id" = :media_id;
SELECT "MapImageUrl" FROM map_venue_images;
SELECT "SnapshotJson" FROM map_versions;
UPDATE media_assets SET "Status" = 'Deleted', "DeletedAt" = :now WHERE "Id" = :media_id;
INSERT INTO outbox_messages
  (id, aggregate_type, aggregate_id, event_type, payload_json, occurred_at,
   published_at, attempts, next_attempt_at, last_error, correlation_id)
VALUES (:id, 'media', :asset_id, 'media.deleted', :payload::jsonb, now(), NULL, 0, now(), NULL, :correlation_id);
```
