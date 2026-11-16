# UC09-06 — Thiết kế và lưu khu vực, hàng, ghế, ảnh nền

## Tóm tắt chức năng

Ban tổ chức lưu toàn bộ cấu hình map live theo semantics replace-all, giữ lại ID section/row/seat phù hợp và xóa các phần không còn trong payload. Request phải mang đúng một version cụ thể qua `If-Match`; server xác thực scope venue, chặn map legacy đang được event public dùng và kiểm tra tham chiếu ticket/capacity. Catalog giữ row lock cho venue, còn các thay đổi Map Definition nằm trong transaction `SERIALIZABLE`, revision tăng một đơn vị và lỗi trong transaction làm rollback. Ảnh nền được xác thực và attach owner qua Media; thao tác Media là side effect ở database riêng nên không thuộc transaction Map Definition.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC09-06 |
| Tên | Thiết kế và lưu khu vực, hàng, ghế, ảnh nền |
| Mô tả | Thay thế cấu hình map live của venue bằng payload section/row/seat/ảnh nền mới. |
| Actors | Ban tổ chức: owner hoặc thành viên có quyền `catalog.events.update`. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Người dùng lưu thay đổi map editor. |
| Preconditions | Đăng nhập; có organization context và permission; venue thuộc đúng actor/organization; có một strong `If-Match` version cụ thể; payload hợp lệ; không còn event public legacy chưa gắn snapshot. |
| Postconditions | Map live được replace-all, `map_venue_revisions.Version` tăng 1 và trả DTO có ID ổn định/mới. Khi lỗi trong transaction Map Definition, các thay đổi tại DB này được rollback. Media owner attach có thể đã commit riêng nếu lỗi xảy ra sau attach. |
| Basic flow | 1. Kiểm tra `If-Match` và body token. 2. Khóa row venue tại Catalog. 3. Kiểm tra scope và legacy public event. 4. Validate payload, mở transaction serializable Map Definition. 5. Validate/attach ảnh; đồng bộ ảnh, section, row, seat. 6. Tăng revision, SaveChanges, tải DTO và commit. |
| Alternative flow | Section không có ID được match theo tên không phân biệt hoa thường; row match theo label; seat được giữ ID theo số ghế. `removeMapImage=true` xóa ảnh; danh sách `seats` chi tiết nếu có sẽ thay cho `seatCount`. |
| Exception flow | 401 chưa đăng nhập; 403 thiếu quyền/scope hoặc media ngoài scope; 404 venue/media không tồn tại; 428 thiếu `If-Match`; 400 token sai hoặc body token không khớp header; 422 payload/ảnh không hợp lệ; 409 revision conflict, map immutable, section đang được tham chiếu hoặc capacity giảm dưới mức đang dùng. |
| Business rules | Type `0=Ga`, `1=Seated`; GA có `GaCapacity`, Seated dùng active seats. URL ảnh phải là internal Media download route và asset Ready, loại Image, thuộc actor/organization. Không xóa section còn được ticket type draft/pending review tham chiếu; không giảm capacity section dưới capacity ticket type tham chiếu. |
| Non-functional requirements | Giới hạn kích thước request theo `MapDefinitionLimits`; Catalog `SELECT ... FOR UPDATE` bảo vệ lifecycle của venue; Map Definition `SERIALIZABLE` + optimistic revision; giữ stable IDs; tránh ghi nhận dữ liệu map dở dang trong cùng database. |

## Sequence diagram

![SEQ-UC09-06 — Thiết kế và lưu khu vực, hàng, ghế, ảnh nền](../diagrams/sequence/by-usecase/seq-UC09-06.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC09-06.drawio)

## Bảng dữ liệu liên quan

### Map Definition

