# Báo cáo chức năng — UC10-02: Hủy suất diễn

## 1. Tóm tắt chức năng

Organizer hủy show trong event thuộc owner/org hiện hành. Catalog lock và reload aggregate, xác nhận scope rồi gọi domain Cancel; show đã Completed hoặc Cancelled không thể hủy lại. Cập nhật trạng thái và catalog.show.cancelled outbox message được lưu trong cùng transaction. API trả HTTP 200 với ShowDto và currency event.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| UC ID | UC10-02 |
| UC Name | Hủy suất diễn |
| Description | Đánh dấu show thuộc event của organizer là Cancelled. |
| Actor(s) | Ban tổ chức có catalog.shows.manage. |
| Priority | Must have |
| Trigger | POST /api/catalog/shows/{showId:guid}/cancel |
| Pre-Condition(s) | Đăng nhập; org context; show thuộc actor/org. |
| Post-Condition(s) | Show Cancelled; outbox show cancellation được ghi. |
| Basic Flow | 1. Client gửi showId và reason.<br>2. API lấy actor/org.<br>3. Handler lock/reload event aggregate và xác nhận scope.<br>4. Domain cancel show.<br>5. Lưu show + outbox trong transaction.<br>6. Trả ShowDto. |
| Alternative Flow | Không có. |
| Exception Flow | Không tìm thấy scope trả not found; show Completed/Cancelled hoặc transition domain khác không hợp lệ trả business conflict; lỗi persistence/outbox rollback. |
| Business Rule(s) | Domain từ chối hủy show Completed/Cancelled; reason được nhận từ request command. |
| Non-Functional Requirement | Event row lock và outbox atomic; retry retryable PostgreSQL abort. |

## 3. Sequence diagram

![UC10-02 — Hủy suất diễn](../diagrams/sequence/by-usecase/seq-UC10-02.png)

File chỉnh sửa: [seq-UC10-02.drawio](../diagrams/sequence/by-usecase/seq-UC10-02.drawio).

## 4. Bảng dữ liệu liên quan

| Bảng | Cột đọc/ghi | Ràng buộc / quan hệ |
|---|---|---|
| events | Id, OrganizationId, OrganizerId uuid; Title varchar(300); Description varchar(4000); Category varchar(100); Mode varchar(32); VenueId, BannerMediaId, BannerMobileMediaId, OrganizerLogoMediaId uuid; DeliveryMode, RefundPolicy varchar(32); SupportContactName varchar(300); SupportContactPhone varchar(50); SeoKeywords varchar(500); BankName varchar(200); BankAccountNumber varchar(100); BankAccountHolder, BankBranch, OrganizerName varchar(300); OrganizerInfo varchar(1000); Currency varchar(10); StartAt, EndAt timestamptz; Status varchar(32); IsFeatured boolean; ApprovedAt timestamptz; CancelReason varchar(1000); CreatedAt, UpdatedAt timestamptz | Full aggregate read; Id PK; required fields NOT NULL; Currency DEFAULT USD, IsFeatured DEFAULT false; owner/org/status indexes. |
| event_categories, event_category_assignments | Category fields: Id uuid, Slug varchar(100), Name varchar(200), IsActive boolean, SortOrder integer, CreatedAt/UpdatedAt timestamptz; assignment EventId/CategoryId uuid | Full graph read; category Slug UNIQUE; assignments composite PK and cascade FKs. |
| shows | Id, EventId uuid; StartAt, EndAt timestamptz; Status varchar(32); MapVersionId uuid; CreatedAt, UpdatedAt timestamptz | Full graph read; UPDATE Status, UpdatedAt; Id PK; EventId FK events CASCADE; indexes EventId, (EventId,StartAt), MapVersionId. |
| ticket_types | Id, ShowId uuid; SeatMapSectionId uuid; Name varchar(200); Price numeric(18,2); Capacity, MinPerOrder, MaxPerOrder integer; Description varchar(1000); ImageMediaId uuid; SaleStartAt, SaleEndAt timestamptz; Status varchar(32); Revision integer; CreatedAt, UpdatedAt timestamptz | Full graph read; ShowId FK shows CASCADE; Revision DEFAULT 1; section/show partial unique; alternate key. |
| ticket_type_seat_allocations | ShowId, TicketTypeId, SeatDefinitionId uuid | Full graph AutoInclude; composite PK/FK to ticket_types; index TicketTypeId. |
| outbox_messages | id uuid; aggregate_type, aggregate_id, event_type text; payload_json jsonb; occurred_at, published_at timestamptz; attempts integer; next_attempt_at timestamptz; lease_until timestamptz; last_error text; quarantined_at timestamptz; quarantine_reason text; correlation_id text; dismissed_at timestamptz | INSERT; id PK; core fields NOT NULL; occurred_at/next_attempt_at DEFAULT now(), attempts DEFAULT 0; remaining delivery fields nullable. |

## 5. Mapping hành động người dùng và database

### 5.1 Hủy show → POST /api/catalog/shows/{showId:guid}/cancel

- Handler: ShowsController.CancelShow → CancelShowCommandHandler.
- Access: RequirePermission/catalog.shows.manage; actor/org context.
- Request: { reason }.
- Response: HTTP 200, ApiResponse<ShowDto> và currency event.
- Errors: 401/403; not found ngoài owner/org; conflict/business error khi domain không cho cancel.
- DB: BEGIN; khóa venue/event; reload full graph; tìm show; domain Cancel; UPDATE shows Status/UpdatedAt; INSERT outbox_messages event_type catalog.show.cancelled; COMMIT; đọc currency projection.

~~~sql
BEGIN;
SELECT * FROM public.events WHERE "Id"=@eventId FOR UPDATE;
UPDATE public.shows SET "Status"='Cancelled',"UpdatedAt"=@now
WHERE "Id"=@showId AND "EventId"=@eventId;
INSERT INTO outbox_messages
(id,aggregate_type,aggregate_id,event_type,payload_json,occurred_at,published_at,attempts,next_attempt_at,last_error,correlation_id)
VALUES (@id,@aggregateType,@showId,'catalog.show.cancelled',@payload,now(),NULL,0,now(),NULL,@correlationId);
COMMIT;
~~~

Transaction/lock/rollback: State + outbox cùng transaction; exception rollback; retry retryable PostgreSQL abort tối đa 2 lần.
