# Map Definition

## Chức năng

1. Đọc bản đồ live theo venue (`production/backend/src/Modules/Ticketing.MapDefinition/Api/Controllers/VenueMapsController.cs:42-80`).
2. Đọc snapshot version đã publish/được gán (`production/backend/src/Modules/Ticketing.MapDefinition/Api/Controllers/VenueMapsController.cs:92-138`).
3. Lưu toàn bộ cấu hình map theo kiểu replace-all và tạo snapshot version (`production/backend/src/Modules/Ticketing.MapDefinition/Api/Controllers/VenueMapsController.cs:140-260`).

Map Definition giữ sơ đồ khu vực và ghế, tách khỏi Catalog venue. `PUT` là thao tác thay toàn bộ bản đồ hiện hành: client gửi danh sách section đầy đủ, và section/row/seat cũ không còn trong payload có thể bị loại khỏi live map. `expectedVersion` ngăn client ghi đè thay đổi mới hơn. Khi cần gắn sơ đồ bất biến vào show, `POST /api/map/venues/{venueId}/versions` chụp snapshot mới; endpoint GET version chỉ đọc snapshot đó (`production/backend/src/Modules/Ticketing.MapDefinition/Api/Controllers/VenueMapsController.cs:140-260`; `production/backend/src/Modules/Ticketing.MapDefinition/Api/MapApiModels.cs:6-59`).

## Endpoints

Base route `api/map`, controller `VenueMapsController` (`production/backend/src/Modules/Ticketing.MapDefinition/Api/Controllers/VenueMapsController.cs:24-26`).

| Method / path | Handler, mục đích; request → response | Quyền, lỗi/ghi |
|---|---|---|
| GET `/api/map/venues/{venueId}` | `GetVenueMap`; path venue ID, không body; trả `ApiResponse<VenueMapDto>` gồm map live hiện tại của venue (`production/backend/src/Modules/Ticketing.MapDefinition/Api/Controllers/VenueMapsController.cs:42-80`). | `[Authorize]`, permission `catalog.events.update` và organization header; user phải có quyền trên tổ chức/venue. 404 nếu venue/map không tồn tại, 403 nếu không có quyền. Chỉ đọc. |
| GET `/api/map/versions/{versionId}` | `GetMapVersion`; path version ID, không body; trả snapshot map đã lưu, không truy vấn live state (`production/backend/src/Modules/Ticketing.MapDefinition/Api/Controllers/VenueMapsController.cs:92-138`). | Có `[AllowAnonymous]`: khách ẩn danh chỉ đọc snapshot của show public; user đăng nhập cần organization và permission phù hợp. 404 nếu version không tồn tại/không public; 403 nếu user đăng nhập không có scope cần thiết. |
| PUT `/api/map/venues/{venueId}` | `SaveVenueMap`; body gồm `mapImageUrl`, góc xoay ảnh, `sections`, `removeMapImage` và `expectedVersion`; trả venue ID, revision mới và section đã lưu. Mỗi section có ID/tên/loại/polygon/màu/capacity/rows; row có ID/nhãn/thứ tự/seat count/danh sách ghế; ghế có số/tọa độ/active flag (`production/backend/src/Modules/Ticketing.MapDefinition/Api/Controllers/VenueMapsController.cs:140-227`; DTO `production/backend/src/Modules/Ticketing.MapDefinition/Api/MapApiModels.cs:6-59`). | Yêu cầu đăng nhập, `RequirePermission` và org scope. 422 nếu hình học/dữ liệu không hợp lệ; 404 nếu venue thiếu; 403 thiếu quyền; 409 nếu `expectedVersion` đã cũ. Replace live sections/rows/seats/image và tăng revision. |
| POST `/api/map/venues/{venueId}/versions` | `CreateVersion`; body `CreateMapVersionRequest` mang `ResourceId` và `ExpectedVersion`; trả HTTP 201 cùng `MapVersionView` của snapshot mới (`production/backend/src/Modules/Ticketing.MapDefinition/Api/Controllers/VenueMapsController.cs:229-260`). | Yêu cầu quyền quản trị có MFA, permission và org scope; 422 validation, 404 venue/resource thiếu, 403 thiếu quyền, 409 nếu revision đổi. INSERT snapshot bất biến, không sửa snapshot cũ. |

## Luồng và persistence

Controller lấy user/org/permission từ request rồi gọi `VenueMapService`. GET live và GET version gọi các nhánh đọc riêng, trong đó version route quyết định public snapshot hay private access. PUT chuyển payload đầy đủ sang thao tác replace-all, lưu các entity sections/rows/seats/image và revision; POST version đọc trạng thái hiện hành, serialize snapshot rồi thêm bản version mới. `MapDefinitionDbContext` từ chối update/delete `MapVersion` trong `SaveChanges`, nên snapshot là append-only qua đường EF (`production/backend/src/Modules/Ticketing.MapDefinition/Api/Controllers/VenueMapsController.cs:47-80,92-138,140-260`; `production/backend/src/Modules/Ticketing.MapDefinition/Infrastructure/Persistence/MapDefinitionDbContext.cs:99-117`).