| Bảng | Cột, kiểu và ràng buộc |
|---|---|
| `map_venue_revisions` | `CatalogVenueId uuid` PK, không FK xuyên module; `Version bigint NOT NULL` là concurrency token; `UpdatedAt timestamptz NOT NULL`. Khi chưa có row, transaction tạo version `0`, sau đó cập nhật lên `1`. |
| `map_venue_images` | `Id uuid` PK; `CatalogVenueId uuid NOT NULL` tham chiếu logic, UNIQUE index theo venue; `MapImageUrl varchar(1000) NOT NULL`; `Rotation integer NOT NULL`; `CreatedAt timestamptz NOT NULL`. ORM tải entity đầy đủ khi đọc ảnh hiện tại. |
| `map_sections` | `Id uuid` PK; `CatalogVenueId uuid NOT NULL` có index, không FK xuyên module; `Name varchar(200) NOT NULL`; `Type varchar(32) NOT NULL`; `PolygonPointsJson jsonb NULL`; `Color varchar(32) NULL`; `GaCapacity integer NULL`; CHECK `chk_section_type_capacity`. Section được đọc cùng toàn bộ Rows/Seats trước khi replace. |
| `map_rows` | `Id uuid` PK; `SectionId uuid NOT NULL` FK `map_sections.Id` ON DELETE CASCADE; `RowLabel varchar(50) NOT NULL`; `DisplayOrder integer NOT NULL`; UNIQUE `(SectionId, RowLabel)`. |
| `map_seat_definitions` | `Id uuid` PK; `RowId uuid NOT NULL` FK `map_rows.Id` ON DELETE CASCADE; `SeatNumber varchar(50) NOT NULL`; `PositionX`, `PositionY numeric(18,4) NULL`; `IsActive boolean NOT NULL`; UNIQUE `(RowId, SeatNumber)`; partial index `IsActive` khi true. |

Quan hệ Map Definition: `map_sections 1—N map_rows 1—N map_seat_definitions`. Dữ liệu Catalog dùng để kiểm tra tham chiếu, không bị ghi bởi use case.

### Catalog scope và tham chiếu

| Bảng | Cột được truy vấn, kiểu và ràng buộc |
|---|---|
| `venues` | `Id uuid` PK; `OrganizerId uuid NULL` (index); `OrganizationId uuid NOT NULL`. Dùng kiểm tra owner/org và khóa row `FOR UPDATE`. |
| `events` | `Id uuid` PK; `VenueId uuid NULL`; `Mode varchar(32)`; `Status varchar(32)`; `ApprovedAt timestamptz NULL`. Dùng phát hiện event offline public hoặc Cancelled đã duyệt còn show chưa gắn map. Không có ghi. |
| `shows` | `Id uuid` PK; `EventId uuid NOT NULL` FK `events.Id` ON DELETE CASCADE; `MapVersionId uuid NULL` (index); `Status varchar(32)`. Dùng lọc show legacy còn hoạt động. |
| `ticket_types` | `Id uuid` PK; `ShowId uuid NOT NULL` FK `shows.Id`; `SeatMapSectionId uuid NULL` có index; `Capacity integer NOT NULL`. `SeatMapSectionId` là tham chiếu logic sang Map Definition, không FK xuyên module. Dùng kiểm tra tham chiếu và capacity. |

### Media side effect

`media_assets` được repository đọc cùng navigation `Variants`; asset có thể được update để attach owner. `media_variants` chỉ được đọc qua Include.

| Bảng / cột | Kiểu | Mục đích và ràng buộc |
|---|---|---|
| `media_assets.Id` | uuid | PK, tìm asset. |
| `OwnerModule` | varchar(64) | NOT NULL; phải là `MapDefinition`. |
| `OwnerEntityId` | uuid NULL | Venue được attach; tham chiếu logic. |
| `FileName` | varchar(512) | NOT NULL. |
| `ContentType` | varchar(128) | NOT NULL. |
| `SizeBytes` | bigint | NOT NULL. |
| `Checksum` | varchar(64) | NULL. |
| `FailureReason` | varchar(1000) | NULL. |
| `Kind` | varchar(32) | NOT NULL; phải là Image. |
| `StorageProvider` | varchar(32) | NOT NULL. |
| `StorageKey` | varchar(1024) | NOT NULL. |
| `Status` | varchar(32) | NOT NULL; phải Ready; có index. |
| `Visibility` | varchar(16) | NULL. |
| `PublicMapVersionId` | uuid | NULL. |
| `CreatedBy`, `CreatedOrganizationId` | uuid | NULL; dùng kiểm tra scope actor/organization. |
| `CreatedAt` | timestamptz | NOT NULL. |
| `DeletedAt` | timestamptz | NULL. |
| `media_variants.Id` | uuid | PK. |
| `MediaAssetId` | uuid | NOT NULL, FK `media_assets.Id` ON DELETE CASCADE. |
| `VariantType` | varchar(48) | NOT NULL. |
| `StorageKey` | varchar(1024) | NOT NULL. |
| `Width`, `Height` | integer | NULL. |
| `SizeBytes` | bigint | NOT NULL. |

`media_assets` có index `(OwnerModule, OwnerEntityId)` và `Status`; `media_variants` được nạp cùng asset, không sửa trong use case này. Media update lưu bằng Media repository/database riêng, không nằm trong transaction Map Definition.

