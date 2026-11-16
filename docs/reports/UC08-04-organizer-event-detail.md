# Báo cáo chức năng — UC08-04: Xem chi tiết / bản nháp sự kiện của tổ chức

## 1. Tóm tắt chức năng

Organizer đọc một event thuộc chính user và organization đang chọn, bao gồm cả event nháp và trạng thái khác. Catalog truy vấn event theo Id, OrganizerId, OrganizationId rồi tải category, show, ticket type và seat allocation. API không ghi database, không mở transaction hoặc lock. Không tìm thấy trong đúng scope thì trả not found để không lộ event khác tổ chức.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| UC ID | UC08-04 |
| UC Name | Xem chi tiết / bản nháp sự kiện của tổ chức |
| Description | Đọc event mọi trạng thái thuộc organizer và organization hiện tại. |
| Actor(s) | Ban tổ chức owner/thành viên có catalog.events.read.own. |
| Priority | Must have |
| Trigger | GET /api/catalog/events/mine/{id:guid} |
| Pre-Condition(s) | Đăng nhập; có organization context; có quyền đọc event của mình. |
| Post-Condition(s) | Trả EventDto; dữ liệu không đổi. |
| Basic Flow | 1. Client gửi event ID.<br>2. API lấy actor và organization context.<br>3. Repository đọc theo cả ba khóa scope và aggregate graph.<br>4. Trả EventDto. |
| Alternative Flow | Event Draft được trả cùng các trạng thái khác nếu thuộc scope. |
| Exception Flow | ID không tồn tại/khác owner hoặc org trả not found; thiếu actor 401; thiếu org hoặc quyền 403. |
| Business Rule(s) | Organization context bắt buộc; không filter status. |
| Non-Functional Requirement | Split query; không DML/transaction tường minh. |

## 3. Sequence diagram

![UC08-04 — Xem chi tiết / bản nháp sự kiện của tổ chức](../diagrams/sequence/by-usecase/seq-UC08-04.png)

File chỉnh sửa: [seq-UC08-04.drawio](../diagrams/sequence/by-usecase/seq-UC08-04.drawio).

## 4. Bảng dữ liệu liên quan

Query tải full event graph; các bảng dưới đây chỉ đọc toàn bộ mapped columns.

| Bảng | Cột đọc | Ràng buộc / quan hệ |
|---|---|---|
| events | Id uuid; OrganizationId, OrganizerId uuid; Title varchar(300); Description varchar(4000); Category varchar(100); Mode varchar(32); VenueId, BannerMediaId, BannerMobileMediaId, OrganizerLogoMediaId uuid; DeliveryMode, RefundPolicy varchar(32); SupportContactName varchar(300); SupportContactPhone varchar(50); SeoKeywords varchar(500); BankName varchar(200); BankAccountNumber varchar(100); BankAccountHolder, BankBranch, OrganizerName varchar(300); OrganizerInfo varchar(1000); Currency varchar(10); StartAt, EndAt timestamptz; Status varchar(32); IsFeatured boolean; ApprovedAt timestamptz; CancelReason varchar(1000); CreatedAt, UpdatedAt timestamptz | Id PK; OrganizationId/OrganizerId NOT NULL và dùng scope filter; Currency NOT NULL DEFAULT USD; IsFeatured NOT NULL DEFAULT false; indexes owner, org, status/start, status/featured/start. Venue/media IDs nullable loose refs. |
| event_categories | Id uuid; Slug varchar(100); Name varchar(200); IsActive boolean; SortOrder integer; CreatedAt, UpdatedAt timestamptz | Id PK; Slug UNIQUE; fields NOT NULL; index (IsActive,SortOrder). |
| event_category_assignments | EventId, CategoryId uuid | Composite PK; FK events/categories ON DELETE CASCADE; index CategoryId. |
| shows | Id, EventId uuid; StartAt, EndAt timestamptz; Status varchar(32); MapVersionId uuid; CreatedAt, UpdatedAt timestamptz | Id PK; EventId FK events CASCADE; indexes EventId, (EventId,StartAt), MapVersionId. |
| ticket_types | Id, ShowId uuid; SeatMapSectionId uuid; Name varchar(200); Price numeric(18,2); Capacity, MinPerOrder, MaxPerOrder integer; Description varchar(1000); ImageMediaId uuid; SaleStartAt, SaleEndAt timestamptz; Status varchar(32); Revision integer; CreatedAt, UpdatedAt timestamptz | Id PK; ShowId FK shows CASCADE; mapped core fields NOT NULL; Revision DEFAULT 1; indexes ShowId/SeatMapSectionId; partial unique (ShowId,SeatMapSectionId); alternate key (Id,ShowId). |
| ticket_type_seat_allocations | ShowId, TicketTypeId, SeatDefinitionId uuid | Composite PK (ShowId,SeatDefinitionId); composite FK to ticket_types(Id,ShowId) CASCADE; index TicketTypeId; seat ID loose ref. |

Relationships: event 1:N show; show 1:N ticket type; event N:N category. Category assignments cascade with parent; map/media/seat IDs are cross-module references.

## 5. Mapping hành động người dùng và database

### 5.1 Xem event trong scope → GET /api/catalog/events/mine/{id:guid}

- Handler: EventsController.GetMyEvent → OrganizerEventQueries.GetMyEventAsync → CatalogRepository.GetEventForOrganizerAsync.
- Access: RequirePermission/catalog.events.read.own; actor từ current user; organization từ X-Organization-Id.
- Request: id GUID trong route; không có body.
- Response: HTTP 200, ApiResponse<EventDto>.
- Errors: 401 thiếu actor; 403 thiếu org context/quyền; not found khi event ngoài scope hoặc không tồn tại.
- DB: SELECT events theo Id + OrganizerId + OrganizationId; split SELECT assignments/categories, shows, ticket types và seat allocations.

~~~sql
SELECT * FROM public.events
WHERE "Id"=@id AND "OrganizerId"=@actorId AND "OrganizationId"=@organizationId;
SELECT * FROM public.event_category_assignments WHERE "EventId"=@id;
SELECT * FROM public.shows WHERE "EventId"=@id;
-- EF tải category, ticket_types và seat allocation qua navigation.
~~~

Transaction/lock/rollback: SELECT only; không transaction tường minh, lock hoặc DML.
