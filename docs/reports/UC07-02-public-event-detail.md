# Báo cáo chức năng — UC07-02: Xem chi tiết sự kiện công khai

## 1. Tóm tắt chức năng

Khách hoặc người mua vé lấy chi tiết một event đã Published hoặc Completed. Catalog đọc event cùng category, show và ticket type, sau đó ánh xạ sang PublicEventDto. API không ghi database, không mở transaction tường minh và không khóa dòng. Event không công khai hoặc không tồn tại đều trả lỗi không tìm thấy.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| UC ID | UC07-02 |
| UC Name | Xem chi tiết sự kiện công khai |
| Description | Đọc chi tiết một event theo ID khi event ở trạng thái public. |
| Actor(s) | Khách chưa đăng nhập, người mua vé. |
| Priority | Must have |
| Trigger | GET /api/catalog/events/{id:guid} |
| Pre-Condition(s) | API Catalog và database sẵn sàng; ID là GUID. |
| Post-Condition(s) | Trả PublicEventDto; database không đổi. |
| Basic Flow | 1. Client gửi event ID.<br>2. API truy vấn event với các navigation category, show và ticket type.<br>3. Chỉ event Published hoặc Completed được ánh xạ thành DTO.<br>4. API trả HTTP 200. |
| Alternative Flow | Event Published hoặc Completed được trả; show Cancelled bị loại khỏi public DTO. |
| Exception Flow | Event không có hoặc không public: lỗi EventNotFound/404. Lỗi database theo lỗi hệ thống chung. |
| Business Rule(s) | Endpoint anonymous. Query theo ID và trạng thái; dữ liệu public bị lọc khi ánh xạ. |
| Non-Functional Requirement | Query navigation theo split query; endpoint không có DML hoặc dữ liệu cần rollback. |

## 3. Sequence diagram

![UC07-02 — Xem chi tiết sự kiện công khai](../diagrams/sequence/by-usecase/seq-UC07-02.png)

File chỉnh sửa: [seq-UC07-02.drawio](../diagrams/sequence/by-usecase/seq-UC07-02.drawio).

## 4. Bảng dữ liệu liên quan

Schema PostgreSQL của Catalog. Truy vấn tải entity graph event nên liệt kê đủ mapped columns; tất cả bảng chỉ được đọc.

### public.events — event và thông tin công khai

| Cột | Kiểu | Mô tả | Ràng buộc |
|---|---|---|---|
| Id | uuid | ID event | PK |
| OrganizationId | uuid | Organization sở hữu | NOT NULL; index |
| OrganizerId | uuid | User organizer | NOT NULL; index |
| Title | varchar(300) | Tiêu đề | NOT NULL |
| Description | varchar(4000) | Mô tả | NULL |
| Category | varchar(100) | Category legacy | NULL |
| Mode | varchar(32) | Hình thức event | NOT NULL; enum dạng chuỗi |
| VenueId | uuid | ID venue | NULL; không có FK vật lý trong mapping |
| BannerMediaId | uuid | Banner | NULL; media reference lỏng |
| BannerMobileMediaId | uuid | Banner mobile | NULL; media reference lỏng |
| OrganizerLogoMediaId | uuid | Logo organizer | NULL; media reference lỏng |
| DeliveryMode | varchar(32) | Hình thức giao vé | NULL |
| RefundPolicy | varchar(32) | Chính sách hoàn | NULL |
| SupportContactName | varchar(300) | Tên hỗ trợ | NULL |
| SupportContactPhone | varchar(50) | Điện thoại hỗ trợ | NULL |
| SeoKeywords | varchar(500) | Từ khóa SEO | NULL |
| BankName | varchar(200) | Ngân hàng | NULL |
| BankAccountNumber | varchar(100) | Số tài khoản | NULL |
| BankAccountHolder | varchar(300) | Chủ tài khoản | NULL |
| BankBranch | varchar(300) | Chi nhánh | NULL |
| OrganizerName | varchar(300) | Tên organizer hiển thị | NULL |
| OrganizerInfo | varchar(1000) | Thông tin organizer | NULL |
| Currency | varchar(10) | Currency | NOT NULL; DEFAULT USD |
| StartAt | timestamptz | Bắt đầu | NOT NULL; index cùng Status |
| EndAt | timestamptz | Kết thúc | NOT NULL |
| Status | varchar(32) | Trạng thái | NOT NULL; enum dạng chuỗi; index cùng StartAt |
| IsFeatured | boolean | Nổi bật | NOT NULL; DEFAULT false; index cùng Status, StartAt |
| ApprovedAt | timestamptz | Thời điểm duyệt | NULL |
| CancelReason | varchar(1000) | Lý do hủy/từ chối | NULL |
| CreatedAt | timestamptz | Thời điểm tạo | NOT NULL |
| UpdatedAt | timestamptz | Thời điểm sửa | NOT NULL |

### public.event_categories và public.event_category_assignments