## Mapping hành động người dùng và database

### 1. Replace-all map — `PUT /api/map/venues/{venueId:guid}`

- **Handler:** `VenueMapsController.SaveVenueMap` → `VenueMapService.SaveVenueMapAsync` → `SaveVenueMapLockedAsync`.
- **Access:** authenticated; policy `RequirePermission` và permission `catalog.events.update`; organization context bắt buộc.
- **Request:** `If-Match` chứa đúng một version số nguyên không âm (có thể bọc dấu nháy kép); không nhận wildcard/weak ETag. Body `SaveVenueMapRequest`: `mapImageUrl?`, `mapImageRotation?`, `sections[]` (`id?`, `name`, `type`, `points?`, `color?`, `gaCapacity?`, `rows?`); row có `id?`, `rowLabel`, `displayOrder`, `seatCount`, `seats?`; seat có `seatNumber`, `positionX?`, `positionY?`, `isActive`. Có thể gửi `removeMapImage`, `expectedVersion?`.
- **Response:** 200 `ApiResponse<SaveVenueMapResult>` gồm `venueId`, `version`, sections/rows/seats sau khi lưu.
- **Errors:** 401; 403; 404; 400 header không hợp lệ hoặc token body không khớp; 428 thiếu header; 422 validation; 409 conflict.
- **Database behavior theo thứ tự:**
  1. Controller xác thực header rồi đặt `request.ExpectedVersion` bằng version trong `If-Match`.
  2. Catalog mở transaction và `SELECT ... FOR UPDATE` trên `venues.Id`; gọi logic trong khi giữ row lock. Kiểm tra `OrganizerId`, `OrganizationId`; truy vấn `events`/`shows` để chặn event offline public hoặc Cancelled đã duyệt nhưng còn show chưa hủy, chưa có `MapVersionId`.
  3. Map Definition mở transaction `SERIALIZABLE`. Tạo revision row version 0 nếu thiếu bằng `INSERT ... ON CONFLICT DO NOTHING`, đọc revision và so sánh expected version.
  4. Ảnh: đọc ảnh hiện tại; nếu URL hiệu lực có giá trị, gọi Media để kiểm tra Ready/Image/scope và attach venue làm owner (ghi Media riêng). Xóa, insert hoặc update `map_venue_images` theo request; khi update, chỉ URL/Rotation thay đổi cùng `CreatedAt`.
  5. Load section/row/seat hiện có. Section khớp theo ID; nếu không có ID thì match tên không phân biệt hoa thường. Xóa section stale sau khi Catalog xác nhận không có `ticket_types` draft/pending review đang tham chiếu. Kiểm tra capacity hiện tại trước khi giảm.
  6. Upsert section; đồng bộ rows theo label, seats chi tiết theo `SeatNumber` hoặc sinh/tái sử dụng theo `seatCount`; xóa row/seat thừa. Tăng revision `Version` lên 1 và cập nhật `UpdatedAt`; SaveChanges rồi đọc lại DTO và commit.
  7. Nếu lỗi trước commit Map Definition, rollback thay đổi tại Map Definition. Media attach đã commit riêng có thể còn hiệu lực. Sau khi action thành công, transaction Catalog commit và nhả venue lock.

SQL dưới đây là tương đương minh họa cho EF/LINQ và raw SQL đang dùng:

