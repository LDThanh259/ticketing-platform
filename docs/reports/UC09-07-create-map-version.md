# UC09-07 — Tạo phiên bản snapshot của sơ đồ

## Tóm tắt chức năng

Ban tổ chức tạo snapshot bất biến của map live để gắn vào show về sau. API kiểm tra quyền và scope venue, hỗ trợ idempotency bằng `resourceId`, tùy chọn đối chiếu revision `expectedVersion`, rồi serialize toàn bộ map vào `map_versions` trong transaction `SERIALIZABLE`. Sau khi snapshot commit, Media được yêu cầu đánh dấu ảnh nền công khai cho version; đây là side effect ở database riêng, và retry cùng `resourceId` có thể sửa lại side effect nếu lần trước bị gián đoạn. Tạo snapshot chỉ đọc live map, không sửa map live và không bị chặn chỉ vì venue đã được event public sử dụng.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC09-07 |
| Tên | Tạo phiên bản snapshot của sơ đồ |
| Mô tả | Đóng băng map live hiện tại thành version bất biến có ID do client cấp. |
| Actors | Ban tổ chức: owner hoặc thành viên có quyền `catalog.events.update`. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Organizer chuẩn bị version map để gắn vào show. |
| Preconditions | Đăng nhập; permission và organization context hợp lệ; venue thuộc đúng actor/organization; `resourceId` khác empty; map live tồn tại. |
| Postconditions | Có một row `map_versions` bất biến với snapshot JSON, version number tiếp theo và schema version 1; Media image (nếu có) được đánh dấu public cho version sau commit. |
| Basic flow | 1. Kiểm tra permission/scope và request. 2. Kiểm tra replay theo `resourceId`. 3. Nếu chưa tồn tại, đọc live map và so sánh revision tùy chọn. 4. Tính version number, serialize/validate kích thước, insert snapshot. 5. Commit rồi đánh dấu ảnh public và trả 201. |
| Alternative flow | Nếu cùng `resourceId` đã tồn tại cho venue này, trả lại version cũ; khi có `expectedVersion`, snapshot đã lưu phải mang revision đó. Nếu ID thuộc venue khác, trả 409. Replay gọi lại Media để sửa side effect public image còn thiếu. |
| Exception flow | 401 chưa đăng nhập; 403 thiếu quyền/scope; 404 venue hoặc live map không tồn tại; 422 `resourceId`/revision/snapshot sai; 409 revision thay đổi, ID trùng venue khác, hoặc xung đột tạo đồng thời. Nếu Media lỗi sau khi snapshot commit, request lỗi nhưng version vẫn tồn tại và retry cùng `resourceId` có thể hoàn tất side effect. |
| Business rules | `resourceId` là PK và idempotency key; `VersionNumber` tăng theo venue; schema version hiện tại là 1; snapshot tối đa theo `MapDefinitionLimits`; snapshot JSON và version row không được cập nhật/xóa; snapshot có thể tạo trên venue đã được dùng vì thao tác này read-only. |
| Non-functional requirements | Transaction Map Definition `SERIALIZABLE`; unique `(CatalogVenueId, VersionNumber)` bảo vệ cấp số; trigger PostgreSQL chặn UPDATE/DELETE; side effect Media sau commit có thể retry an toàn bằng `resourceId`. |

## Sequence diagram

![SEQ-UC09-07 — Tạo phiên bản snapshot của sơ đồ](../diagrams/sequence/by-usecase/seq-UC09-07.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC09-07.drawio)

## Bảng dữ liệu liên quan

### Map Definition

