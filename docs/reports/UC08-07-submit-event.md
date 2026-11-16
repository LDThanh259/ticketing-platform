# Báo cáo chức năng — UC08-07: Gửi duyệt / công bố sự kiện theo cấu hình

## 1. Tóm tắt chức năng

Organizer gửi event Draft vào quy trình publish. Catalog kiểm tra nội dung, banner, show/ticket setup, map requirements và payment currency; cài đặt server AutoApproveEvents quyết định chuyển thẳng Published hay PendingReview, còn trường AutoApprove trong request DTO không được dùng. Thay đổi aggregate và outbox EventPublished (nếu auto-approve) được commit cùng transaction và row lock. Thành công trả HTTP 200; lỗi kiểm tra không commit thay đổi.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| UC ID | UC08-07 |
| UC Name | Gửi duyệt / công bố sự kiện theo cấu hình |
| Description | Chuyển event Draft vào PendingReview hoặc Published theo cấu hình server. |
| Actor(s) | Ban tổ chức có catalog.events.publish. |
| Priority | Must have |
| Trigger | POST /api/catalog/events/{id:guid}/submit |
| Pre-Condition(s) | Đăng nhập; org context; event Draft thuộc actor/org. |
| Post-Condition(s) | Event ở PendingReview hoặc Published; outbox chỉ ghi khi Published. |
| Basic Flow | 1. Client gửi event ID.<br>2. API kiểm tra permission và org.<br>3. Handler khóa/reload aggregate, xác thực dữ liệu và điều kiện publish.<br>4. Mutate trạng thái theo AutoApproveEvents.<br>5. Lưu; nếu Published thì ghi EventPublished vào outbox cùng transaction.<br>6. Trả EventDto. |
| Alternative Flow | AutoApproveEvents=false: chuyển PendingReview, không phát EventPublished. |
| Exception Flow | Event không thuộc scope, không ở Draft, thiếu banner/show/ticket/capacity/map, currency không hỗ trợ hoặc map không hợp lệ: không commit; mã business error theo handler. |
| Business Rule(s) | Cần ít nhất một non-closed show; mỗi show active cần ticket type và capacity dương. Offline show cần snapshot map cùng venue/live revision; ticket section/capacity/allocation phải khớp. AutoApprove trong body không điều khiển kết quả. |
| Non-Functional Requirement | Transaction có row lock event và venue; outbox atomic với state nếu publish; rollback khi bất kỳ validate/save/outbox lỗi. |

## 3. Sequence diagram

![UC08-07 — Gửi duyệt / công bố sự kiện theo cấu hình](../diagrams/sequence/by-usecase/seq-UC08-07.png)

File chỉnh sửa: [seq-UC08-07.drawio](../diagrams/sequence/by-usecase/seq-UC08-07.drawio).

## 4. Bảng dữ liệu liên quan

CommitEventAsync tải full event graph. Các entity dưới đây được đọc; event status/timestamp được cập nhật. Khi publish, ghi thêm outbox_messages.

