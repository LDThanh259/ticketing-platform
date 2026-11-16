# Báo cáo chức năng — UC07-03: Xem sơ đồ ghế của suất diễn

## 1. Tóm tắt chức năng

Khách hoặc người mua vé đọc snapshot sơ đồ đã gán cho một show public. Catalog xác nhận show thuộc event Published/Completed, event ở chế độ Offline có venue, show chưa bị hủy và MapVersionId trỏ đến snapshot của đúng venue. API chỉ đọc Catalog và Map Definition, không ghi database, không khóa dòng và không mở transaction tường minh. Thiếu bất kỳ điều kiện/phần dữ liệu nào thì trả 404.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| UC ID | UC07-03 |
| UC Name | Xem sơ đồ ghế của suất diễn |
| Description | Trả snapshot map đã gán cho show được công khai. |
| Actor(s) | Khách chưa đăng nhập, người mua vé. |
| Priority | Must have |
| Trigger | GET /api/catalog/shows/{showId:guid}/map |
| Pre-Condition(s) | API hoạt động; show ID là GUID. |
| Post-Condition(s) | Trả VenueMapDto nếu snapshot hợp lệ; không đổi dữ liệu. |
| Basic Flow | 1. Client gửi show ID.<br>2. Catalog tải event aggregate theo show.<br>3. API kiểm tra public status, Offline mode, venue, show chưa hủy và có MapVersionId.<br>4. Map Definition đọc snapshot và xác nhận venue.<br>5. API trả HTTP 200. |
| Alternative Flow | Không có alternative response khác; show hoặc snapshot không tìm thấy được xử lý cùng nhánh 404. |
| Exception Flow | Không có show, event không public/không Offline, venue/map thiếu hoặc map khác venue: 404. Lỗi parse snapshot: Cần xác nhận mapping lỗi ở middleware. |
| Business Rule(s) | Snapshot phải thuộc cùng Catalog venue. Endpoint không so sánh live revision; không đọc map mutable legacy ở route này. |
| Non-Functional Requirement | Endpoint anonymous; đọc bằng query aggregate, không transaction tường minh và không lock. |

## 3. Sequence diagram

![UC07-03 — Xem sơ đồ ghế của suất diễn](../diagrams/sequence/by-usecase/seq-UC07-03.png)

File chỉnh sửa: [seq-UC07-03.drawio](../diagrams/sequence/by-usecase/seq-UC07-03.drawio).

## 4. Bảng dữ liệu liên quan

### Catalog: public.events, public.shows

| Bảng.cột | Kiểu | Mô tả | Ràng buộc |
|---|---|---|---|
| events.Id | uuid | Event ID | PK |
| events.OrganizationId, OrganizerId | uuid | Chủ sở hữu | NOT NULL; index từng cột |
| events.Title | varchar(300) | Tiêu đề | NOT NULL |
| events.Description | varchar(4000) | Mô tả | NULL |
| events.Category | varchar(100) | Category legacy | NULL |
| events.Mode | varchar(32) | Mode | NOT NULL; enum dạng chuỗi |
| events.VenueId | uuid | Venue ID | NULL; loose reference, không có FK |
| events.BannerMediaId, BannerMobileMediaId, OrganizerLogoMediaId | uuid | Media IDs | NULL; loose references |
| events.DeliveryMode, RefundPolicy | varchar(32) | Cấu hình giao vé/hoàn vé | NULL |
| events.SupportContactName | varchar(300) | Tên hỗ trợ | NULL |
| events.SupportContactPhone | varchar(50) | Điện thoại | NULL |
| events.SeoKeywords | varchar(500) | Từ khóa | NULL |
| events.BankName | varchar(200) | Ngân hàng | NULL |
| events.BankAccountNumber | varchar(100) | Số tài khoản | NULL |
| events.BankAccountHolder, OrganizerName | varchar(300) | Chủ tài khoản, tên organizer | NULL |
| events.BankBranch | varchar(300) | Chi nhánh | NULL |
| events.OrganizerInfo | varchar(1000) | Thông tin organizer | NULL |
| events.Currency | varchar(10) | Tiền tệ | NOT NULL; DEFAULT USD |
| events.StartAt, EndAt | timestamptz | Khoảng thời gian event | NOT NULL |
| events.Status | varchar(32) | Trạng thái event | NOT NULL; enum string; index cùng StartAt |
| events.IsFeatured | boolean | Nổi bật | NOT NULL; DEFAULT false; index cùng Status, StartAt |
| events.ApprovedAt | timestamptz | Thời điểm duyệt | NULL |
| events.CancelReason | varchar(1000) | Lý do hủy | NULL |
| events.CreatedAt, UpdatedAt | timestamptz | Thời điểm tạo/sửa | NOT NULL |
| shows.Id | uuid | Show ID | PK |
| shows.EventId | uuid | Event cha | NOT NULL; FK events(Id) ON DELETE CASCADE; index |
| shows.StartAt, EndAt | timestamptz | Khoảng thời gian show | NOT NULL; index (EventId, StartAt) |
| shows.Status | varchar(32) | Trạng thái show | NOT NULL; enum string |
| shows.MapVersionId | uuid | Snapshot map ID | NULL; index; loose reference |
| shows.CreatedAt, UpdatedAt | timestamptz | Thời điểm tạo/sửa | NOT NULL |

