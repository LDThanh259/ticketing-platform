# Báo cáo chức năng — UC08-03: Tra cứu sự kiện của ban tổ chức

## 1. Tóm tắt chức năng

Organizer có permission đọc danh sách event thuộc user và organization hiện hành. API ghim thời gian UTC một lần, áp dụng bộ lọc trạng thái/từ khóa, sort ổn định và paging trong database rồi nạp aggregate của trang kết quả. Không có DML hoặc transaction tường minh. Organization lấy từ X-Organization-Id; thiếu actor hoặc context thì endpoint từ chối.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| UC ID | UC08-03 |
| UC Name | Tra cứu sự kiện của ban tổ chức |
| Description | Tìm event của organizer theo q/status, sort và trang. |
| Actor(s) | Ban tổ chức owner/thành viên có catalog.events.read.own. |
| Priority | Must have |
| Trigger | GET /api/catalog/events/mine |
| Pre-Condition(s) | Đăng nhập; X-Organization-Id hợp lệ; permission catalog.events.read.own. |
| Post-Condition(s) | Trả trang EventDto đúng user và organization; không đổi DB. |
| Basic Flow | 1. Client gửi filter/paging.<br>2. API đọc user ID và organization context.<br>3. Query filter, count, order và lấy trang trong database.<br>4. Trả PagedResult<EventDto>. |
| Alternative Flow | Không có kết quả trả items rỗng. Unknown status không thêm filter; page tối thiểu 1, pageSize 1–100. |
| Exception Flow | Thiếu user trả 401; thiếu org context trả 403; lỗi DB theo xử lý chung. |
| Business Rule(s) | q khớp title không phân biệt hoa thường. Status: all/upcoming/past/pending/draft/cancelled. Sort: start_asc, start_desc, title_asc, mặc định created_desc; có Id làm tie-breaker. |
| Non-Functional Requirement | Count và pagination ở DB; response chỉ trang yêu cầu, navigation nạp theo split query. |

## 3. Sequence diagram

![UC08-03 — Tra cứu sự kiện của ban tổ chức](../diagrams/sequence/by-usecase/seq-UC08-03.png)

File chỉnh sửa: [seq-UC08-03.drawio](../diagrams/sequence/by-usecase/seq-UC08-03.drawio).

## 4. Bảng dữ liệu liên quan

Query phân trang lấy full event graph cho các item nên các cột sau được đọc.

| Bảng | Cột đọc | Ràng buộc / quan hệ |
|---|---|---|
| events | Id uuid; OrganizationId, OrganizerId uuid; Title varchar(300); Description varchar(4000); Category varchar(100); Mode varchar(32); VenueId, BannerMediaId, BannerMobileMediaId, OrganizerLogoMediaId uuid; DeliveryMode, RefundPolicy varchar(32); SupportContactName varchar(300); SupportContactPhone varchar(50); SeoKeywords varchar(500); BankName varchar(200); BankAccountNumber varchar(100); BankAccountHolder, BankBranch, OrganizerName varchar(300); OrganizerInfo varchar(1000); Currency varchar(10); StartAt, EndAt timestamptz; Status varchar(32); IsFeatured boolean; ApprovedAt timestamptz; CancelReason varchar(1000); CreatedAt, UpdatedAt timestamptz | Id PK; owner/org/title/mode/currency/dates/status/timestamps NOT NULL; Currency DEFAULT USD, IsFeatured DEFAULT false. Index OrganizerId, OrganizationId, (Status,StartAt), (Status,IsFeatured,StartAt). Venue/media nullable loose refs. |
| event_categories | Id uuid; Slug varchar(100); Name varchar(200); IsActive boolean; SortOrder integer; CreatedAt, UpdatedAt timestamptz | Id PK; Slug UNIQUE; fields NOT NULL; index (IsActive,SortOrder). |
| event_category_assignments | EventId, CategoryId uuid | Composite PK; FK events/categories ON DELETE CASCADE; index CategoryId. |
| shows | Id, EventId uuid; StartAt, EndAt timestamptz; Status varchar(32); MapVersionId uuid; CreatedAt, UpdatedAt timestamptz | Id PK; EventId FK events CASCADE; indexes EventId, (EventId,StartAt), MapVersionId. |
| ticket_types | Id, ShowId uuid; SeatMapSectionId uuid; Name varchar(200); Price numeric(18,2); Capacity, MinPerOrder, MaxPerOrder integer; Description varchar(1000); ImageMediaId uuid; SaleStartAt, SaleEndAt timestamptz; Status varchar(32); Revision integer; CreatedAt, UpdatedAt timestamptz | Id PK; ShowId FK shows CASCADE; mapped fields NOT NULL; Revision DEFAULT 1; indexes ShowId/SeatMapSectionId; partial unique (ShowId,SeatMapSectionId); alternate key (Id,ShowId). |
| ticket_type_seat_allocations | ShowId, TicketTypeId, SeatDefinitionId uuid | Composite PK (ShowId,SeatDefinitionId); composite FK to ticket_types(Id,ShowId) CASCADE; index TicketTypeId; seat ID loose ref. |

Các bảng category, show, ticket type là navigation graph; seat allocations được nạp tự động. Quan hệ vật lý: event 1:N show; show 1:N ticket type; event N:N category qua assignments.

## 5. Mapping hành động người dùng và database

### 5.1 Tra cứu event của tôi → GET /api/catalog/events/mine

- Handler: EventsController.GetMyEvents → OrganizerEventQueries.SearchMyEventsAsync → CatalogRepository.SearchOrganizerEventsAsync.
- Access: RequirePermission/catalog.events.read.own; actor lấy từ ICurrentUserContext; organization từ X-Organization-Id.
- Request query: q, status, sort, page mặc định 1, pageSize mặc định 20.
- Response: HTTP 200, ApiResponse<PagedResult<EventDto>>.
- Errors: 401 thiếu user; 403 thiếu organization context/quyền; lỗi DB theo middleware.
- DB: count theo OrganizerId + OrganizationId và filter; sau đó SELECT trang với includes category/show/ticket; order theo sort và Id; skip/take.

~~~sql
SELECT count(*)
FROM public.events e
WHERE e."OrganizerId"=@actorId AND e."OrganizationId"=@organizationId
  AND (@q IS NULL OR e."Title" ILIKE '%' || @q || '%');
-- Status/sort được áp dụng theo filter request; sau đó:
SELECT e.* FROM public.events e
WHERE e."OrganizerId"=@actorId AND e."OrganizationId"=@organizationId
ORDER BY e."CreatedAt" DESC, e."Id"
OFFSET @skip LIMIT @pageSize;
~~~

Transaction/lock/rollback: read-only; count và trang là query riêng, không có DML/rollback.
