# Báo cáo chức năng — UC07-04: Xem sơ đồ suất diễn qua API legacy

## 1. Tóm tắt chức năng

Khách hoặc người mua vé đọc bản đồ venue mutable qua route legacy khi show public chưa được gán snapshot map. Catalog kiểm tra event Offline, venue và trạng thái show trước khi gọi reader của Map Definition để lấy ảnh nền, khu vực, hàng, ghế và revision live. Response thành công có Cache-Control: no-store; API không ghi dữ liệu, không mở transaction hoặc khóa dòng. Nếu show đã gán MapVersionId hoặc dữ liệu map legacy không tồn tại, route trả 404.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| UC ID | UC07-04 |
| UC Name | Xem sơ đồ suất diễn qua API legacy |
| Description | Trả map live của venue cho show public chưa gán snapshot. |
| Actor(s) | Khách chưa đăng nhập, người mua vé. |
| Priority | Should have |
| Trigger | GET /api/catalog/shows/{showId:guid}/legacy-map |
| Pre-Condition(s) | Show tồn tại trong event public Offline có venue. |
| Post-Condition(s) | Trả map legacy hoặc 404; không đổi database. |
| Basic Flow | 1. Client gửi showId.<br>2. Catalog kiểm tra show/event/venue và MapVersionId null.<br>3. Map Definition đọc map live của venue.<br>4. API trả payload và Cache-Control: no-store. |
| Alternative Flow | Không có; map legacy rỗng được trả 404. |
| Exception Flow | Event/show không public, show Cancelled, show đã gán snapshot, venue/map không tồn tại: 404 Problem response. Lỗi hạ tầng theo xử lý lỗi chung. |
| Business Rule(s) | Legacy route chỉ phục vụ show chưa gán snapshot map; không có cutoff tuổi dữ liệu. |
| Non-Functional Requirement | Anonymous read; payload không cache; chỉ SELECT, không có rollback. |

## 3. Sequence diagram

![UC07-04 — Xem sơ đồ suất diễn qua API legacy](../diagrams/sequence/by-usecase/seq-UC07-04.png)

File chỉnh sửa: [seq-UC07-04.drawio](../diagrams/sequence/by-usecase/seq-UC07-04.drawio).

## 4. Bảng dữ liệu liên quan

### Catalog: event aggregate

GetEventByShowIdAsync nạp full aggregate bằng split query, gồm toàn bộ mapped columns và navigation dưới đây. Chỉ đọc dữ liệu.

| Bảng | Cột đọc (tên: kiểu) | Ràng buộc / quan hệ |
|---|---|---|
| events | Id, OrganizationId, OrganizerId uuid; Title varchar(300); Description varchar(4000); Category varchar(100); Mode varchar(32); VenueId, BannerMediaId, BannerMobileMediaId, OrganizerLogoMediaId uuid; DeliveryMode, RefundPolicy varchar(32); SupportContactName varchar(300); SupportContactPhone varchar(50); SeoKeywords varchar(500); BankName varchar(200); BankAccountNumber varchar(100); BankAccountHolder, BankBranch, OrganizerName varchar(300); OrganizerInfo varchar(1000); Currency varchar(10); StartAt, EndAt timestamptz; Status varchar(32); IsFeatured boolean; ApprovedAt timestamptz; CancelReason varchar(1000); CreatedAt, UpdatedAt timestamptz | Id PK; required owner/org/title/mode/currency/time/status columns NOT NULL; Currency DEFAULT USD; IsFeatured DEFAULT false; indexes OrganizerId, OrganizationId, (Status,StartAt), (Status,IsFeatured,StartAt). Venue/media IDs nullable loose refs. |
| event_categories | Id uuid; Slug varchar(100); Name varchar(200); IsActive boolean; SortOrder integer; CreatedAt, UpdatedAt timestamptz | Id PK; Slug UNIQUE; fields NOT NULL; index (IsActive,SortOrder). |
| event_category_assignments | EventId, CategoryId uuid | Composite PK; FK events/categories ON DELETE CASCADE; index CategoryId. |
| shows | Id, EventId uuid; StartAt, EndAt timestamptz; Status varchar(32); MapVersionId uuid; CreatedAt, UpdatedAt timestamptz | Id PK; EventId NOT NULL FK events(Id) CASCADE; indexes EventId, (EventId,StartAt), MapVersionId. MapVersionId nullable loose ref. |
| ticket_types | Id, ShowId uuid; SeatMapSectionId uuid; Name varchar(200); Price numeric(18,2); Capacity, MinPerOrder, MaxPerOrder integer; Description varchar(1000); ImageMediaId uuid; SaleStartAt, SaleEndAt timestamptz; Status varchar(32); Revision integer; CreatedAt, UpdatedAt timestamptz | Id PK; ShowId FK shows(Id) CASCADE; core fields NOT NULL; Revision DEFAULT 1; indexes ShowId/SeatMapSectionId; partial unique section/show; alternate key (Id,ShowId). |
| ticket_type_seat_allocations | ShowId, TicketTypeId, SeatDefinitionId uuid | AutoInclude; PK (ShowId,SeatDefinitionId); composite FK (TicketTypeId,ShowId) → ticket_types(Id,ShowId) CASCADE; index TicketTypeId. |