GetEventByShowIdAsync tải event graph bằng split query; kèm event_category_assignments/event_categories, shows và ticket_types. Các bảng này được tải để tạo aggregate; category: event_categories(Id uuid PK, Slug varchar(100) NOT NULL UNIQUE, Name varchar(200) NOT NULL, IsActive boolean NOT NULL, SortOrder integer NOT NULL, CreatedAt/UpdatedAt timestamptz NOT NULL); event_category_assignments(EventId, CategoryId uuid NOT NULL, composite PK, FK tới events/categories ON DELETE CASCADE). Ticket types và seat allocations dùng schema đầy đủ của Catalog: ticket_types(Id uuid PK, ShowId uuid NOT NULL FK shows, SeatMapSectionId uuid NULL, Name varchar(200), Price numeric(18,2), Capacity/MinPerOrder/MaxPerOrder integer, Description varchar(1000) NULL, ImageMediaId uuid NULL, SaleStartAt/SaleEndAt timestamptz, Status varchar(32), Revision integer DEFAULT 1, CreatedAt/UpdatedAt timestamptz); ticket_type_seat_allocations(ShowId, TicketTypeId, SeatDefinitionId uuid, PK (ShowId, SeatDefinitionId), composite FK (TicketTypeId, ShowId) → ticket_types(Id, ShowId), index TicketTypeId). Các ID map/media/seat là loose reference; SeatAllocations được EF AutoInclude.

### Map Definition: public.map_versions

| Bảng.cột | Kiểu | Mô tả | Ràng buộc |
|---|---|---|---|
| map_versions.Id | uuid | Snapshot ID | PK |
| map_versions.CatalogVenueId | uuid | Catalog venue | NOT NULL; loose reference |
| map_versions.VersionNumber | integer | Số version | NOT NULL; UNIQUE cùng CatalogVenueId |
| map_versions.SchemaVersion | integer | Phiên bản định dạng JSON | NOT NULL |
| map_versions.SnapshotJson | jsonb | Nội dung snapshot | NOT NULL |
| map_versions.CreatedAt | timestamptz | Thời điểm tạo | NOT NULL; snapshot bất biến ở application |
Quan hệ Catalog vật lý: events 1:N shows, event 1:N category assignments, show 1:N ticket types. MapVersionId/CatalogVenueId không có FK liên module.

## 5. Mapping hành động người dùng và database

### 5.1 Đọc map public → GET /api/catalog/shows/{showId:guid}/map

- Handler: ShowsController.GetPublicShowMap.
- Access: AllowAnonymous.
- Request: showId trong route; không có body.
- Response: HTTP 200, ApiResponse<VenueMapDto>.
- Errors: 404 nếu show/event/map không tồn tại, event không Published/Completed hoặc không Offline, show Cancelled hoặc venue không khớp. Snapshot parse error: Cần xác nhận mapping lỗi ở middleware.
- Thứ tự DB: Catalog SELECT event theo show và aggregate; xác minh điều kiện scope; Map Definition SELECT map_versions theo ID; validate JSON/schema/venue; trả DTO.

~~~sql
-- SQL tương đương; aggregate Catalog được nạp bằng split query.
SELECT e.*, s.*
FROM public.shows AS s
JOIN public.events AS e ON e."Id" = s."EventId"
WHERE s."Id" = @showId
  AND e."Status" IN ('Published', 'Completed')
  AND e."Mode" = 'Offline'
  AND s."Status" <> 'Cancelled';

SELECT "Id", "CatalogVenueId", "SchemaVersion", "SnapshotJson"
FROM public.map_versions
WHERE "Id" = @mapVersionId;

~~~

Transaction/lock/rollback: read-only cross-module queries, không transaction chung, không lock, không DML. Lỗi đọc không tạo thay đổi cần rollback.
