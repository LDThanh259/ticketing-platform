# Báo cáo chức năng — UC08-01: Tra cứu sự kiện toàn hệ thống

## 1. Tóm tắt chức năng

Quản trị viên có permission Catalog đọc danh sách event trên toàn hệ thống. Query lấy các aggregate cùng category, show và ticket type, sắp theo CreatedAt giảm dần, không có paging ở endpoint này. API không ghi dữ liệu hoặc mở transaction tường minh. Phạm vi “toàn hệ thống” được giới hạn bằng permission catalog.events.read.admin.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| UC ID | UC08-01 |
| UC Name | Tra cứu sự kiện toàn hệ thống |
| Description | Trả danh sách event mọi trạng thái cho admin Catalog. |
| Actor(s) | Quản trị viên / vận hành có permission. |
| Priority | Must have |
| Trigger | GET /api/catalog/events/admin |
| Pre-Condition(s) | Đăng nhập; thỏa policy RequirePermission và catalog.events.read.admin. |
| Post-Condition(s) | Trả List<EventDto>; không đổi database. |
| Basic Flow | 1. Admin gọi endpoint.<br>2. API authorize theo permission.<br>3. Catalog đọc event aggregate và sắp CreatedAt giảm dần.<br>4. API trả HTTP 200. |
| Alternative Flow | Không có event thì trả danh sách rỗng. |
| Exception Flow | Thiếu quyền trả 401/403 theo authorization pipeline; lỗi DB theo middleware chung. |
| Business Rule(s) | Không áp dụng lọc trạng thái hoặc phân trang tại endpoint. |
| Non-Functional Requirement | Read-only; split query; danh sách có thể tăng theo số event. |

## 3. Sequence diagram

![UC08-01 — Tra cứu sự kiện toàn hệ thống](../diagrams/sequence/by-usecase/seq-UC08-01.png)

File chỉnh sửa: [seq-UC08-01.drawio](../diagrams/sequence/by-usecase/seq-UC08-01.drawio).

## 4. Bảng dữ liệu liên quan

Toàn bộ aggregate được đọc, gồm tất cả mapped columns. Bảng/cột theo PostgreSQL Catalog:

| Bảng | Cột đọc (tên: kiểu — ý nghĩa) | Ràng buộc / quan hệ |
|---|---|---|
| events | Id:uuid; OrganizationId:uuid; OrganizerId:uuid; Title:varchar(300); Description:varchar(4000); Category:varchar(100); Mode:varchar(32); VenueId:uuid; BannerMediaId:uuid; BannerMobileMediaId:uuid; OrganizerLogoMediaId:uuid; DeliveryMode:varchar(32); RefundPolicy:varchar(32); SupportContactName:varchar(300); SupportContactPhone:varchar(50); SeoKeywords:varchar(500); BankName:varchar(200); BankAccountNumber:varchar(100); BankAccountHolder:varchar(300); BankBranch:varchar(300); OrganizerName:varchar(300); OrganizerInfo:varchar(1000); Currency:varchar(10); StartAt:timestamptz; EndAt:timestamptz; Status:varchar(32); IsFeatured:boolean; ApprovedAt:timestamptz; CancelReason:varchar(1000); CreatedAt:timestamptz; UpdatedAt:timestamptz | Id PK; OrganizationId, OrganizerId, Title, Mode, Currency, StartAt, EndAt, Status, IsFeatured, CreatedAt, UpdatedAt NOT NULL. Currency DEFAULT USD; IsFeatured DEFAULT false. Index OrganizerId, OrganizationId, (Status,StartAt), (Status,IsFeatured,StartAt). VenueId/media IDs là loose refs. |
| event_categories | Id:uuid; Slug:varchar(100); Name:varchar(200); IsActive:boolean; SortOrder:integer; CreatedAt:timestamptz; UpdatedAt:timestamptz | Id PK; Slug UNIQUE; các cột NOT NULL; index (IsActive,SortOrder). |
| event_category_assignments | EventId:uuid; CategoryId:uuid | Composite PK; FK tới events(Id) và event_categories(Id), ON DELETE CASCADE; index CategoryId. |
| shows | Id:uuid; EventId:uuid; StartAt:timestamptz; EndAt:timestamptz; Status:varchar(32); MapVersionId:uuid; CreatedAt:timestamptz; UpdatedAt:timestamptz | Id PK; EventId NOT NULL FK events(Id) CASCADE; index EventId, (EventId,StartAt), MapVersionId. MapVersionId nullable, loose ref. |
| ticket_types | Id:uuid; ShowId:uuid; SeatMapSectionId:uuid; Name:varchar(200); Price:numeric(18,2); Capacity:integer; MinPerOrder:integer; MaxPerOrder:integer; Description:varchar(1000); ImageMediaId:uuid; SaleStartAt:timestamptz; SaleEndAt:timestamptz; Status:varchar(32); Revision:integer; CreatedAt:timestamptz; UpdatedAt:timestamptz | Id PK; ShowId NOT NULL FK shows(Id) CASCADE; core fields NOT NULL; Revision DEFAULT 1; index ShowId, SeatMapSectionId; partial unique (ShowId,SeatMapSectionId) when section non-NULL; alternate key (Id,ShowId). |
| ticket_type_seat_allocations | ShowId:uuid; TicketTypeId:uuid; SeatDefinitionId:uuid | Composite PK (ShowId,SeatDefinitionId); composite FK (TicketTypeId,ShowId) → ticket_types(Id,ShowId) CASCADE; index TicketTypeId. SeatDefinitionId is loose ref. |

event_categories and seat allocations are included in the loaded graph. Relationships: events 1:N shows, shows 1:N ticket_types, events N:N categories via assignments.

## 5. Mapping hành động người dùng và database

### 5.1 Liệt kê event admin → GET /api/catalog/events/admin

- Handler: EventsController.GetAdminEvents → OrganizerEventQueries.GetAdminEventsAsync → CatalogRepository.GetAllEventsForAdminAsync.
- Access: policy RequirePermission và permission catalog.events.read.admin.
- Request: không có body/query.
- Response: HTTP 200, ApiResponse<List<EventDto>>.
- Errors: unauthorized/forbidden từ authorization; lỗi database theo middleware chung.
- DB: SELECT toàn bộ events; split SELECT category assignments/categories, shows/ticket types/seat allocations; ORDER BY CreatedAt DESC. Không filter status hoặc pagination.

~~~sql
SELECT e.* FROM public.events AS e ORDER BY e."CreatedAt" DESC;
-- Navigation graph được tải bằng split SELECT, không có DML.
SELECT * FROM public.event_category_assignments WHERE "EventId" = ANY(@eventIds);
SELECT * FROM public.shows WHERE "EventId" = ANY(@eventIds);
~~~

Transaction/lock/rollback: read-only, không transaction tường minh, không row lock và không có thay đổi để rollback.