### Map Definition: bảng map live

| Bảng.cột | Kiểu | Mô tả | Ràng buộc |
|---|---|---|---|
| map_venue_images.Id | uuid | ID ảnh nền | PK |
| map_venue_images.CatalogVenueId | uuid | Catalog venue | NOT NULL, UNIQUE; loose reference |
| map_venue_images.MapImageUrl | varchar(1000) | URL ảnh | NOT NULL |
| map_venue_images.Rotation | integer | Góc xoay | NOT NULL |
| map_venue_images.CreatedAt | timestamptz | Thời điểm ghi | NOT NULL; reader chọn CreatedAt rồi Id giảm dần |
| map_sections.Id | uuid | Section ID | PK |
| map_sections.CatalogVenueId | uuid | Venue | NOT NULL; index |
| map_sections.Name | varchar(200) | Tên section | NOT NULL |
| map_sections.Type | varchar(32) | GA/Reserved type | enum string |
| map_sections.PolygonPointsJson | jsonb | Tọa độ vùng | NULL |
| map_sections.Color | varchar(32) | Màu | NULL |
| map_sections.GaCapacity | integer | Sức chứa GA | NULL theo type; CHECK chk_section_type_capacity yêu cầu GA có capacity và Seated không có |
| map_rows.Id | uuid | Row ID | PK |
| map_rows.SectionId | uuid | Section | NOT NULL; FK map_sections(Id); unique cùng RowLabel |
| map_rows.RowLabel | varchar(50) | Nhãn hàng | NOT NULL |
| map_rows.DisplayOrder | integer | Thứ tự hiển thị | NOT NULL |
| map_seat_definitions.Id | uuid | Seat definition ID | PK |
| map_seat_definitions.RowId | uuid | Hàng | NOT NULL; FK map_rows(Id); unique cùng SeatNumber |
| map_seat_definitions.SeatNumber | varchar(50) | Số ghế | NOT NULL |
| map_seat_definitions.PositionX, PositionY | numeric(18,4) | Tọa độ ghế | NULL |
| map_seat_definitions.IsActive | boolean | Ghế đang dùng | NOT NULL; partial index khi true |
| map_venue_revisions.CatalogVenueId | uuid | Venue | PK; loose reference |
| map_venue_revisions.Version | bigint | Revision live | NOT NULL; concurrency token |
| map_venue_revisions.UpdatedAt | timestamptz | Thời điểm cập nhật | NOT NULL |

Quan hệ vật lý Map Definition: map_sections 1:N map_rows; map_rows 1:N map_seat_definitions. CatalogVenueId là reference liên module, không FK Catalog.

## 5. Mapping hành động người dùng và database

### 5.1 Đọc map legacy → GET /api/catalog/shows/{showId:guid}/legacy-map

- Handler: ShowsController.GetPublicLegacyShowMap → ILegacyShowMapReader.GetPublicLegacyShowMapAsync.
- Access: AllowAnonymous; response đặt Cache-Control: no-store.
- Request: showId trong route; không có body.
- Response: HTTP 200 với legacy map payload; không phải ApiResponse envelope.
- Errors: 404 Problem body nếu scope public không hợp lệ hoặc reader trả null.
- Thứ tự DB: Catalog SELECT scope show/event; sau đó Map Definition đọc revision, ảnh mới nhất, sections, rows và active seats cho CatalogVenueId.

~~~sql
-- Query tương đương; Catalog tải aggregate bằng split query rồi kiểm tra public scope.
SELECT e.*, s.*
FROM public.events AS e
JOIN public.shows AS s ON s."EventId" = e."Id"
WHERE s."Id" = @showId
  AND e."Status" IN ('Published','Completed');

SELECT "CatalogVenueId", "Version"
FROM public.map_venue_revisions WHERE "CatalogVenueId" = @venueId;
SELECT * FROM public.map_venue_images
WHERE "CatalogVenueId" = @venueId
ORDER BY "CreatedAt" DESC, "Id" DESC LIMIT 1;
SELECT * FROM public.map_sections WHERE "CatalogVenueId" = @venueId;
-- Reader tiếp tục lấy map_rows và map_seat_definitions theo FK.
~~~

Transaction/lock/rollback: SELECT only ở hai module; không shared transaction, không row lock hoặc DML.