## Schema liên quan

Map Definition sở hữu các bảng sau; Catalog chỉ giữ VenueId/MapVersionId tham chiếu. Schema bên dưới là cấu trúc từ EF mapping và migration snapshot; ? nghĩa là nullable (production/backend/src/Modules/Ticketing.MapDefinition/Infrastructure/Persistence/MapDefinitionDbContext.cs:21-96).

| Bảng | Cột và kiểu lưu | Khóa, quan hệ, constraint/index |
|---|---|---|
| **map_sections** | Id, CatalogVenueId UUID; Name varchar(200); Type varchar(32); PolygonPointsJson jsonb?; Color varchar(32)?; GaCapacity integer? | PK Id; check GA phải có capacity và section seated không được đặt capacity; index CatalogVenueId (MapDefinitionDbContext.cs:21-37). |
| **map_rows** | Id, SectionId UUID; RowLabel varchar(50); DisplayOrder integer | PK Id; FK SectionId tới section; unique (SectionId,RowLabel) (MapDefinitionDbContext.cs:39-48). |
| **map_seat_definitions** | Id, RowId UUID; SeatNumber varchar(50); PositionX, PositionY numeric(18,4); IsActive bool | PK Id; FK RowId tới row; unique (RowId,SeatNumber); filtered index seat active (MapDefinitionDbContext.cs:50-62). |
| **map_venue_images** | Id, CatalogVenueId UUID; MapImageUrl varchar(1000); Rotation integer; CreatedAt timestamp | PK Id; unique CatalogVenueId, mỗi venue có tối đa một ảnh map hiện hành (MapDefinitionDbContext.cs:64-74). |
| **map_versions** | Id, CatalogVenueId UUID; VersionNumber, SchemaVersion integer; SnapshotJson jsonb; CreatedAt timestamp | PK Id; unique (CatalogVenueId,VersionNumber); snapshot append-only qua EF guard (MapDefinitionDbContext.cs:76-87; MapDefinitionDbContext.cs:99-117). |
| **map_venue_revisions** | CatalogVenueId UUID; Version bigint concurrency token; UpdatedAt timestamp | PK CatalogVenueId; dùng optimistic concurrency để phát hiện ghi đè bản map đồng thời (MapDefinitionDbContext.cs:89-96). |

Quan hệ: Venue → map_sections → map_rows → map_seat_definitions. Ảnh, revision và các bản snapshot gắn với CatalogVenueId. CatalogVenueId là tham chiếu UUID liên module, không có FK EF sang Catalog.

### Sơ đồ quan hệ bảng

```mermaid
erDiagram
    MAP_SECTIONS ||--o{ MAP_ROWS : section_id
    MAP_ROWS ||--o{ MAP_SEAT_DEFINITIONS : row_id
    MAP_SECTIONS {
        uuid id PK
        uuid catalog_venue_id
        string name
        string type
        jsonb polygon_points_json
    }
    MAP_ROWS {
        uuid id PK
        uuid section_id FK
        string row_label
        int display_order
    }
    MAP_SEAT_DEFINITIONS {
        uuid id PK
        uuid row_id FK
        string seat_number
        numeric position_x
        numeric position_y
    }
    MAP_VENUE_IMAGES {
        uuid id PK
        uuid catalog_venue_id
        string map_image_url
        int rotation
    }
    MAP_VERSIONS {
        uuid id PK
        uuid catalog_venue_id
        int version_number
        jsonb snapshot_json
    }
    MAP_VENUE_REVISIONS {
        uuid catalog_venue_id PK
        bigint version
        timestamp updated_at
    }
```

Các mũi tên chỉ FK vật lý nội bộ; `catalog_venue_id` chỉ là khóa tham chiếu tới Catalog, không có FK cross-context. Sơ đồ chỉ nêu cột khóa/nhận diện, bảng schema phía trên ghi đủ cột và kiểu.

### Diễn biến schema qua migrations

