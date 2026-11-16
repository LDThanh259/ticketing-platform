# Báo cáo chức năng — UC10-01: Tạo suất diễn

## 1. Tóm tắt chức năng

Organizer tạo show trong event Draft thuộc actor và organization hiện tại. Handler dùng CommitEventAsync để khóa event aggregate, xác nhận ownership/status, rồi domain kiểm tra khoảng thời gian show nằm trong event và EndAt sau StartAt. Show được tạo Scheduled, lưu trong Catalog transaction, không phát outbox; ClientId cho phép retry theo show ID. API trả HTTP 200 với currency lấy từ event.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| UC ID | UC10-01 |
| UC Name | Tạo suất diễn |
| Description | Thêm show vào event Draft thuộc organization. |
| Actor(s) | Ban tổ chức có catalog.shows.manage. |
| Priority | Must have |
| Trigger | POST /api/catalog/events/{eventId:guid}/shows |
| Pre-Condition(s) | Đăng nhập; org context; event Draft thuộc actor/org. |
| Post-Condition(s) | Show Scheduled được lưu dưới event. |
| Basic Flow | 1. Client gửi thời điểm start/end và ClientId tùy chọn.<br>2. API lấy actor/org.<br>3. Handler khóa/reload event aggregate và kiểm tra scope/status.<br>4. Domain tạo show Scheduled, validate thời gian.<br>5. Save và trả ShowDto. |
| Alternative Flow | ClientId đã có trong đúng event: trả show hiện tại. |
| Exception Flow | ClientId thuộc show khác, event ngoài scope/không Draft, hoặc thời gian ngoài khoảng event: conflict/validation error. |
| Business Rule(s) | Show mới chỉ tạo khi event Draft; StartAt < EndAt; show nằm trong khoảng event. |
| Non-Functional Requirement | Event row lock serialize mutation; transaction rollback khi domain/persistence lỗi. |

## 3. Sequence diagram

![UC10-01 — Tạo suất diễn](../diagrams/sequence/by-usecase/seq-UC10-01.png)

File chỉnh sửa: [seq-UC10-01.drawio](../diagrams/sequence/by-usecase/seq-UC10-01.drawio).

## 4. Bảng dữ liệu liên quan

CommitEventAsync nạp toàn aggregate trước khi thêm show.

| Bảng | Cột đọc/ghi | Ràng buộc / quan hệ |
|---|---|---|
| events | Id, OrganizationId, OrganizerId uuid; Title varchar(300); Description varchar(4000); Category varchar(100); Mode varchar(32); VenueId, BannerMediaId, BannerMobileMediaId, OrganizerLogoMediaId uuid; DeliveryMode, RefundPolicy varchar(32); SupportContactName varchar(300); SupportContactPhone varchar(50); SeoKeywords varchar(500); BankName varchar(200); BankAccountNumber varchar(100); BankAccountHolder, BankBranch, OrganizerName varchar(300); OrganizerInfo varchar(1000); Currency varchar(10); StartAt, EndAt timestamptz; Status varchar(32); IsFeatured boolean; ApprovedAt timestamptz; CancelReason varchar(1000); CreatedAt, UpdatedAt timestamptz | Full row read; Id PK; required columns NOT NULL; Currency DEFAULT USD, IsFeatured DEFAULT false; owner/org/status indexes. |
| event_categories, event_category_assignments | Categories: Id uuid, Slug varchar(100), Name varchar(200), IsActive boolean, SortOrder integer, CreatedAt/UpdatedAt timestamptz. Assignments: EventId/CategoryId uuid | Full graph read; category Id PK/Slug UNIQUE; assignments composite PK/FKs to event/category CASCADE. |
| shows | Id, EventId uuid; StartAt, EndAt timestamptz; Status varchar(32); MapVersionId uuid; CreatedAt, UpdatedAt timestamptz | Existing shows read; new row INSERT; Id PK; EventId NOT NULL FK events(Id) CASCADE; indexes EventId, (EventId,StartAt), MapVersionId. |
| ticket_types | Id, ShowId uuid; SeatMapSectionId uuid; Name varchar(200); Price numeric(18,2); Capacity, MinPerOrder, MaxPerOrder integer; Description varchar(1000); ImageMediaId uuid; SaleStartAt, SaleEndAt timestamptz; Status varchar(32); Revision integer; CreatedAt, UpdatedAt timestamptz | Existing aggregate graph read; ShowId FK shows(Id); Revision DEFAULT 1; indexes ShowId/SeatMapSectionId; partial unique section/show; alternate key (Id,ShowId). |
| ticket_type_seat_allocations | ShowId, TicketTypeId, SeatDefinitionId uuid | Aggregate AutoInclude; PK (ShowId,SeatDefinitionId); composite FK to ticket_types(Id,ShowId); index TicketTypeId. |

## 5. Mapping hành động người dùng và database

### 5.1 Tạo show → POST /api/catalog/events/{eventId:guid}/shows

- Handler: ShowsController.CreateShow → CreateShowCommandHandler.
- Access: RequirePermission/catalog.shows.manage; actor và X-Organization-Id.
- Request: { startAt, endAt, clientId? }.
- Response: HTTP 200, ApiResponse<ShowDto> gồm currency event.
- Errors: 401/403; not found ngoài scope; conflict nếu status/clientId không hợp lệ; domain validation nếu thời gian sai.
- DB: BEGIN; khóa venue/event trong CommitEventAsync; reload graph; kiểm tra owner/org/Draft; INSERT shows với Status=Scheduled; SaveChanges; COMMIT; query currency projection.

~~~sql
BEGIN;
SELECT * FROM public.events WHERE "Id"=@eventId FOR UPDATE;
INSERT INTO public.shows ("Id","EventId","StartAt","EndAt","Status","CreatedAt","UpdatedAt")
VALUES (@showId,@eventId,@startAt,@endAt,'Scheduled',now(),now());
COMMIT;
SELECT e."Currency" FROM public.events e
JOIN public.shows s ON s."EventId"=e."Id" WHERE s."Id"=@showId;
~~~

Transaction/lock/rollback: Aggregate save rollback khi callback/SaveChanges thất bại; retry retryable PostgreSQL abort tối đa 2 lần. Currency projection chạy sau commit; không có outbox.
