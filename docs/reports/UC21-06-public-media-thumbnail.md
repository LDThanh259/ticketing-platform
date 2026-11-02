# UC21-06 — Xem thumbnail công khai

## Tóm tắt chức năng

Khách hoặc người mua xem thumbnail của ảnh đã được công khai qua Catalog hoặc Map Definition. Media tải asset cùng variants, áp dụng cùng tiêu chí Ready/Image và public assignment như download, rồi stream variant Thumbnail_200 hoặc ảnh gốc nếu variant chưa có. Thumbnail có cache public một ngày và header `X-Content-Type-Options: nosniff`. Endpoint chỉ đọc database và storage.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC21-06 |
| Tên | Xem thumbnail công khai |
| Mô tả | Stream thumbnail public của ảnh media nếu asset qua chính sách public hiện hành. |
| Actors | Khách chưa đăng nhập, người mua vé. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Client yêu cầu thumbnail theo ID media. |
| Preconditions | Asset tồn tại, Ready, Kind Image; Catalog event public hoặc MapDefinition snapshot có ảnh được gán vào show public. |
| Postconditions | Trả thumbnail PNG hoặc ảnh gốc; database không đổi. |
| Basic flow | 1. Nạp asset và variants. 2. Kiểm tra public policy. 3. Chọn `Thumbnail_200`, fallback storage key ảnh gốc. 4. Stream file và đặt headers. |
| Alternative flow | Nếu chưa có variant thumbnail, stream ảnh gốc với `ContentType` asset. |
| Exception flow | 404 asset không tồn tại, không public hoặc object storage không còn file; lỗi provider khác propagate. |
| Business rules | Không cho private asset qua endpoint này; Catalog cần Visibility Public và event Published/Completed; MapDefinition cần Visibility `PublicMapVersion`, version marker và reference tới show public. |
| Non-functional requirements | `Cache-Control: public, max-age=86400`; `X-Content-Type-Options: nosniff`; API không sửa metadata. |

## Sequence diagram

![SEQ-UC21-06 — Xem thumbnail công khai](../diagrams/sequence/by-usecase/seq-UC21-06.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC21-06.drawio)

## Bảng dữ liệu liên quan

### `media_assets` và `media_variants`

Repository Include toàn entity asset và variants.

| Bảng / cột | Kiểu / constraint | Mục đích |
|---|---|---|
| `media_assets.Id` | uuid PK | Tìm asset. |
| `OwnerModule` | varchar(64) NOT NULL | Chọn policy Catalog/MapDefinition. |
| `OwnerEntityId` | uuid NULL | Event hoặc venue owner logic. |
| `FileName` | varchar(512) NOT NULL | Không trả trong response thumbnail. |
| `ContentType` | varchar(128) NOT NULL | Content type khi fallback ảnh gốc. |
| `SizeBytes` | bigint NOT NULL | Metadata entity. |
| `Checksum` | varchar(64) NULL | Metadata entity. |
| `FailureReason` | varchar(1000) NULL | Metadata entity. |
| `Kind` | varchar(32) NOT NULL | Phải là Image. |
| `StorageProvider` | varchar(32) NOT NULL | Provider. |
| `StorageKey` | varchar(1024) NOT NULL | Fallback object key. |
| `Status` | varchar(32) NOT NULL | Phải Ready; có index. |
| `Visibility` | varchar(16) NULL | Điều kiện public. |
| `PublicMapVersionId` | uuid NULL | Marker logic cho MapDefinition. |
| `CreatedBy`, `CreatedOrganizationId` | uuid NULL | Nạp entity. |
| `CreatedAt` | timestamptz NOT NULL | Nạp entity. |
| `DeletedAt` | timestamptz NULL | Không trả asset đã xóa vì status phải Ready. |
| `media_variants.Id` | uuid PK | Variant ID. |
| `MediaAssetId` | uuid NOT NULL, FK `media_assets.Id` cascade, index | Asset cha. |
| `VariantType` | varchar(48) NOT NULL | Tìm `Thumbnail_200`. |
| `StorageKey` | varchar(1024) NOT NULL | Object variant. |
| `Width`, `Height` | integer NULL | Kích thước variant. |
| `SizeBytes` | bigint NOT NULL | Kích thước variant. |

### Public policy dependencies

Catalog asset check gọi `GetEventByIdAsync`, split-loads toàn aggregate và các included navigations. Tất cả bảng dưới đây chỉ được đọc; `events.Status` phải Published/Completed.

