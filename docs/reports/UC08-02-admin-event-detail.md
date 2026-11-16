# Báo cáo chức năng — UC08-02: Xem sự kiện với quyền quản trị

## 1. Tóm tắt chức năng

Quản trị viên đọc một event theo ID bất kể trạng thái để kiểm tra dữ liệu vận hành. Catalog tải event aggregate cùng category, show và ticket type rồi ánh xạ EventDto. API không ghi database, không mở transaction hoặc row lock. ID không có trong Catalog trả not found theo query handler.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| UC ID | UC08-02 |
| UC Name | Xem sự kiện với quyền quản trị |
| Description | Đọc event aggregate theo ID cho admin. |
| Actor(s) | Quản trị viên / vận hành có permission. |
| Priority | Must have |
| Trigger | GET /api/catalog/events/admin/{id:guid} |
| Pre-Condition(s) | Đăng nhập và có catalog.events.read.admin. |
| Post-Condition(s) | Trả EventDto; database không đổi. |
| Basic Flow | 1. Admin gửi ID.<br>2. API authorize.<br>3. Repository đọc event và navigation graph.<br>4. Handler ánh xạ và trả HTTP 200. |
| Alternative Flow | Không có. |
| Exception Flow | Event không tồn tại trả not found; thiếu quyền 401/403; lỗi DB theo xử lý chung. |
| Business Rule(s) | Không lọc event theo status; quyền admin cho phép tra toàn hệ thống. |
| Non-Functional Requirement | Split query; chỉ đọc và không gọi SaveChanges. |

## 3. Sequence diagram

![UC08-02 — Xem sự kiện với quyền quản trị](../diagrams/sequence/by-usecase/seq-UC08-02.png)

File chỉnh sửa: [seq-UC08-02.drawio](../diagrams/sequence/by-usecase/seq-UC08-02.drawio).

## 4. Bảng dữ liệu liên quan

Repository tải full entity graph, nên toàn bộ mapped columns được đọc.

| Bảng | Cột đọc | Ràng buộc / quan hệ |
|---|---|---|
| events | Id uuid; OrganizationId uuid; OrganizerId uuid; Title varchar(300); Description varchar(4000); Category varchar(100); Mode varchar(32); VenueId uuid; BannerMediaId, BannerMobileMediaId, OrganizerLogoMediaId uuid; DeliveryMode, RefundPolicy varchar(32); SupportContactName varchar(300); SupportContactPhone varchar(50); SeoKeywords varchar(500); BankName varchar(200); BankAccountNumber varchar(100); BankAccountHolder, BankBranch, OrganizerName varchar(300); OrganizerInfo varchar(1000); Currency varchar(10); StartAt, EndAt timestamptz; Status varchar(32); IsFeatured boolean; ApprovedAt timestamptz; CancelReason varchar(1000); CreatedAt, UpdatedAt timestamptz | Id PK; Title, Mode, currency, dates, status, owner IDs NOT NULL; Currency DEFAULT USD, IsFeatured DEFAULT false. Index OrganizerId, OrganizationId, (Status,StartAt), (Status,IsFeatured,StartAt). Venue/media IDs nullable loose refs. |
| event_categories | Id uuid; Slug varchar(100); Name varchar(200); IsActive boolean; SortOrder integer; CreatedAt, UpdatedAt timestamptz | Id PK; Slug UNIQUE; mapped fields NOT NULL; index (IsActive,SortOrder). |
| event_category_assignments | EventId, CategoryId uuid | Composite PK; both FK with ON DELETE CASCADE; index CategoryId. |
| shows | Id, EventId uuid; StartAt, EndAt timestamptz; Status varchar(32); MapVersionId uuid; CreatedAt, UpdatedAt timestamptz | Id PK; EventId FK events(Id) CASCADE; indexes EventId, (EventId,StartAt), MapVersionId. |
| ticket_types | Id, ShowId uuid; SeatMapSectionId uuid; Name varchar(200); Price numeric(18,2); Capacity, MinPerOrder, MaxPerOrder integer; Description varchar(1000); ImageMediaId uuid; SaleStartAt, SaleEndAt timestamptz; Status varchar(32); Revision integer; CreatedAt, UpdatedAt timestamptz | Id PK; ShowId FK shows(Id) CASCADE; mapped core fields NOT NULL; Revision DEFAULT 1; indexes ShowId/SeatMapSectionId; partial unique (ShowId,SeatMapSectionId); alternate key (Id,ShowId). |
| ticket_type_seat_allocations | ShowId, TicketTypeId, SeatDefinitionId uuid | PK (ShowId,SeatDefinitionId); composite FK to ticket_types(Id,ShowId) CASCADE; index TicketTypeId; seat ID loose ref. |

Quan hệ: events 1:N shows; shows 1:N ticket_types; events N:N categories qua assignment. Seat allocations được nạp tự động. Venue/media/map IDs không có FK vật lý liên module.

## 5. Mapping hành động người dùng và database

### 5.1 Đọc event → GET /api/catalog/events/admin/{id:guid}

- Handler: EventsController.GetAdminEvent → OrganizerEventQueries.GetAdminEventAsync → CatalogRepository.GetEventByIdAsync.
- Access: RequirePermission/catalog.events.read.admin.
- Request: id GUID trong route.
- Response: HTTP 200, ApiResponse<EventDto>.
- Errors: not found khi ID không tồn tại; 401/403 khi không được phép.
- DB: SELECT events WHERE Id=@id, sau đó split SELECT categories, shows, ticket types và allocations.

~~~sql
SELECT * FROM public.events WHERE "Id" = @id;
SELECT * FROM public.event_category_assignments WHERE "EventId" = @id;
SELECT * FROM public.shows WHERE "EventId" = @id;
-- Các bảng category, ticket_types và seat allocations được tải theo navigation.
~~~

Transaction/lock/rollback: SELECT only; không transaction tường minh, lock hay DML.