| Bảng | Cột, kiểu và ràng buộc |
|---|---|
| `map_versions` | `Id uuid` PK; `CatalogVenueId uuid NOT NULL` tham chiếu logic tới Catalog, không FK xuyên module; `VersionNumber integer NOT NULL`, UNIQUE cùng `CatalogVenueId`; `SchemaVersion integer NOT NULL`; `SnapshotJson jsonb NOT NULL`; `CreatedAt timestamptz NOT NULL`. Dùng toàn bộ entity để kiểm tra replay, sau đó ghi row mới. Trigger `map_versions_immutable` chặn UPDATE/DELETE. |
| `map_venue_images` | Đọc `MapImageUrl`, `Rotation` theo venue, sắp xếp bằng `CreatedAt`, `Id`; UNIQUE index `CatalogVenueId`. Không ghi. |
| `map_sections` | Đọc entity đầy đủ khi tạo snapshot: `Id uuid` PK; `CatalogVenueId uuid NOT NULL` có index, không FK xuyên module; `Name varchar(200) NOT NULL`; `Type varchar(32) NOT NULL`; `PolygonPointsJson jsonb NULL`; `Color varchar(32) NULL`; `GaCapacity integer NULL`; CHECK `chk_section_type_capacity`. |
| `map_rows` | Đọc entity đầy đủ: `Id uuid` PK; `SectionId uuid NOT NULL`, FK tới section cascade; `RowLabel varchar(50) NOT NULL`; `DisplayOrder integer NOT NULL`; UNIQUE `(SectionId, RowLabel)`. |
| `map_seat_definitions` | Đọc entity đầy đủ: `Id uuid` PK; `RowId uuid NOT NULL`, FK tới row cascade; `SeatNumber varchar(50) NOT NULL`; `PositionX`, `PositionY numeric(18,4) NULL`; `IsActive boolean NOT NULL`; UNIQUE `(RowId, SeatNumber)`; partial index active. |
| `map_venue_revisions` | Đọc `Version bigint NOT NULL` theo `CatalogVenueId uuid` PK để tạo `VenueMapDto`; `UpdatedAt timestamptz NOT NULL` không được project. Không cập nhật revision. |

Quan hệ Map Definition: `map_sections 1—N map_rows 1—N map_seat_definitions`; các `CatalogVenueId` là tham chiếu logic, không FK xuyên module. Tất cả dữ liệu live chỉ được SELECT trong UC này.

### Catalog scope

`venues`: đọc `OrganizerId uuid NULL` và `OrganizationId uuid NOT NULL` theo `Id uuid` PK; `OrganizerId` có index. Không ghi hay lấy venue lock. Không truy vấn `events`/`shows` để tạo snapshot.

### Media side effect

Media repository nạp `media_assets` cùng `media_variants`; asset được update khi có ảnh nền.

| Bảng / cột | Kiểu | Mục đích và ràng buộc |
|---|---|---|
| `media_assets.Id` | uuid | PK. |
| `OwnerModule` | varchar(64) | NOT NULL, phải `MapDefinition`. |
| `OwnerEntityId` | uuid NULL | Tham chiếu logic tới venue; phải bằng venue hiện tại. |
| `FileName` | varchar(512) | NOT NULL. |
| `ContentType` | varchar(128) | NOT NULL. |
| `SizeBytes` | bigint | NOT NULL. |
| `Checksum` | varchar(64) | NULL. |
| `FailureReason` | varchar(1000) | NULL. |
| `Kind` | varchar(32) | NOT NULL; asset phải là Image. |
| `StorageProvider` | varchar(32) | NOT NULL. |
| `StorageKey` | varchar(1024) | NOT NULL. |
| `Status` | varchar(32) | NOT NULL; phải Ready; có index. |
| `Visibility` | varchar(16) | NULL; được đổi sang `PublicMapVersion`. |
| `PublicMapVersionId` | uuid | NULL; được set thành version ID. |
| `CreatedBy`, `CreatedOrganizationId` | uuid | NULL; dùng kiểm tra scope. |
| `CreatedAt` | timestamptz | NOT NULL. |
| `DeletedAt` | timestamptz | NULL. |
| `media_variants.Id` | uuid | PK. |
| `MediaAssetId` | uuid | NOT NULL, FK tới `media_assets.Id` cascade. |
| `VariantType` | varchar(48) | NOT NULL. |
| `StorageKey` | varchar(1024) | NOT NULL. |
| `Width`, `Height` | integer | NULL. |
| `SizeBytes` | bigint | NOT NULL. |

