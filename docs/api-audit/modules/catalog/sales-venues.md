# Catalog — Shows, Ticket Types, Venues

## Chức năng

1. Tạo/cancel show; đọc public show map; gán immutable map version (`production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/ShowsController.cs:45-136`).
2. Tạo, sửa, đóng ticket type (`production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/TicketTypesController.cs:47-128`).
3. Tạo/sửa/đọc venue (`production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/VenuesController.cs:33-91`).

Event chứa nhiều show; mỗi show có lịch bắt đầu/kết thúc và có thể gắn một map version bất biến. Ticket type mô tả loại vé bán trong show: khu vực map/các seat definitions dành cho vé ghế, capacity dành cho số lượng bán, giá và khoảng thời gian mở bán. Venue là thông tin địa điểm trong Catalog; map sections/rows/seats được lưu bởi Map Definition, vì vậy cập nhật venue giữ nguyên ID để không làm đứt liên kết sơ đồ (`production/backend/src/Modules/Ticketing.Catalog/Domain/Entities/Show.cs:25-54,62-98`; `production/backend/src/Modules/Ticketing.Catalog/Domain/Entities/TicketType.cs:48-88`; `production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/VenuesController.cs:54-75`; [Map Definition](../map-definition.md)).

## Endpoints

| Method / path | Handler; request → response | Quyền/lỗi và mutation |
|---|---|---|
| GET `/api/catalog/shows/{showId}/map` | `GetPublicShowMap`; show-scoped immutable `VenueMapDto` (`production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/ShowsController.cs:45-61`). | Anonymous; 404 nếu show chưa có map version. |
| GET `/api/catalog/shows/{showId}/legacy-map` | `GetPublicLegacyShowMap`; compatibility map (`production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/ShowsController.cs:63-79`). | Anonymous; `Cache-Control: no-store`; 404 nếu absent. |
| POST `/api/catalog/events/{eventId}/shows` | `CreateShow`; body `{StartAt,EndAt,ClientId?}`: thời gian suất diễn và client ID tùy chọn để nhận diện lần tạo/retry; trả `ShowDto` gồm show mới (`production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/ShowsController.cs:81-104`; DTO `production/backend/src/Modules/Ticketing.Catalog/Api/DTOs/CatalogRequests.cs:89-94`). | Cần permission catalog create/manage và quyền trên event. Domain yêu cầu end sau start, lịch nằm trong thời gian event; lỗi event/scope/time được trả qua problem mapping. INSERT show. |
| POST `/api/catalog/shows/{showId}/cancel` | `CancelShow`; body `{Reason}` bắt buộc để ghi lý do; trả `ShowDto` sau khi status chuyển sang cancelled (`production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/ShowsController.cs:106-122`; DTO `production/backend/src/Modules/Ticketing.Catalog/Api/DTOs/CatalogRequests.cs:97-100`). | Cần permission quản lý show và quyền trên event; show không ở trạng thái cho phép cancel trả validation/conflict. UPDATE status/reason/timestamp. |
| POST `/api/catalog/shows/{showId}/map-version` | `AssignMapVersion`; body `{MapVersionId}` trỏ snapshot Map Definition; trả `ShowDto` để caller thấy map version đã gán (`production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/ShowsController.cs:124-136`; DTO `production/backend/src/Modules/Ticketing.Catalog/Api/DTOs/CatalogRequests.cs:102-105`). | `catalog.shows.manage`, actor và organization header; handler xác nhận show/map scope rồi UPDATE `shows.MapVersionId`. Map version là snapshot, không copy từng seat vào Catalog. |
| POST `/api/catalog/shows/{showId}/ticket-types` | `CreateTicketType`; body có `SeatMapSectionId?`, `Name`, `Price`, `Capacity`, min/max per order, description, image media ID, sale start/end, `ClientId?`, và seat definition IDs tùy chọn; trả ticket type DTO (`production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/TicketTypesController.cs:47-69`; request `production/backend/src/Modules/Ticketing.Catalog/Api/DTOs/CatalogRequests.cs:107-122`). | `catalog.tickettypes.manage`, user và org header. Domain kiểm tra tên, giá/capacity, min/max và sale window; INSERT `ticket_types` cùng seat allocation references nếu có. |
| PUT `/api/catalog/ticket-types/{id}` | `UpdateTicketType`; body có field tùy chọn cùng cờ `SeatMapSectionSpecified`, `SeatDefinitionIdsSpecified`, `DescriptionSpecified`, `ImageMediaIdSpecified` để phân biệt giữ giá trị cũ với đặt thành null; gồm `ExpectedRevision`; trả DTO mới (`production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/TicketTypesController.cs:77-108`; request `production/backend/src/Modules/Ticketing.Catalog/Api/DTOs/CatalogRequests.cs:129-153`). | Cùng permission/user/org; revision cũ trả conflict để tránh ghi đè. Chỉ draft/điều kiện domain cho phép được sửa; UPDATE các field được gửi/đánh dấu và đồng bộ seat allocations. |
| POST `/api/catalog/ticket-types/{id}/close` | `CloseTicketType`; ID → closed DTO (`production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/TicketTypesController.cs:115-128`). | `catalog.tickettypes.manage`; current user + org required; status mutation. |
| POST `/api/catalog/venues` | `CreateVenue`; body `{name,province?,district?,ward?,addressDetail?,clientId?}`; `clientId` có thể dùng nhận diện retry; trả `VenueDto` chứa ID/tên/địa chỉ/organizer scope (`production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/VenuesController.cs:33-52`; request `production/backend/src/Modules/Ticketing.Catalog/Api/DTOs/CatalogRequests.cs:156-164`). | `catalog.events.create`; cần current user và organization header; validation địa chỉ/tên qua command handler, thành công INSERT venue. |
| PUT `/api/catalog/venues/{id}` | `UpdateVenue`; body `{name,province?,district?,ward?,addressDetail?}` cùng venue ID trên path; trả DTO đã lưu (`production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/VenuesController.cs:54-75`; request `production/backend/src/Modules/Ticketing.Catalog/Api/DTOs/CatalogRequests.cs:167-174`). | `catalog.events.update`; cần user/org và phải có quyền với venue. UPDATE cùng venue ID để giữ FK logic `CatalogVenueId` của map; thiếu venue/forbidden/validation trả lỗi theo handler. |
| GET `/api/catalog/venues/{id}` | `GetVenue`; path ID; trả venue DTO có tên/địa chỉ và identifiers cần thiết cho form/map (`production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/VenuesController.cs:77-91`). | Anonymous, chỉ đọc; không sửa DB. |

