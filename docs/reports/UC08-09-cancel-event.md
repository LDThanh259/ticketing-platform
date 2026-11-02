# Báo cáo chức năng — UC08-09: Hủy sự kiện

## 1. Tóm tắt chức năng

Organizer có quyền hủy event thuộc user và organization hiện tại, gửi lý do hủy. Handler mở CommitEventAsync, lock venue/event, reload aggregate và gọi domain transition Cancel; khi thành công event được đánh dấu Cancelled và ghi integration event catalog.event.cancelled trong cùng transaction. Event không tồn tại ngoài scope hoặc transition không hợp lệ thì không commit. Response là EventDto với HTTP 200.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| UC ID | UC08-09 |
| UC Name | Hủy sự kiện |
| Description | Hủy event và lưu lý do trong scope owner/org. |
| Actor(s) | Ban tổ chức có catalog.events.cancel. |
| Priority | Must have |
| Trigger | POST /api/catalog/events/{id:guid}/cancel |
| Pre-Condition(s) | Đăng nhập; organization context; permission; event thuộc actor/org. |
| Post-Condition(s) | Event Cancelled, ghi lý do và outbox cancellation event. |
| Basic Flow | 1. Client gửi event ID và reason.<br>2. API lấy actor/org.<br>3. Repository lock/reload event và xác nhận scope.<br>4. Domain áp dụng Cancel.<br>5. Lưu event và outbox cùng transaction.<br>6. Trả EventDto. |
| Alternative Flow | Không có. |
| Exception Flow | Event không trong scope trả not found; transition không hợp lệ trả conflict/business error; lỗi DB/outbox rollback. |
| Business Rule(s) | Lý do hủy bắt buộc theo request DTO. Domain kiểm soát transition trạng thái; không có suy diễn về trạng thái nào ngoài transition được chấp nhận. |
| Non-Functional Requirement | Row lock event; outbox atomic với trạng thái; retry retryable PostgreSQL abort. |

## 3. Sequence diagram

![UC08-09 — Hủy sự kiện](../diagrams/sequence/by-usecase/seq-UC08-09.png)

File chỉnh sửa: [seq-UC08-09.drawio](../diagrams/sequence/by-usecase/seq-UC08-09.drawio).

## 4. Bảng dữ liệu liên quan

CommitEventAsync đọc toàn aggregate; event và outbox được ghi.

| Bảng | Cột đọc/ghi | Ràng buộc / quan hệ |
|---|---|---|
| events | Id uuid; OrganizationId, OrganizerId uuid; Title varchar(300); Description varchar(4000); Category varchar(100); Mode varchar(32); VenueId uuid; BannerMediaId, BannerMobileMediaId, OrganizerLogoMediaId uuid; DeliveryMode, RefundPolicy varchar(32); SupportContactName varchar(300); SupportContactPhone varchar(50); SeoKeywords varchar(500); BankName varchar(200); BankAccountNumber varchar(100); BankAccountHolder, BankBranch, OrganizerName varchar(300); OrganizerInfo varchar(1000); Currency varchar(10); StartAt, EndAt timestamptz; Status varchar(32); IsFeatured boolean; ApprovedAt timestamptz; CancelReason varchar(1000); CreatedAt, UpdatedAt timestamptz | Full read; UPDATE Status, CancelReason, UpdatedAt; Id PK; required fields NOT NULL; Currency DEFAULT USD, IsFeatured DEFAULT false; owner/org/status indexes. |
| event_categories | Id uuid; Slug varchar(100); Name varchar(200); IsActive boolean; SortOrder integer; CreatedAt, UpdatedAt timestamptz | Full graph read; Id PK; Slug UNIQUE; index (IsActive,SortOrder). |
| event_category_assignments | EventId, CategoryId uuid | Composite PK; FK events/categories ON DELETE CASCADE; index CategoryId. |
| shows | Id, EventId uuid; StartAt, EndAt timestamptz; Status varchar(32); MapVersionId uuid; CreatedAt, UpdatedAt timestamptz | Full graph read; EventId FK events CASCADE; indexes EventId, (EventId,StartAt), MapVersionId. |
| ticket_types | Id, ShowId uuid; SeatMapSectionId uuid; Name varchar(200); Price numeric(18,2); Capacity, MinPerOrder, MaxPerOrder integer; Description varchar(1000); ImageMediaId uuid; SaleStartAt, SaleEndAt timestamptz; Status varchar(32); Revision integer; CreatedAt, UpdatedAt timestamptz | Full graph read; ShowId FK shows CASCADE; Revision DEFAULT 1; section/show partial unique; alternate key (Id,ShowId). |
| ticket_type_seat_allocations | ShowId, TicketTypeId, SeatDefinitionId uuid | Full graph AutoInclude; PK (ShowId,SeatDefinitionId); composite FK to ticket_types(Id,ShowId) CASCADE; index TicketTypeId. |
| outbox_messages | id uuid; aggregate_type, aggregate_id, event_type text; payload_json jsonb; occurred_at, published_at timestamptz; attempts integer; next_attempt_at timestamptz; lease_until timestamptz; last_error text; quarantined_at timestamptz; quarantine_reason text; correlation_id text; dismissed_at timestamptz | INSERT event row; id PK; required columns NOT NULL; occurred_at/next_attempt_at DEFAULT now(), attempts DEFAULT 0; delivery columns nullable. |

Catalog relationships: events 1:N shows; shows 1:N ticket types; event categories via assignment; ticket allocations by composite FK. Outbox uses text aggregate ID and no FK.

## 5. Mapping hành động người dùng và database

### 5.1 Hủy event → POST /api/catalog/events/{id:guid}/cancel

- Handler: EventsController.CancelEvent → CancelEventCommandHandler.
- Access: RequirePermission/catalog.events.cancel; actor và X-Organization-Id.
- Request: body { reason } với reason bắt buộc.
- Response: HTTP 200, ApiResponse<EventDto>.
- Errors: 401/403; not found nếu event ngoài owner/org; business conflict cho transition không hợp lệ.
- DB: BEGIN; lock venue theo thứ tự ID; lock event FOR UPDATE; reload event graph; gọi domain Cancel(reason); UPDATE events Status/CancelReason/UpdatedAt; INSERT outbox_messages event_type catalog.event.cancelled; COMMIT.

~~~sql
BEGIN;
SELECT * FROM public.events WHERE "Id"=@eventId FOR UPDATE;
UPDATE public.events SET "Status"='Cancelled',"CancelReason"=@reason,"UpdatedAt"=@now
WHERE "Id"=@eventId AND "OrganizerId"=@actorId AND "OrganizationId"=@organizationId;
INSERT INTO outbox_messages
(id,aggregate_type,aggregate_id,event_type,payload_json,occurred_at,published_at,attempts,next_attempt_at,last_error,correlation_id)
VALUES (@id,@aggregateType,@eventId,'catalog.event.cancelled',@payload,now(),NULL,0,now(),NULL,@correlationId);
COMMIT;
~~~

Transaction/lock/rollback: state và outbox cùng CommitEventAsync transaction. Lỗi validation, persistence hoặc outbox rollback toàn bộ; retry retryable PostgreSQL abort tối đa 2 lần.
