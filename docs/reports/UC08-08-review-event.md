# Báo cáo chức năng — UC08-08: Duyệt hoặc từ chối sự kiện

## 1. Tóm tắt chức năng

Admin đã qua privileged MFA và có permission global duyệt hoặc từ chối event PendingReview. Handler lock/reload aggregate, kiểm tra precondition UpdatedAt nếu được gửi, validate map/currency khi approve, sau đó ghi quyết định, audit và integration outbox trong cùng transaction. EventPublished chỉ được phát khi approve; từ chối phát EventRejected. API trả HTTP 200 cùng EventDto.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| UC ID | UC08-08 |
| UC Name | Duyệt hoặc từ chối sự kiện |
| Description | Admin phê duyệt hoặc từ chối event đang chờ review. |
| Actor(s) | Quản trị viên / vận hành có catalog.events.approve.global và PrivilegedMfa. |
| Priority | Must have |
| Trigger | POST /api/catalog/events/{id:guid}/review |
| Pre-Condition(s) | Admin đăng nhập, privileged MFA; event PendingReview. |
| Post-Condition(s) | Trạng thái quyết định được lưu, có audit row và outbox event. |
| Basic Flow | 1. Admin gửi approve/reason/expectedUpdatedAt.<br>2. API kiểm tra quyền/MFA.<br>3. Handler lock/reload aggregate, kiểm tra version và trạng thái.<br>4. Approve: validate map/currency; reject: lưu lý do.<br>5. Ghi event, audit và outbox cùng transaction.<br>6. Trả EventDto. |
| Alternative Flow | approve=false ghi từ chối, không chạy kiểm tra payment currency; outbox loại EventRejected. |
| Exception Flow | Status không PendingReview, ExpectedUpdatedAt cũ, map/currency invalid hoặc không tìm thấy: transaction rollback. 401/403 qua authorization. |
| Business Rule(s) | ExpectedUpdatedAt nếu có so sánh ở độ chính xác microsecond. Audit action catalog.event.approve hoặc catalog.event.reject; target event; metadata organizerId và reason. |
| Non-Functional Requirement | Transaction atomic cho event/audit/outbox; row lock chống quyết định cạnh tranh. |

## 3. Sequence diagram

![UC08-08 — Duyệt hoặc từ chối sự kiện](../diagrams/sequence/by-usecase/seq-UC08-08.png)

File chỉnh sửa: [seq-UC08-08.drawio](../diagrams/sequence/by-usecase/seq-UC08-08.drawio).

## 4. Bảng dữ liệu liên quan