## Luồng và schema

Show routes tạo command sau khi resolve actor/org; currency response lấy từ event cha. Ticket type routes chuyển dữ liệu request cho command handler; venue routes gọi create/update/query handlers. Persistence đi qua CatalogDbContext (ShowsController.cs:40-43,81-136; TicketTypesController.cs:48-108; VenuesController.cs:37-90; CatalogDbContext.cs:12-18).

| Bảng | Cột và kiểu dữ liệu | Khóa, quan hệ, constraint/index |
|---|---|---|
| **shows** | Id, EventId UUID; StartAt, EndAt timestamptz; Status varchar(32); CreatedAt, UpdatedAt timestamptz; MapVersionId UUID? | PK Id; FK EventId→events; indexes event and event+start; domain invariant EndAt > StartAt (không map thành DB CHECK); MapVersionId là tham chiếu sang Map Definition (CatalogDbContext.cs:89-118; Show.cs:25-54). |
| **ticket_types** | Id, ShowId UUID; SeatMapSectionId, ImageMediaId UUID?; Name varchar(200); Price numeric(18,2); Capacity, MinPerOrder, MaxPerOrder integer; Description varchar(1000)?; SaleStartAt, SaleEndAt timestamptz; Status varchar(32); Revision integer default 1; CreatedAt, UpdatedAt timestamptz | PK Id; FK ShowId→shows; indexes ShowId/section; unique (ShowId,SeatMapSectionId); domain check tên không rỗng, giá/capacity không âm, min≥1, max≥min (CatalogDbContext.cs:120-144; TicketType.cs:48-88). |
| **ticket_type_seat_allocations** | ShowId, SeatDefinitionId, TicketTypeId UUID | PK (ShowId,SeatDefinitionId); composite FK (TicketTypeId,ShowId) tới ticket_types (Id,ShowId); index TicketTypeId và (TicketTypeId,ShowId) (20261018163450_AddShowSeatAllocations.cs:29-53). |
| **venues** | Id, OrganizerId, OrganizationId UUID; Name, Province, District, Ward, AddressDetail string; CreatedAt/UpdatedAt | PK Id; OrganizationId/OrganizerId được dùng để scope; map tables không nằm trong bảng này (Venue.cs:17-61; CatalogDbContext.cs:29-59). |

Mô hình liên kết: events 1—n shows; shows 1—n ticket_types; ticket type có thể được gắn vào map section hoặc danh sách seat allocation. VenueId/MapVersionId/SeatMapSectionId là ID liên module tới Catalog/Map Definition; xem [Map Definition](../map-definition.md) để biết cấu trúc bảng map. Venue không chứa section/row/seat.