```sql
-- Catalog: transaction/venue lock bao quanh action.
SELECT * FROM venues WHERE "Id" = :venue_id FOR UPDATE;
SELECT "OrganizerId" FROM venues WHERE "Id" = :venue_id;
SELECT "OrganizationId" FROM venues WHERE "Id" = :venue_id;
SELECT EXISTS (
    SELECT 1 FROM events AS e JOIN shows AS s ON s."EventId" = e."Id"
    WHERE e."VenueId" = :venue_id AND e."Mode" = 'Offline'
      AND (e."Status" IN ('Published', 'Completed')
           OR (e."Status" = 'Cancelled' AND e."ApprovedAt" IS NOT NULL))
      AND s."MapVersionId" IS NULL AND s."Status" <> 'Cancelled'
);
SELECT EXISTS (
    SELECT 1 FROM ticket_types AS t
    JOIN shows AS s ON s."Id" = t."ShowId"
    JOIN events AS e ON e."Id" = s."EventId"
    WHERE t."SeatMapSectionId" = :section_id
      AND s."MapVersionId" IS NULL
      AND e."Status" IN ('Draft', 'PendingReview')
);
SELECT MAX(capacity_by_show.total_capacity)
FROM (
    SELECT t."ShowId", SUM(t."Capacity") AS total_capacity
    FROM ticket_types AS t
    JOIN shows AS s ON s."Id" = t."ShowId"
    JOIN events AS e ON e."Id" = s."EventId"
    WHERE t."SeatMapSectionId" = :section_id
      AND s."MapVersionId" IS NULL
      AND e."Status" IN ('Draft', 'PendingReview')
    GROUP BY t."ShowId"
) AS capacity_by_show;

-- Map Definition: trong transaction SERIALIZABLE.
INSERT INTO map_venue_revisions ("CatalogVenueId", "Version", "UpdatedAt")
VALUES (:venue_id, 0, :now)
ON CONFLICT ("CatalogVenueId") DO NOTHING;
SELECT "Version" FROM map_venue_revisions WHERE "CatalogVenueId" = :venue_id;

SELECT * FROM map_venue_images WHERE "CatalogVenueId" = :venue_id
ORDER BY "CreatedAt" DESC, "Id" DESC LIMIT 1;
SELECT s.*, r.*, seat.*
FROM map_sections AS s
LEFT JOIN map_rows AS r ON r."SectionId" = s."Id"
LEFT JOIN map_seat_definitions AS seat ON seat."RowId" = r."Id"
WHERE s."CatalogVenueId" = :venue_id;

-- Chỉ khi có URL ảnh hiệu lực; repository Media đọc asset cùng variants.
SELECT a.*, v.*
FROM media_assets AS a
LEFT JOIN media_variants AS v ON v."MediaAssetId" = a."Id"
WHERE a."Id" = :media_id;
-- Chỉ khi asset chưa có owner; Media lưu thay đổi trong database riêng.
UPDATE media_assets SET "OwnerEntityId" = :venue_id WHERE "Id" = :media_id;

-- Ảnh: nhánh remove, insert khi chưa có, hoặc update khi URL/góc xoay đổi.
DELETE FROM map_venue_images WHERE "CatalogVenueId" = :venue_id;
INSERT INTO map_venue_images ("Id", "CatalogVenueId", "MapImageUrl", "Rotation", "CreatedAt")
VALUES (:id, :venue_id, :url, :rotation, :now);
UPDATE map_venue_images
SET "MapImageUrl" = :url, "Rotation" = :rotation, "CreatedAt" = :now
WHERE "CatalogVenueId" = :venue_id;

-- Replace-all theo kết quả resolve và validation trong application.
DELETE FROM map_sections WHERE "Id" = ANY(:stale_section_ids);
INSERT INTO map_sections ("Id", "CatalogVenueId", "Name", "Type", "PolygonPointsJson", "Color", "GaCapacity")
VALUES (:id, :venue_id, :name, :type, :points, :color, :ga_capacity)
ON CONFLICT ("Id") DO UPDATE SET
  "Name" = EXCLUDED."Name", "Type" = EXCLUDED."Type",
  "PolygonPointsJson" = EXCLUDED."PolygonPointsJson", "Color" = EXCLUDED."Color",
  "GaCapacity" = EXCLUDED."GaCapacity";
-- Rows/seats được match theo label/số ghế; giá trị lấy từ request.
INSERT INTO map_rows ("Id", "SectionId", "RowLabel", "DisplayOrder")
VALUES (:row_id, :section_id, :row_label, :display_order)
ON CONFLICT ("Id") DO UPDATE SET
  "RowLabel" = EXCLUDED."RowLabel", "DisplayOrder" = EXCLUDED."DisplayOrder";
INSERT INTO map_seat_definitions
  ("Id", "RowId", "SeatNumber", "PositionX", "PositionY", "IsActive")
VALUES (:seat_id, :row_id, :seat_number, :x, :y, :is_active)
ON CONFLICT ("Id") DO UPDATE SET
  "SeatNumber" = EXCLUDED."SeatNumber", "PositionX" = EXCLUDED."PositionX",
  "PositionY" = EXCLUDED."PositionY", "IsActive" = EXCLUDED."IsActive";
DELETE FROM map_rows WHERE "Id" = ANY(:stale_row_ids);
DELETE FROM map_seat_definitions WHERE "Id" = ANY(:stale_seat_ids);
UPDATE map_venue_revisions
SET "Version" = :next_version, "UpdatedAt" = :now
WHERE "CatalogVenueId" = :venue_id AND "Version" = :current_version;
```