| Bảng | Cột đọc/ghi | Ràng buộc / quan hệ |
|---|---|---|
| events | Id uuid; OrganizationId, OrganizerId uuid; Title varchar(300); Description varchar(4000); Category varchar(100); Mode varchar(32); VenueId uuid; BannerMediaId, BannerMobileMediaId, OrganizerLogoMediaId uuid; DeliveryMode, RefundPolicy varchar(32); SupportContactName varchar(300); SupportContactPhone varchar(50); SeoKeywords varchar(500); BankName varchar(200); BankAccountNumber varchar(100); BankAccountHolder, BankBranch, OrganizerName varchar(300); OrganizerInfo varchar(1000); Currency varchar(10); StartAt, EndAt timestamptz; Status varchar(32); IsFeatured boolean; ApprovedAt timestamptz; CancelReason varchar(1000); CreatedAt, UpdatedAt timestamptz | CommitEventAsync đọc aggregate, cập nhật Status/ApprovedAt/CancelReason/UpdatedAt theo quyết định; Id PK; Currency DEFAULT USD; indexes owner/org/status-time. |
| event_categories, event_category_assignments | event_categories: Id uuid, Slug varchar(100), Name varchar(200), IsActive boolean, SortOrder integer, CreatedAt/UpdatedAt timestamptz; assignments: EventId/CategoryId uuid | Category Id PK, Slug UNIQUE; assignment composite PK/FKs tới events và categories CASCADE; index category. |
| shows, ticket_types, ticket_type_seat_allocations | Shows: Id/EventId uuid, StartAt/EndAt timestamptz, Status varchar(32), MapVersionId uuid, CreatedAt/UpdatedAt timestamptz. TicketTypes: Id/ShowId uuid, SeatMapSectionId uuid, Name varchar(200), Price numeric(18,2), Capacity/MinPerOrder/MaxPerOrder integer, Description varchar(1000), ImageMediaId uuid, SaleStartAt/SaleEndAt timestamptz, Status varchar(32), Revision integer, CreatedAt/UpdatedAt timestamptz. Allocations: ShowId/TicketTypeId/SeatDefinitionId uuid | Shows.EventId FK events CASCADE; TicketTypes.ShowId FK shows CASCADE, Revision DEFAULT 1, unique partial section/show, alternate (Id,ShowId); allocations PK (ShowId,SeatDefinitionId), composite FK to ticket_types. All are full aggregate read. |
| audit_logs | id uuid; actor_user_id uuid; action text; target_type text; target_id text; metadata_json text; ip_address text; user_agent text; created_at timestamptz | INSERT; id PK; actor_user_id nullable FK users(id) ON DELETE SET NULL; action NOT NULL; other listed fields nullable except created_at. Shared Identity audit table; writer serializes metadata JSON and casts input as jsonb. |
| outbox_messages | id uuid; aggregate_type, aggregate_id, event_type text; payload_json jsonb; occurred_at, published_at timestamptz; attempts integer; next_attempt_at timestamptz; lease_until timestamptz; last_error text; quarantined_at timestamptz; quarantine_reason text; correlation_id text; dismissed_at timestamptz | INSERT core event columns; id PK; required fields NOT NULL; occurred_at/next_attempt_at DEFAULT now(), attempts DEFAULT 0; remaining delivery state nullable. |

MapDefinition versions/revisions and payment currency support are read through contracts for approval validation. Catalog FKs: events→shows→ticket_types and event→category assignments; audit actor has shared Identity FK; outbox aggregate IDs are text values, not FKs.

## 5. Mapping hành động người dùng và database

### 5.1 Review event → POST /api/catalog/events/{id:guid}/review

- Handler: EventsController.ReviewEvent → ReviewEventCommandHandler.
- Access: RequirePermission/catalog.events.approve.global and PrivilegedMfa.
- Request: { approve, reason?, expectedUpdatedAt? }.
- Response: HTTP 200, ApiResponse<EventDto>.
- Errors: 401/403 auth/MFA; 404 event missing; conflict nếu status/version sai; validation khi approve map/currency không hợp lệ.
- Thứ tự DB: BEGIN; lock venue/event; reload aggregate; validate PendingReview/version; UPDATE events; INSERT audit_logs; INSERT outbox_messages với EventPublished hoặc EventRejected; COMMIT.

~~~sql
BEGIN;
SELECT * FROM public.events WHERE "Id"=@eventId FOR UPDATE;
UPDATE public.events SET "Status"=@status,"ApprovedAt"=@approvedAt,
  "CancelReason"=@reason,"UpdatedAt"=@now
WHERE "Id"=@eventId AND "Status"='PendingReview';
INSERT INTO audit_logs (id,actor_user_id,action,target_type,target_id,metadata_json,ip_address,user_agent,created_at)
VALUES (@auditId,@actorId,@action,'event',@eventId,@metadata,@ip,@userAgent,@now);
INSERT INTO outbox_messages
(id,aggregate_type,aggregate_id,event_type,payload_json,occurred_at,published_at,attempts,next_attempt_at,last_error,correlation_id)
VALUES (@outboxId,@aggregateType,@eventId,@eventType,@payload,now(),NULL,0,now(),NULL,@correlationId);
COMMIT;
~~~

Transaction/lock/rollback: event, audit và outbox dùng cùng transaction PostgreSQL; mọi lỗi rollback cả ba. Row lock event serialize review cạnh tranh.