| Mốc | Thay đổi cấu trúc |
|---|---|
| Khởi tạo | **Trước:** chưa có schema Map Definition. **Sau:** tạo map_sections, map_rows, map_seat_definitions, map_venue_images; thiết lập FK row→section, seat→row cùng unique/index cho sơ đồ ghế (20260823121408_InitialMapDefinitionSchema.cs:14-115). |
| Điều chỉnh ảnh map | **Trước:** map_venue_images không lưu góc xoay. **Sau:** thêm Rotation integer (20260825175535_AddVenueMapImageRotation.cs:13-22). |
| Snapshot có version | **Trước:** chỉ có live map có thể sửa, chưa giữ lịch sử snapshot. **Sau:** tạo map_versions với SnapshotJson và unique (CatalogVenueId,VersionNumber) (20260910143452_AddMapVersions.cs:14-33). |
| Revision để concurrency | **Trước:** chưa có version hiện hành để phát hiện ghi đè map. **Sau:** tạo map_venue_revisions, khóa theo CatalogVenueId và khởi tạo revision từ map có sẵn (20260924154554_AddVenueMapRevision.cs:14-40). |
| Một ảnh/venue | **Trước:** index CatalogVenueId chưa unique, cho phép ảnh trùng venue. **Sau:** dọn bản trùng rồi đặt unique để mỗi venue chỉ có một map image hiện hành (20260924193654_DeduplicateVenueMapImages.cs:13-43). |
| Bất biến snapshot | **Trước:** DB cho phép sửa/xóa version snapshot. **Sau:** thêm trigger/function từ chối UPDATE/DELETE trên map_versions; EF SaveChanges cũng chặn theo đường ghi ứng dụng (20260925150000_ProtectMapVersionImmutability.cs:19-37; MapDefinitionDbContext.cs:99-117). |

Migration khởi tạo có trong production/backend/src/Modules/Ticketing.MapDefinition/Infrastructure/Persistence/Migrations/. Model mapping hiện hành được trích dẫn ở trên.

## Thay đổi dữ liệu / transaction / side effect

| Endpoint/luồng | INSERT/UPDATE/DELETE và cột | Nguồn giá trị/guard | Transaction/rollback |
|---|---|---|---|
| PUT live map | UPSERT map_venue_images (MapImageUrl, Rotation, CreatedAt); UPSERT map_sections (Name,Type,PolygonPointsJson,Color,GaCapacity), map_rows (RowLabel,DisplayOrder), map_seat_definitions (SeatNumber,PositionX,PositionY,IsActive); DELETE section/row/seat vắng trong payload; UPDATE map_venue_revisions.Version/UpdatedAt | Payload full replace; ID có thể giữ hoặc được sinh; ExpectedVersion so với revision hiện hành; không cho xóa section đang được TicketType tham chiếu hoặc giảm capacity dưới mức đã bán (VenueMapService.cs:142-188,226-349; MapApiModels.cs:6-23,52-59). | Serializable transaction; lỗi concurrency/unique revision rollback và trả conflict. Media AttachOwner là call cross-module, atomicity chung với map transaction chưa được chứng minh (VenueMapService.cs:149-176,368-400,215-223). |
| Remove/update map image | DELETE map_venue_images theo venue; hoặc UPDATE URL/Rotation/CreatedAt | RemoveMapImage=true; URL mới phải là media nội bộ đang Ready và thuộc scope caller; rotation được normalize (VenueMapService.cs:191-267). | Trong transaction replace-map; file/object không bị upload bởi endpoint này. |
| POST version snapshot | INSERT map_versions: Id, CatalogVenueId, VersionNumber, SchemaVersion, SnapshotJson, CreatedAt | Serialize live map; version = max hiện tại + 1; ExpectedVersion và ResourceId idempotency/reuse guard (VenueMapService.cs:769-842). | Serializable transaction; unique collision sẽ đọc lại snapshot cùng resource/version; DB guard chặn sửa/xóa snapshot đã tạo (MapDefinitionDbContext.cs:99-117). |
| GET live/version | SELECT sections/rows/seats/images/version | Version public/private access theo route | Không ghi DB. |

Không có provider upload side effect từ Map Definition; ảnh được tham chiếu bằng URL Media. CatalogVenueId là UUID liên module, không có FK Catalog trong context Map Definition.

## Chưa rõ

PUT dùng Serializable transaction và POST version dùng transaction/idempotency như đã mô tả; thao tác Media AttachOwner thuộc context khác nên chưa xác minh atomicity chung. Source có migration tạo trigger ngăn UPDATE/DELETE trên `map_versions`, cùng EF `SaveChanges` guard; chưa xác minh migration đã chạy ở production. Raw SQL hoặc quyền database đủ cao có thể bỏ qua guard của EF (`production/backend/src/Modules/Ticketing.MapDefinition/Application/VenueMapService.cs:149-176,368-400,789-842`; `production/backend/src/Modules/Ticketing.MapDefinition/Infrastructure/Persistence/Migrations/20260925150000_ProtectMapVersionImmutability.cs:19-37`; `production/backend/src/Modules/Ticketing.MapDefinition/Infrastructure/Persistence/MapDefinitionDbContext.cs:99-117`).