| Bảng.cột | Kiểu | Mô tả | Ràng buộc |
|---|---|---|---|
| event_categories.Id | uuid | ID category | PK |
| event_categories.Slug | varchar(100) | Slug | NOT NULL, UNIQUE |
| event_categories.Name | varchar(200) | Tên | NOT NULL |
| event_categories.IsActive | boolean | Đang hoạt động | NOT NULL |
| event_categories.SortOrder | integer | Thứ tự | NOT NULL; index cùng IsActive |
| event_categories.CreatedAt, UpdatedAt | timestamptz | Thời điểm tạo/sửa | NOT NULL |
| event_category_assignments.EventId | uuid | Event được gán | PK ghép; FK events(Id) ON DELETE CASCADE |
| event_category_assignments.CategoryId | uuid | Category được gán | PK ghép; FK event_categories(Id) ON DELETE CASCADE; index |

### public.shows — show thuộc event

| Cột | Kiểu | Mô tả | Ràng buộc |
|---|---|---|---|
| Id | uuid | ID show | PK |
| EventId | uuid | Event cha | NOT NULL; FK events(Id) ON DELETE CASCADE; index |
| StartAt, EndAt | timestamptz | Khoảng giờ show | NOT NULL; index (EventId, StartAt) |
| Status | varchar(32) | Trạng thái enum dạng chuỗi | NOT NULL |
| MapVersionId | uuid | Snapshot map | NULL; index; không có FK vật lý liên module |
| CreatedAt, UpdatedAt | timestamptz | Thời điểm tạo/sửa | NOT NULL |

### public.ticket_types và public.ticket_type_seat_allocations

| Bảng.cột | Kiểu | Mô tả | Ràng buộc |
|---|---|---|---|
| ticket_types.Id | uuid | ID hạng vé | PK |
| ticket_types.ShowId | uuid | Show sở hữu | NOT NULL; FK shows(Id) ON DELETE CASCADE; index |
| ticket_types.SeatMapSectionId | uuid | Section map | NULL; index; partial unique (ShowId, SeatMapSectionId) khi khác NULL |
| ticket_types.Name | varchar(200) | Tên hạng vé | NOT NULL |
| ticket_types.Price | numeric(18,2) | Giá | NOT NULL |
| ticket_types.Capacity, MinPerOrder, MaxPerOrder | integer | Sức chứa và giới hạn mua | NOT NULL |
| ticket_types.Description | varchar(1000) | Mô tả | NULL |
| ticket_types.ImageMediaId | uuid | Ảnh | NULL; media reference lỏng |
| ticket_types.SaleStartAt, SaleEndAt | timestamptz | Khung bán | NOT NULL |
| ticket_types.Status | varchar(32) | Trạng thái enum dạng chuỗi | NOT NULL |
| ticket_types.Revision | integer | Revision | NOT NULL; DEFAULT 1 |
| ticket_types.CreatedAt, UpdatedAt | timestamptz | Thời điểm tạo/sửa | NOT NULL |
| ticket_type_seat_allocations.ShowId, TicketTypeId, SeatDefinitionId | uuid | Show, hạng vé, ghế được cấp | PK (ShowId, SeatDefinitionId); composite FK (TicketTypeId, ShowId) → ticket_types(Id, ShowId) ON DELETE CASCADE; index TicketTypeId |

Quan hệ vật lý: events 1:N shows; shows 1:N ticket_types; events N:N event_categories qua event_category_assignments. VenueId, media IDs, MapVersionId và SeatDefinitionId không có FK Catalog sang module khác.

## 5. Mapping hành động người dùng và database

### 5.1 Đọc chi tiết event → GET /api/catalog/events/{id:guid}

- Handler: EventsController.GetPublicEvent → PublicEventQueries.GetPublicEventAsync.
- Access: AllowAnonymous.
- Request: GUID trong route; không có body.
- Response: HTTP 200, ApiResponse<PublicEventDto>.
- Errors: EventNotFound/404 nếu không tồn tại hoặc trạng thái khác Published/Completed; lỗi DB theo middleware chung.
- Thứ tự DB: SELECT event theo Id và trạng thái public; split SELECT các category assignments/categories, shows/ticket types và seat allocations được AutoInclude; ánh xạ response, loại show Cancelled.

~~~sql
-- SQL tương đương; mỗi navigation có thể được EF đọc bằng split query riêng.
SELECT e.*
FROM public.events AS e
WHERE e."Id" = @id
  AND e."Status" IN ('Published', 'Completed');

SELECT a.*, c.*
FROM public.event_category_assignments AS a
JOIN public.event_categories AS c ON c."Id" = a."CategoryId"
WHERE a."EventId" = @id;

SELECT s.*, t.*
FROM public.shows AS s
LEFT JOIN public.ticket_types AS t ON t."ShowId" = s."Id"
WHERE s."EventId" = @id;
~~~

Transaction/lock/rollback: SELECT only; không transaction tường minh, không lock, không DML. Lỗi truy vấn không để lại thay đổi cần rollback.
