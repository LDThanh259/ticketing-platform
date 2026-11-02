# Báo cáo chức năng — UC10-06: Đóng bán hạng vé

## 1. Tóm tắt chức năng

Organizer đóng ticket type thuộc event trong scope của mình. Handler lock/reload event aggregate, xác nhận owner/org và gọi domain Close; endpoint không tự đặt thêm điều kiện event/show status ngoài quy tắc domain. Ticket state và catalog.tickettype.closed outbox message được ghi trong cùng transaction. API trả HTTP 200, TicketTypeDto và currency của event.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| UC ID | UC10-06 |
| UC Name | Đóng bán hạng vé |
| Description | Đóng ticket type qua domain transition và phát integration event. |
| Actor(s) | Ban tổ chức có catalog.tickettypes.manage. |
| Priority | Must have |
| Trigger | POST /api/catalog/ticket-types/{id:guid}/close |
| Pre-Condition(s) | Đăng nhập; org context; ticket type thuộc actor/org. |
| Post-Condition(s) | Ticket type được đóng theo domain; outbox event được ghi. |
| Basic Flow | 1. Client gửi ticket type ID.<br>2. API xác thực actor/org.<br>3. Handler lock/reload aggregate và tìm ticket.<br>4. Domain Close thay đổi trạng thái.<br>5. Lưu ticket và outbox cùng transaction.<br>6. Đọc currency và trả DTO. |
| Alternative Flow | Không có. |
| Exception Flow | Không tìm thấy trong scope hoặc domain transition không hợp lệ: lỗi tương ứng và rollback. |
| Business Rule(s) | Trạng thái đầu vào hợp lệ do domain Close quyết định; endpoint handler không có status gate bổ sung. Các trạng thái hợp lệ cụ thể cần xác nhận nếu cần liệt kê. |
| Non-Functional Requirement | Row lock; outbox atomic với ticket state; rollback khi persistence/outbox lỗi. |

## 3. Sequence diagram

![UC10-06 — Đóng bán hạng vé](../diagrams/sequence/by-usecase/seq-UC10-06.png)

File chỉnh sửa: [seq-UC10-06.drawio](../diagrams/sequence/by-usecase/seq-UC10-06.drawio).

## 4. Bảng dữ liệu liên quan

| Bảng | Cột đọc/ghi | Ràng buộc / quan hệ |
|---|---|---|
| events | Id, OrganizationId, OrganizerId uuid; Title varchar(300); Description varchar(4000); Category varchar(100); Mode varchar(32); VenueId, BannerMediaId, BannerMobileMediaId, OrganizerLogoMediaId uuid; DeliveryMode, RefundPolicy varchar(32); SupportContactName varchar(300); SupportContactPhone varchar(50); SeoKeywords varchar(500); BankName varchar(200); BankAccountNumber varchar(100); BankAccountHolder, BankBranch, OrganizerName varchar(300); OrganizerInfo varchar(1000); Currency varchar(10); StartAt, EndAt timestamptz; Status varchar(32); IsFeatured boolean; ApprovedAt timestamptz; CancelReason varchar(1000); CreatedAt, UpdatedAt timestamptz | Full aggregate read; Id PK; Currency DEFAULT USD, IsFeatured DEFAULT false; owner/org/status indexes. |
| event_categories, event_category_assignments | Categories: Id uuid, Slug varchar(100), Name varchar(200), IsActive boolean, SortOrder integer, CreatedAt/UpdatedAt timestamptz. Assignments: EventId/CategoryId uuid | Full graph read; category Slug UNIQUE; assignments composite PK/FKs cascade. |
| shows | Id, EventId uuid; StartAt, EndAt timestamptz; Status varchar(32); MapVersionId uuid; CreatedAt, UpdatedAt timestamptz | Full graph read; Id PK; EventId FK events CASCADE; indexes EventId, (EventId,StartAt), MapVersionId. |
| ticket_types | Id, ShowId uuid; SeatMapSectionId uuid; Name varchar(200); Price numeric(18,2); Capacity, MinPerOrder, MaxPerOrder integer; Description varchar(1000); ImageMediaId uuid; SaleStartAt, SaleEndAt timestamptz; Status varchar(32); Revision integer; CreatedAt, UpdatedAt timestamptz | Full read; UPDATE Status/UpdatedAt/Revision as domain changes; Id PK; ShowId FK shows CASCADE; Revision DEFAULT 1; indexes/partial unique section/show; alternate key (Id,ShowId). |
| ticket_type_seat_allocations | ShowId, TicketTypeId, SeatDefinitionId uuid | Full graph AutoInclude; Close removes allocations; composite PK/FK to ticket_types; index TicketTypeId. |
| outbox_messages | id uuid; aggregate_type, aggregate_id, event_type text; payload_json jsonb; occurred_at, published_at timestamptz; attempts integer; next_attempt_at timestamptz; lease_until timestamptz; last_error text; quarantined_at timestamptz; quarantine_reason text; correlation_id text; dismissed_at timestamptz | INSERT {ticketTypeId, showId, occurredAt}; id PK; core fields NOT NULL; occurred_at/next_attempt_at DEFAULT now(), attempts DEFAULT 0; delivery state optional. |

## 5. Mapping hành động người dùng và database

### 5.1 Đóng ticket type → POST /api/catalog/ticket-types/{id:guid}/close

- Handler: TicketTypesController.CloseTicketType → CloseTicketTypeCommandHandler.
- Access: RequirePermission/catalog.tickettypes.manage; actor/org context.
- Request: ticket type ID trong route; không body.
- Response: HTTP 200, ApiResponse<TicketTypeDto> với event currency.
- Errors: 401/403; not found ngoài scope; domain validation/transition error.
- DB: BEGIN; lock venue/event; reload aggregate; locate ticket; gọi domain Close; update ticket theo transition và xóa seat allocations; insert outbox_messages event_type catalog.tickettype.closed, payload ticketTypeId/showId/occurredAt; COMMIT; resolve currency.

~~~sql
BEGIN;
SELECT * FROM public.events WHERE "Id"=@eventId FOR UPDATE;
UPDATE public.ticket_types
SET "Status"='Closed',
    "UpdatedAt"=CASE WHEN "Status"<>'Closed' THEN @now ELSE "UpdatedAt" END,
    "Revision"=CASE WHEN "Status"<>'Closed' THEN "Revision"+1 ELSE "Revision" END
WHERE "Id"=@ticketTypeId AND "ShowId"=@showId;
DELETE FROM public.ticket_type_seat_allocations
WHERE "ShowId"=@showId AND "TicketTypeId"=@ticketTypeId;
INSERT INTO outbox_messages
(id,aggregate_type,aggregate_id,event_type,payload_json,occurred_at,published_at,attempts,next_attempt_at,last_error,correlation_id)
VALUES (@id,@aggregateType,@ticketTypeId,'catalog.tickettype.closed',@payload,now(),NULL,0,now(),NULL,@correlationId);
COMMIT;
~~~

Transaction/lock/rollback: state và outbox cùng CommitEventAsync transaction; domain/persistence/outbox lỗi rollback cả hai. Retry retryable PostgreSQL abort tối đa 2 lần.