| Bảng | Cột được tải đầy đủ và constraints |
|---|---|
| `events` | `Id uuid PK`; `Title varchar(300) NOT NULL`; `Description varchar(4000) NULL`; `Category varchar(100) NULL`; `Mode varchar(32) NOT NULL`; `VenueId uuid NULL`; `BannerMediaId`, `BannerMobileMediaId`, `OrganizerLogoMediaId uuid NULL`; `DeliveryMode`, `RefundPolicy varchar(32) NULL`; `SupportContactName`, `OrganizerName varchar(300) NULL`; `SupportContactPhone varchar(50) NULL`; `SeoKeywords varchar(500) NULL`; `BankName varchar(200) NULL`; `BankAccountNumber varchar(100) NULL`; `BankAccountHolder`, `BankBranch varchar(300) NULL`; `OrganizerInfo varchar(1000) NULL`; `Currency varchar(10) NOT NULL DEFAULT 'USD'`; `OrganizerId`, `OrganizationId uuid NOT NULL`; `StartAt`, `EndAt`, `CreatedAt`, `UpdatedAt timestamptz NOT NULL`; `Status varchar(32) NOT NULL`; `IsFeatured boolean NOT NULL DEFAULT false`; `ApprovedAt timestamptz NULL`; `CancelReason varchar(1000) NULL`. Indexes OrganizerId, OrganizationId, `(Status, StartAt)`, `(Status, IsFeatured, StartAt)`. Media IDs and VenueId are not physical FKs in this mapping. |
| `event_category_assignments` | `EventId`, `CategoryId uuid NOT NULL`; composite PK; FK EventId→events cascade and CategoryId→event_categories cascade; index CategoryId. |
| `event_categories` | `Id uuid PK`; `Slug varchar(100) NOT NULL UNIQUE`; `Name varchar(200) NOT NULL`; `IsActive boolean NOT NULL`; `SortOrder integer NOT NULL`; `CreatedAt`, `UpdatedAt timestamptz NOT NULL`; index `(IsActive, SortOrder)`. |
| `shows` | `Id uuid PK`; `EventId uuid NOT NULL` FK events cascade; `StartAt`, `EndAt`, `CreatedAt`, `UpdatedAt timestamptz NOT NULL`; `Status varchar(32) NOT NULL`; `MapVersionId uuid NULL` (index; loose cross-module reference). Other indexes EventId and `(EventId, StartAt)`. |
| `ticket_types` | `Id uuid PK`; `ShowId uuid NOT NULL` FK shows cascade; `SeatMapSectionId uuid NULL` (loose MapDefinition reference); `Name varchar(200) NOT NULL`; `Price numeric(18,2) NOT NULL`; `Capacity`, `MinPerOrder`, `MaxPerOrder`, `Revision integer NOT NULL` (`Revision DEFAULT 1`); `Description varchar(1000) NULL`; `ImageMediaId uuid NULL`; `SaleStartAt`, `SaleEndAt`, `CreatedAt`, `UpdatedAt timestamptz NOT NULL`; `Status varchar(32) NOT NULL`. Indexes ShowId, SeatMapSectionId, filtered `(ShowId, SeatMapSectionId)`; alternate key `(Id, ShowId)`. |
| `ticket_type_seat_allocations` | `ShowId`, `TicketTypeId`, `SeatDefinitionId uuid NOT NULL`; composite PK `(ShowId, SeatDefinitionId)`; composite FK `(TicketTypeId, ShowId)`→`ticket_types(Id, ShowId)` cascade; index TicketTypeId; SeatDefinitionId loose reference. |

MapDefinition image check query-projections `events` + `shows` for offline Published/Completed event and non-Cancelled show with a map version; it then reads `map_versions` projection by `Id`: `Id uuid PK`; `CatalogVenueId uuid NOT NULL` (loose Catalog reference); `VersionNumber integer NOT NULL`; `SchemaVersion integer NOT NULL`; `SnapshotJson jsonb NOT NULL`; `CreatedAt timestamptz NOT NULL`; unique `(CatalogVenueId, VersionNumber)` and immutable trigger. No writes.

## Mapping hành động người dùng và database

### 1. Đọc thumbnail — `GET /api/media/{id:guid}/thumbnail`

- **Handler:** `MediaController.DownloadThumbnail` → `MediaService.OpenPublicThumbnailStreamAsync`.
- **Access:** anonymous, chỉ asset public đủ policy.
- **Request:** route `id` GUID.
- **Response:** 200 file; cache 86400 giây và `nosniff`; 404 không tìm thấy thumbnail public.
- **Errors:** 404 asset/policy/object không thỏa; lỗi storage theo API exception boundary.
- **Database behavior theo thứ tự:** SELECT asset+variants theo ID; nếu Ready/Image thì truy vấn public scope Catalog hoặc MapDefinition. Với Catalog, repository tải event aggregate split query; với MapDefinition, query assigned version IDs rồi `map_versions` projection/snapshot. Không có ghi hoặc transaction/DML để rollback.

SQL tương đương minh họa:

```sql
SELECT a.*, v.* FROM media_assets a
LEFT JOIN media_variants v ON v."MediaAssetId" = a."Id"
WHERE a."Id" = :media_id;
SELECT * FROM events WHERE "Id" = :event_id; -- ORM kèm aggregate navigations
SELECT e."Id", s."MapVersionId" FROM events e
JOIN shows s ON s."EventId" = e."Id"
WHERE e."VenueId" = :venue_id AND e."Mode" = 'Offline'
  AND e."Status" IN ('Published', 'Completed')
  AND s."Status" <> 'Cancelled' AND s."MapVersionId" IS NOT NULL;
SELECT "CatalogVenueId", "SnapshotJson", "SchemaVersion"
FROM map_versions WHERE "Id" = :version_id;
```
