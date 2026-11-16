# UC21-05 — Tải / xem media được phép truy cập

## Tóm tắt chức năng

Khách và người mua có thể tải ảnh công khai đủ chính sách; asset riêng tư chỉ được stream sau khi xác thực owner/org. Với provider hỗ trợ presigned download, ảnh Catalog hoặc MapDefinition công khai được redirect 302 bằng URL tạm; nếu không, API stream object. Public check yêu cầu asset Ready và Image, đồng thời kiểm tra event public hoặc snapshot map được gắn với show public. Không có database write.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC21-05 |
| Tên | Tải / xem media được phép truy cập |
| Mô tả | Stream media private có owner authorization hoặc cho tải media image public theo chính sách Catalog/Map Definition. |
| Actors | Khách chưa đăng nhập, người mua vé; owner đăng nhập khi truy cập asset private. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Client yêu cầu download theo asset ID. |
| Preconditions | Public: asset Ready/Image và event/snapshot đáp ứng điều kiện public. Private: authenticated owner/org hoặc quyền read global hợp lệ. |
| Postconditions | Trả file stream hoặc redirect tạm tới object storage; database không đổi. |
| Basic flow | 1. Thử tạo presigned URL cho asset public. 2. Nếu có URL, trả 302 với `no-store` và `no-referrer`. 3. Nếu không, mở stream theo public policy hoặc owner scope. 4. Đọc metadata filename/content type và trả file. |
| Alternative flow | Local provider không phát presigned download public nên API stream; asset private không qua public check và cần owner authorization. |
| Exception flow | 404 asset không có/đã xóa hoặc object storage thiếu; 401 chưa đăng nhập với private; 403 asset private ngoài scope; lỗi storage propagate theo API exception handling. |
| Business rules | Catalog image public khi `OwnerModule=Catalog`, Visibility Public, asset Ready/Image và event Published/Completed. Map image public khi Visibility `PublicMapVersion`, có `PublicMapVersionId`, đúng venue và snapshot chứa ảnh được gán vào show offline public đang hoạt động. Visibility riêng lẻ không đủ. |
| Non-functional requirements | Presigned URL không lưu DB, hết hạn theo cấu hình; redirect có Cache-Control `no-store` và Referrer-Policy `no-referrer`; không log URL chữ ký. |

## Sequence diagram

![SEQ-UC21-05 — Tải / xem media được phép truy cập](../diagrams/sequence/by-usecase/seq-UC21-05.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC21-05.drawio)

## Bảng dữ liệu liên quan

### Media

`media_assets`: `Id uuid` PK; `OwnerModule varchar(64) NOT NULL`; `OwnerEntityId uuid NULL`; `FileName varchar(512) NOT NULL`; `ContentType varchar(128) NOT NULL`; `SizeBytes bigint NOT NULL`; `Checksum varchar(64) NULL`; `FailureReason varchar(1000) NULL`; `Kind varchar(32) NOT NULL`; `StorageProvider varchar(32) NOT NULL`; `StorageKey varchar(1024) NOT NULL`; `Status varchar(32) NOT NULL`; `Visibility varchar(16) NULL`; `PublicMapVersionId uuid NULL`; `CreatedBy uuid NULL`; `CreatedOrganizationId uuid NULL`; `CreatedAt timestamptz NOT NULL`; `DeletedAt timestamptz NULL`. Index `(OwnerModule, OwnerEntityId)` và `Status`; owner/version IDs là tham chiếu logic. Repository tải entity đầy đủ và variants.

`media_variants`: `Id uuid` PK; `MediaAssetId uuid NOT NULL` FK `media_assets.Id` cascade, index; `VariantType varchar(48) NOT NULL`; `StorageKey varchar(1024) NOT NULL`; `Width`, `Height integer NULL`; `SizeBytes bigint NOT NULL`. Variants được Include khi nạp asset.

### Chính sách public Catalog

`GetEventByIdAsync` tải aggregate đầy đủ bằng split query: `events`, `event_category_assignments`, `event_categories`, `shows`, `ticket_types`, và `ticket_type_seat_allocations` (navigation auto-include). `events.Status varchar(32)` quyết định Published/Completed; join `EventId`. Các bảng chỉ đọc.

