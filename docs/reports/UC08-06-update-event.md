# Báo cáo chức năng — UC08-06: Cập nhật sự kiện nháp

## 1. Tóm tắt chức năng

Organizer cập nhật event Draft thuộc chính user và organization, gồm thông tin, category và các tham chiếu media/venue. Handler kiểm tra currency change qua Booking transaction probe, xác minh category/media/venue, rồi dùng CommitEventAsync để lock và reload aggregate trước khi áp dụng thay đổi. Event và category assignments được lưu cùng transaction; Media owner repair chạy sau commit. API không ghi outbox.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| UC ID | UC08-06 |
| UC Name | Cập nhật sự kiện nháp |
| Description | Sửa thông tin event còn Draft trong scope organizer/org. |
| Actor(s) | Ban tổ chức có catalog.events.update. |
| Priority | Must have |
| Trigger | PUT /api/catalog/events/{id:guid} |
| Pre-Condition(s) | Đăng nhập; organization context; có quyền update event. |
| Post-Condition(s) | Event và category assignments được cập nhật; revision/timestamp domain đổi. |
| Basic Flow | 1. Client gửi payload update.<br>2. API lấy actor/org.<br>3. Handler validate category, media, venue, currency và Booking state.<br>4. CommitEventAsync lock/reload event, xác nhận owner/org và Draft.<br>5. Cập nhật event/category trong transaction rồi gọi Media owner contract.<br>6. Trả HTTP 200. |
| Alternative Flow | Currency bị bỏ qua thì giữ nguyên currency hiện tại. |
| Exception Flow | Không tìm thấy trong scope hoặc status khác Draft: not found/conflict theo handler; currency đổi khi đã có order/hold: conflict; Booking probe lỗi thì fail closed. |
| Business Rule(s) | Banner bắt buộc trong payload; category slug hợp lệ/active; Offline venue thuộc cùng organizer/org; EndAt > StartAt. Đổi Mode/Venue sẽ gỡ MapVersionId của các show theo domain. |
| Non-Functional Requirement | Aggregate được serialize bằng transaction và row lock; retry PostgreSQL retryable abort tối đa hai lần bổ sung. |

## 3. Sequence diagram

![UC08-06 — Cập nhật sự kiện nháp](../diagrams/sequence/by-usecase/seq-UC08-06.png)

File chỉnh sửa: [seq-UC08-06.drawio](../diagrams/sequence/by-usecase/seq-UC08-06.drawio).

## 4. Bảng dữ liệu liên quan

CommitEventAsync reload toàn aggregate; liệt kê đủ mapped columns của các entity được tải.

| Bảng | Cột đọc/ghi | Ràng buộc / quan hệ |
|---|---|---|
| events | Id uuid; OrganizationId, OrganizerId uuid; Title varchar(300); Description varchar(4000); Category varchar(100); Mode varchar(32); VenueId uuid; BannerMediaId, BannerMobileMediaId, OrganizerLogoMediaId uuid; DeliveryMode, RefundPolicy varchar(32); SupportContactName varchar(300); SupportContactPhone varchar(50); SeoKeywords varchar(500); BankName varchar(200); BankAccountNumber varchar(100); BankAccountHolder, BankBranch, OrganizerName varchar(300); OrganizerInfo varchar(1000); Currency varchar(10); StartAt, EndAt timestamptz; Status varchar(32); IsFeatured boolean; ApprovedAt timestamptz; CancelReason varchar(1000); CreatedAt, UpdatedAt timestamptz | SELECT full row; UPDATE details; Id PK; required columns NOT NULL; Currency DEFAULT USD; IsFeatured DEFAULT false; indexes owner/org/status-time. |
| event_categories | Id uuid; Slug varchar(100); Name varchar(200); IsActive boolean; SortOrder integer; CreatedAt, UpdatedAt timestamptz | SELECT category rows; Id PK; Slug UNIQUE; fields NOT NULL; index (IsActive,SortOrder). |
| event_category_assignments | EventId, CategoryId uuid | SELECT/replace assignments; composite PK; FK events/categories ON DELETE CASCADE; index CategoryId. |
| shows | Id, EventId uuid; StartAt, EndAt timestamptz; Status varchar(32); MapVersionId uuid; CreatedAt, UpdatedAt timestamptz | Loaded with aggregate; Id PK; EventId FK events CASCADE; indexes EventId, (EventId,StartAt), MapVersionId. Domain may clear MapVersionId when event Mode/Venue changes. |
| ticket_types | Id, ShowId uuid; SeatMapSectionId uuid; Name varchar(200); Price numeric(18,2); Capacity, MinPerOrder, MaxPerOrder integer; Description varchar(1000); ImageMediaId uuid; SaleStartAt, SaleEndAt timestamptz; Status varchar(32); Revision integer; CreatedAt, UpdatedAt timestamptz | Loaded full; Id PK; ShowId FK shows CASCADE; core fields NOT NULL; Revision DEFAULT 1; indexes ShowId/SeatMapSectionId; partial unique section per show; alternate key (Id,ShowId). |
| ticket_type_seat_allocations | ShowId, TicketTypeId, SeatDefinitionId uuid | Loaded by AutoInclude; composite PK (ShowId,SeatDefinitionId); FK (TicketTypeId,ShowId) → ticket_types(Id,ShowId) CASCADE; index TicketTypeId. |
| venues | Id uuid; OrganizerId uuid NULL; OrganizationId uuid; Name varchar(300); Province, District, Ward varchar(100); AddressDetail varchar(500); CreatedAt, UpdatedAt timestamptz | Venue is read for owner/org validation; Id PK; OrganizationId/Name NOT NULL; index OrganizerId. |
| Booking.orders | HoldId uuid | Read through BookingEventTransactionProbe only when currency changes; HoldId NOT NULL, UNIQUE, FK holds(Id) ON DELETE RESTRICT. |
| Booking.holds | Id uuid; ShowId uuid | Read through EXISTS probe; Id PK; ShowId NOT NULL and loose Catalog show reference, no cross-module FK; index ShowId. |