### Sơ đồ quan hệ bảng

```mermaid
erDiagram
    EVENTS ||--o{ SHOWS : event_id
    SHOWS ||--o{ TICKET_TYPES : show_id
    TICKET_TYPES ||--o{ TICKET_TYPE_SEAT_ALLOCATIONS : ticket_type_id_show_id
    EVENTS {
        uuid id PK
        uuid organization_id
        string title
        string status
    }
    SHOWS {
        uuid id PK
        uuid event_id FK
        timestamptz start_at
        timestamptz end_at
        string status
        uuid map_version_id
    }
    TICKET_TYPES {
        uuid id PK
        uuid show_id FK
        string name
        numeric price
        int capacity
        int revision
    }
    TICKET_TYPE_SEAT_ALLOCATIONS {
        uuid show_id PK
        uuid seat_definition_id PK
        uuid ticket_type_id FK
    }
    VENUES {
        uuid id PK
        uuid organizer_id
        uuid organization_id
        string name
    }
```

Mũi tên thể hiện FK đã khai báo trong Catalog: event→show, show→ticket type và composite FK ticket type→seat allocation. Venue ID, MapVersionId, SeatMapSectionId và SeatDefinitionId không được biểu diễn như FK ở sơ đồ này; chúng là liên kết logic/cross-module. Bảng schema phía trên có kiểu, nullable, khóa và invariant của các bảng.

### Diễn biến schema qua migrations

Các migration Catalog nằm trong production/backend/src/Modules/Ticketing.Catalog/Infrastructure/Persistence/Migrations/.

| Mốc | Thay đổi cấu trúc |
|---|---|
| Khởi tạo | **Trước:** chưa có venue/show/ticket type. **Sau:** tạo venues, shows, ticket_types; FK show→event và ticket type→show (20260821173129_InitialCatalogSchema.cs:39-107). |
| Venue organizer/org | **Trước:** venue chưa lưu organizer, event/venue chưa có organization scope bắt buộc. **Sau:** thêm OrganizerId; thêm/backfill OrganizationId rồi tạo index/FK và siết NOT NULL (20260910090000_AddVenueOrganizerScope.cs:17-24; 20260920030000_AddOrganizationScope.cs:15-56). |
| Show map | **Trước:** show không ghi snapshot map đang áp dụng. **Sau:** thêm MapVersionId nullable và index để gắn show với version Map Definition (20260910143456_AddShowMapVersion.cs:14-23). |
| Ticket type revision | **Trước:** ticket type chưa có số revision. **Sau:** thêm Revision (default ban đầu 1) cho optimistic concurrency khi sửa (20260925125209_AddTicketRevision.cs:13-21). |
| Seat allocation | **Trước:** ticket type chỉ gắn section, chưa lưu danh sách seat được phân bổ. **Sau:** tạo ticket_type_seat_allocations với composite key (ShowId,SeatDefinitionId), composite FK (TicketTypeId,ShowId) và index tra cứu (20261018163450_AddShowSeatAllocations.cs:14-50). |

### Thay đổi dữ liệu từ API

| Luồng | Bảng/cột ghi | Nguồn giá trị và điều kiện |
|---|---|---|
| Create/update show | INSERT/UPDATE shows: EventId, thời gian, status, map version, UpdatedAt | Event/show ID và thời gian từ route/body; scope actor/org từ identity; business checks ở handler/domain (ShowsController.cs:81-136; Show.cs:25-98). |
| Create/update ticket type | INSERT/UPDATE ticket_types: tên, giá, capacity, min/max, sale window, section/media, revision; seat allocation rows nếu gửi | Request DTO sau validation; ExpectedRevision ngăn ghi đè bản mới hơn (TicketTypesController.cs:48-108). |
| Create/update venue | INSERT/UPDATE venues: name/address và scope organizer/org | Request body + org/actor từ context; giữ venue ID ổn định để Map Definition tiếp tục tham chiếu (VenuesController.cs:37-75). |
| GET routes | SELECT/projection | Không ghi dữ liệu (ShowsController.cs:40-79; VenuesController.cs:77-91). |

Không có DELETE route trong nhóm endpoint này. Controller không thể chứng minh transaction/rollback chi tiết bên trong command handler; không suy luận FK giữa Catalog và Map Definition nếu không có trong mapping.

## Chưa rõ

Exact request record fields, action-specific error bodies and ticket-type transaction behavior require inspecting each command handler. The controller routes establish dispatch and scope; errors thrown there are handled by shared middleware.