`media_assets` có index `(OwnerModule, OwnerEntityId)` và `Status`; `media_variants` chỉ được đọc. Media commit tách khỏi Map Definition.

## Mapping hành động người dùng và database

### 1. Tạo snapshot — `POST /api/map/venues/{venueId:guid}/versions`

- **Handler:** `VenueMapsController.CreateVersion` → `VenueMapService.CreateMapVersionAsync` → `DbMapVersionReader`/MediaReader.
- **Access:** authenticated; policy `RequirePermission` và permission `catalog.events.update`; organization context bắt buộc.
- **Request:** body `CreateMapVersionRequest`: `resourceId` GUID bắt buộc, `expectedVersion` long tùy chọn; route `venueId` GUID.
- **Response:** 201 `ApiResponse<MapVersionView>` gồm `versionId`, `venueId`, `versionNumber`, `schemaVersion`, `createdAt`.
- **Errors:** 401; 403 sai scope/quyền; 404 venue/map không có; 422 request hoặc snapshot sai/ quá giới hạn; 409 revision conflict, resource ID đã thuộc venue khác hoặc insert race.
- **Database behavior theo thứ tự:**
  1. Kiểm tra organization context, `resourceId != Guid.Empty`, expected version không âm; đọc `venues.OrganizerId` và `OrganizationId`, đối chiếu actor.
  2. Mở transaction `SERIALIZABLE` tại Map Definition. Đọc `map_versions` theo `resourceId`. Nếu có: kiểm tra đúng venue và revision trong JSON; commit read transaction, gọi Media mark image public để đảm bảo side effect, rồi trả version cũ.
  3. Nếu chưa có, đọc map live: ảnh; section/row/seat đầy đủ; revision (mặc định 0). Nếu không có map trả 404. Nếu `expectedVersion` được gửi, so sánh với live revision.
  4. Đọc `MAX(VersionNumber)` theo venue, cộng 1; serialize `VenueMapDto`, validate kích thước; INSERT row mới với schema version 1; commit. Nếu insert conflict, rollback, tìm replay cùng resource ID và venue; replay thì validate revision/Media, nếu không thì trả conflict.
  5. Sau commit Map Definition, Media đọc asset theo ID, xác thực Ready/owner/scope rồi update `Visibility` và `PublicMapVersionId`. Hai database không có distributed transaction; nếu Media lỗi thì version đã tồn tại, retry cùng resource ID có thể chạy lại bước này.

SQL dưới đây là tương đương minh họa cho EF/LINQ:

```sql
SELECT "OrganizerId" FROM venues WHERE "Id" = :venue_id;
SELECT "OrganizationId" FROM venues WHERE "Id" = :venue_id;

-- Trong transaction SERIALIZABLE Map Definition.
SELECT * FROM map_versions WHERE "Id" = :resource_id LIMIT 1;

SELECT "MapImageUrl", "Rotation"
FROM map_venue_images
WHERE "CatalogVenueId" = :venue_id
ORDER BY "CreatedAt" DESC, "Id" DESC LIMIT 1;
SELECT s.*, r.*, seat.*
FROM map_sections AS s
LEFT JOIN map_rows AS r ON r."SectionId" = s."Id"
LEFT JOIN map_seat_definitions AS seat ON seat."RowId" = r."Id"
WHERE s."CatalogVenueId" = :venue_id;
SELECT "Version" FROM map_venue_revisions WHERE "CatalogVenueId" = :venue_id;
SELECT MAX("VersionNumber") FROM map_versions WHERE "CatalogVenueId" = :venue_id;

INSERT INTO map_versions
  ("Id", "CatalogVenueId", "VersionNumber", "SchemaVersion", "SnapshotJson", "CreatedAt")
VALUES (:resource_id, :venue_id, :next_number, 1, :snapshot_json, :now);

-- Sau khi Map Definition commit; Media repository lưu riêng.
UPDATE media_assets
SET "Visibility" = 'PublicMapVersion', "PublicMapVersionId" = :resource_id
WHERE "Id" = :media_id;
```