Booking orders/holds are checked through IEventTransactionProbe before currency change; Catalog does not directly write Booking data. Media ownership uses module contract, not Catalog SQL. Event↔show↔ticket type are physical FKs; VenueId, map/media/seat IDs are loose references.

## 5. Mapping hành động người dùng và database

### 5.1 Cập nhật event → PUT /api/catalog/events/{id:guid}

- Handler: EventsController.UpdateEvent → UpdateEventCommandHandler.
- Access: RequirePermission/catalog.events.update; actor + X-Organization-Id.
- Request: title, description, category fields, mode, venueId, banner/media IDs, delivery/refund/support/SEO/bank/organizer fields, startAt/endAt, optional currency.
- Response: HTTP 200, ApiResponse<EventDto>.
- Errors: 401/403; not found ngoài scope; conflict nếu không Draft hoặc currency không đổi được; validation error cho field/media/category/venue.
- Thứ tự DB: category/venue validation; nếu currency đổi thì BookingEventTransactionProbe chạy EXISTS qua orders.HoldId và holds.Id/ShowId; BEGIN; clear tracker; lock venue rows theo Id tăng dần; lock event FOR UPDATE; split reload graph; check owner/org/status Draft; UPDATE events; replace event_category_assignments; SaveChanges; commit; Media AttachOwner sau commit.

~~~sql
BEGIN;
SELECT * FROM public.venues WHERE "Id" = @venueId FOR UPDATE;
SELECT * FROM public.events WHERE "Id" = @eventId FOR UPDATE;
-- Chỉ khi currency khác giá trị hiện tại; probe chạy trên Booking database.
SELECT EXISTS (
  SELECT 1 FROM public.orders o
  WHERE EXISTS (SELECT 1 FROM public.holds h
    WHERE h."Id"=o."HoldId" AND h."ShowId"=ANY(@eventShowIds))
);
UPDATE public.events
SET "Title"=@title, "Description"=@description, "Mode"=@mode,
    "VenueId"=@venueId, "Currency"=@currency, "StartAt"=@startAt,
    "EndAt"=@endAt, "UpdatedAt"=now()
WHERE "Id"=@eventId AND "OrganizerId"=@actorId
  AND "OrganizationId"=@organizationId AND "Status"='Draft';
DELETE FROM public.event_category_assignments WHERE "EventId"=@eventId;
INSERT INTO public.event_category_assignments ("EventId","CategoryId")
VALUES (@eventId,@categoryId);
COMMIT;
~~~

Transaction/lock/rollback: CatalogRepository.CommitEventAsync rollback mọi DML khi validation/save/outbox-stage lỗi; retry retryable PostgreSQL abort tối đa 2 lần. Media AttachOwner chạy sau transaction, không thuộc rollback Catalog.