| Bảng | Cột đầy đủ được nạp và ràng buộc chính |
|---|---|
| `events` | `Id uuid PK`; `Title varchar(300) NOT NULL`; `Description varchar(4000) NULL`; `Category varchar(100) NULL`; `Mode varchar(32) NOT NULL`; `VenueId uuid NULL`; `BannerMediaId uuid NULL`; `BannerMobileMediaId uuid NULL`; `DeliveryMode varchar(32) NULL`; `RefundPolicy varchar(32) NULL`; `SupportContactName varchar(300) NULL`; `SupportContactPhone varchar(50) NULL`; `SeoKeywords varchar(500) NULL`; `BankName varchar(200) NULL`; `BankAccountNumber varchar(100) NULL`; `BankAccountHolder varchar(300) NULL`; `BankBranch varchar(300) NULL`; `OrganizerName varchar(300) NULL`; `OrganizerInfo varchar(1000) NULL`; `OrganizerLogoMediaId uuid NULL`; `Currency varchar(10) NOT NULL DEFAULT 'USD'`; `OrganizerId uuid NOT NULL`; `OrganizationId uuid NOT NULL`; `StartAt`, `EndAt`, `CreatedAt`, `UpdatedAt timestamptz NOT NULL`; `ApprovedAt timestamptz NULL`; `Status varchar(32) NOT NULL`; `IsFeatured boolean NOT NULL DEFAULT false`; `CancelReason varchar(1000) NULL`. Indexes OrganizerId, OrganizationId, `(Status, StartAt)`, `(Status, IsFeatured, StartAt)`. Banner/owner IDs không FK tới Media. |
| `event_category_assignments` | `EventId uuid`, `CategoryId uuid`, composite PK; FK EventId→events cascade; FK CategoryId→event_categories cascade; index CategoryId. |
| `event_categories` | `Id uuid PK`; `Slug varchar(100) NOT NULL UNIQUE`; `Name varchar(200) NOT NULL`; `IsActive boolean NOT NULL`; `SortOrder integer NOT NULL`; `CreatedAt`, `UpdatedAt timestamptz NOT NULL`; index `(IsActive, SortOrder)`. |
| `shows` | `Id uuid PK`; `EventId uuid NOT NULL` FK events cascade; `StartAt`, `EndAt`, `CreatedAt`, `UpdatedAt timestamptz NOT NULL`; `Status varchar(32) NOT NULL`; `MapVersionId uuid NULL` (index, loose cross-module reference). Indexes EventId, `(EventId, StartAt)`. |
| `ticket_types` | `Id uuid PK`; `ShowId uuid NOT NULL` FK shows cascade; `SeatMapSectionId uuid NULL` (loose MapDefinition reference); `Name varchar(200) NOT NULL`; `Price numeric(18,2) NOT NULL`; `Capacity`, `MinPerOrder`, `MaxPerOrder` integer NOT NULL; `Description varchar(1000) NULL`; `ImageMediaId uuid NULL`; `SaleStartAt`, `SaleEndAt`, `CreatedAt`, `UpdatedAt timestamptz NOT NULL`; `Status varchar(32) NOT NULL`; `Revision integer NOT NULL DEFAULT 1`. Indexes ShowId, SeatMapSectionId, filtered `(ShowId, SeatMapSectionId)`. Alternate key `(Id, ShowId)`. |
| `ticket_type_seat_allocations` | `ShowId`, `TicketTypeId`, `SeatDefinitionId uuid NOT NULL`; composite PK `(ShowId, SeatDefinitionId)`; composite FK `(TicketTypeId, ShowId)` tới `ticket_types(Id, ShowId)` cascade; index TicketTypeId; SeatDefinitionId loose reference. |

### Chính sách public Map Definition

`events`/`shows` được truy vấn bằng join/projection: venue, event mode/status, show status và map version assignment. `map_versions` chỉ project `CatalogVenueId`, `SnapshotJson`, `SchemaVersion` theo `Id`; `map_versions.Id uuid PK`, `CatalogVenueId uuid NOT NULL` (loose Catalog reference), `VersionNumber integer NOT NULL`, `SchemaVersion integer NOT NULL`, `SnapshotJson jsonb NOT NULL`, `CreatedAt timestamptz NOT NULL`; UNIQUE `(CatalogVenueId, VersionNumber)` và immutable trigger. Các bảng này chỉ đọc.

## Mapping hành động người dùng và database

### 1. Download — `GET /api/media/{id:guid}/download`

- **Handler:** `MediaController.Download` → `GetPublicDownloadRedirectUrlAsync`; fallback `OpenAssetStreamAsync`.
- **Access:** public cho image đủ public policy; asset khác cần đăng nhập và owner/org hoặc quyền read global.
- **Request:** route `id` GUID.
- **Response:** 302 presigned URL (`no-store`, `no-referrer`) hoặc file response với content type/filename của asset; 404 nếu object/asset không tồn tại hoặc đã Deleted.
- **Errors:** 401/403 cho asset private; 404 missing/deleted object; lỗi storage theo API exception boundary.
- **Database behavior theo thứ tự:** đầu tiên SELECT asset + variants cho phép public redirect; public Catalog gọi Catalog `GetEventByIdAsync`, public MapDefinition đọc event/show assignment rồi map snapshot. Nếu không redirect, `OpenAssetStreamAsync` đọc lại asset, kiểm tra public hoặc owner scope, lấy object storage; controller đọc lại metadata theo ID. Tất cả thao tác database là `SELECT`; không có DML để rollback.

SQL minh họa (EF split query/public policy):

```sql
SELECT a.*, v.* FROM media_assets a
LEFT JOIN media_variants v ON v."MediaAssetId" = a."Id"
WHERE a."Id" = :media_id;
-- Catalog public predicate loads the event aggregate and checks Status.
SELECT * FROM events WHERE "Id" = :owner_event_id;
-- Map public predicate checks assigned active offline shows, then reads the snapshot.
SELECT e."Id", s."MapVersionId"
FROM events e JOIN shows s ON s."EventId" = e."Id"
WHERE e."VenueId" = :venue_id AND e."Mode" = 'Offline'
  AND e."Status" IN ('Published', 'Completed')
  AND s."Status" <> 'Cancelled' AND s."MapVersionId" IS NOT NULL;
SELECT "CatalogVenueId", "SnapshotJson", "SchemaVersion"
FROM map_versions WHERE "Id" = :map_version_id;
```