| Bảng | Cột đọc/ghi | Ràng buộc / quan hệ |
|---|---|---|
| events | Id uuid; OrganizationId, OrganizerId uuid; Title varchar(300); Description varchar(4000); Category varchar(100); Mode varchar(32); VenueId uuid; BannerMediaId, BannerMobileMediaId, OrganizerLogoMediaId uuid; DeliveryMode, RefundPolicy varchar(32); SupportContactName varchar(300); SupportContactPhone varchar(50); SeoKeywords varchar(500); BankName varchar(200); BankAccountNumber varchar(100); BankAccountHolder, BankBranch, OrganizerName varchar(300); OrganizerInfo varchar(1000); Currency varchar(10); StartAt, EndAt timestamptz; Status varchar(32); IsFeatured boolean; ApprovedAt timestamptz; CancelReason varchar(1000); CreatedAt, UpdatedAt timestamptz | Full row SELECT; UPDATE Status, ApprovedAt/UpdatedAt as domain sets. Id PK; Currency NOT NULL DEFAULT USD, IsFeatured NOT NULL DEFAULT false; indexes owner/org/status-time. |
| event_categories | Id uuid; Slug varchar(100); Name varchar(200); IsActive boolean; SortOrder integer; CreatedAt, UpdatedAt timestamptz | Id PK; Slug UNIQUE; fields NOT NULL; index (IsActive,SortOrder). |
| event_category_assignments | EventId, CategoryId uuid | Composite PK; FK events/categories ON DELETE CASCADE; index CategoryId. |
| shows | Id, EventId uuid; StartAt, EndAt timestamptz; Status varchar(32); MapVersionId uuid; CreatedAt, UpdatedAt timestamptz | Full read; EventId FK events CASCADE; indexes EventId, (EventId,StartAt), MapVersionId. |
| ticket_types | Id, ShowId uuid; SeatMapSectionId uuid; Name varchar(200); Price numeric(18,2); Capacity, MinPerOrder, MaxPerOrder integer; Description varchar(1000); ImageMediaId uuid; SaleStartAt, SaleEndAt timestamptz; Status varchar(32); Revision integer; CreatedAt, UpdatedAt timestamptz | Full read; ShowId FK shows CASCADE; core fields NOT NULL; Revision DEFAULT 1; indexes and partial unique section per show; alternate key (Id,ShowId). |
| ticket_type_seat_allocations | ShowId, TicketTypeId, SeatDefinitionId uuid | AutoInclude read; PK (ShowId,SeatDefinitionId); composite FK ticket_types(Id,ShowId) CASCADE; index TicketTypeId. |
| outbox_messages | id uuid; aggregate_type text; aggregate_id text; event_type text; payload_json jsonb; occurred_at timestamptz; published_at timestamptz; attempts integer; next_attempt_at timestamptz; lease_until timestamptz; last_error text; quarantined_at timestamptz; quarantine_reason text; correlation_id text; dismissed_at timestamptz | INSERT id, aggregate_type, aggregate_id, event_type, payload_json, occurred_at, published_at, attempts, next_attempt_at, last_error, correlation_id. id PK; required fields NOT NULL; defaults occurred_at/next_attempt_at=now(), attempts=0; optional fields nullable. |

MapDefinition snapshot/revision and payment currency support are read through module contracts. Event→show→ticket type and allocation relationships use Catalog FKs; map, seat and media IDs are loose cross-module refs.

## 5. Mapping hành động người dùng và database

### 5.1 Gửi duyệt event → POST /api/catalog/events/{id:guid}/submit

- Handler: EventsController.SubmitEvent → SubmitEventCommandHandler.
- Access: RequirePermission/catalog.events.publish; actor/org context bắt buộc.
- Request: event ID; action không đọc body, kể cả SubmitEventRequest.AutoApprove.
- Response: HTTP 200, ApiResponse<EventDto>.
- Errors: not found ngoài scope; conflict/domain validation nếu status hoặc điều kiện publish không đạt; 401/403 theo authorization.
- Thứ tự DB: BEGIN; clear tracker; lock venue rows theo Id tăng dần; lock event FOR UPDATE; reload categories/shows/tickets/allocations; validate; UPDATE event status/timestamp; nếu auto-publish, INSERT outbox_messages cùng transaction; COMMIT.

~~~sql
BEGIN;
SELECT * FROM public.events WHERE "Id"=@eventId FOR UPDATE;
-- Các SELECT split nạp category/show/ticket/seat allocation và Map Definition checks.
UPDATE public.events
SET "Status"=@nextStatus, "ApprovedAt"=@approvedAt, "UpdatedAt"=@now
WHERE "Id"=@eventId AND "OrganizerId"=@actorId AND "OrganizationId"=@organizationId;
-- Chỉ khi @nextStatus='Published':
INSERT INTO outbox_messages (id,aggregate_type,aggregate_id,event_type,payload_json,occurred_at,published_at,attempts,next_attempt_at,last_error,correlation_id)
VALUES (@outboxId,@aggregateType,@eventId,'catalog.event.published',@payload,now(),NULL,0,now(),NULL,@correlationId);
COMMIT;
~~~

Transaction/lock/rollback: CatalogRepository.CommitEventAsync tuần tự hóa bằng row locks, save state và outbox atomic; rollback khi validate/write lỗi; retry retryable PostgreSQL abort tối đa hai lần bổ sung.
