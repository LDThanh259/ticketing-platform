# Báo cáo chức năng — UC10-05: Cập nhật giá, sức chứa và quy tắc hạng vé

## 1. Tóm tắt chức năng

Organizer cập nhật thông tin bán hoặc map allocation của ticket type thuộc owner/org. Handler yêu cầu ExpectedRevision khớp revision hiện tại và event ở Draft hoặc PendingReview; các trường chi tiết chỉ sửa trong Draft, còn map/capacity/allocation được chỉnh ở cả hai trạng thái. Aggregate được lock/reload, map và seat constraints được validate, rồi ticket fields/allocation/revision lưu atomically. API trả HTTP 200 cùng currency event.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| UC ID | UC10-05 |
| UC Name | Cập nhật giá, sức chứa và quy tắc hạng vé |
| Description | Cập nhật giá/chi tiết và hoặc section/capacity/ghế của ticket type. |
| Actor(s) | Ban tổ chức có catalog.tickettypes.manage. |
| Priority | Must have |
| Trigger | PUT /api/catalog/ticket-types/{id:guid} |
| Pre-Condition(s) | Đăng nhập; org context; ticket thuộc actor/org; ExpectedRevision được gửi và khớp. |
| Post-Condition(s) | Trường được phép sửa và revision được cập nhật; allocation phản ánh payload nếu được chỉ định. |
| Basic Flow | 1. Client gửi payload và ExpectedRevision.<br>2. API xác thực actor/org.<br>3. Handler lock/reload aggregate; kiểm tra revision, event/show status.<br>4. Xác thực map section/capacity/seat allocations.<br>5. Cập nhật ticket/allocation và commit.<br>6. Query currency và trả DTO. |
| Alternative Flow | Field null không xóa dữ liệu trừ khi cờ Specified tương ứng true; DescriptionSpecified, ImageMediaIdSpecified, SeatMapSectionSpecified và SeatDefinitionIdsSpecified điều khiển áp dụng null/replace. Omitted details giữ nguyên. |
| Exception Flow | Revision thiếu/cũ, event/show state không cho phép, map/seat/capacity invalid: conflict/validation error và rollback. |
| Business Rule(s) | Name/Price/Min/Max/Sale window và các chi tiết chỉ thay khi event Draft. Section/capacity/allocation được sửa khi Draft/PendingReview. GA không thể nhận seat IDs. |
| Non-Functional Requirement | Optimistic concurrency bằng Revision kết hợp event row lock; transaction atomic cho ticket và allocations. |

## 3. Sequence diagram

![UC10-05 — Cập nhật giá, sức chứa và quy tắc hạng vé](../diagrams/sequence/by-usecase/seq-UC10-05.png)

File chỉnh sửa: [seq-UC10-05.drawio](../diagrams/sequence/by-usecase/seq-UC10-05.drawio).

## 4. Bảng dữ liệu liên quan

| Bảng | Cột đọc/ghi | Ràng buộc / quan hệ |
|---|---|---|
| events | Id, OrganizationId, OrganizerId uuid; Title varchar(300); Description varchar(4000); Category varchar(100); Mode varchar(32); VenueId, BannerMediaId, BannerMobileMediaId, OrganizerLogoMediaId uuid; DeliveryMode, RefundPolicy varchar(32); SupportContactName varchar(300); SupportContactPhone varchar(50); SeoKeywords varchar(500); BankName varchar(200); BankAccountNumber varchar(100); BankAccountHolder, BankBranch, OrganizerName varchar(300); OrganizerInfo varchar(1000); Currency varchar(10); StartAt, EndAt timestamptz; Status varchar(32); IsFeatured boolean; ApprovedAt timestamptz; CancelReason varchar(1000); CreatedAt, UpdatedAt timestamptz | Full aggregate SELECT; Id PK; Currency DEFAULT USD; IsFeatured DEFAULT false; owner/org/status indexes. |
| event_categories, event_category_assignments | event_categories: Id uuid; Slug varchar(100); Name varchar(200); IsActive boolean; SortOrder integer; CreatedAt/UpdatedAt timestamptz. assignments: EventId/CategoryId uuid | Full graph read; category Slug UNIQUE; assignment composite PK/FKs cascade. |
| shows | Id, EventId uuid; StartAt, EndAt timestamptz; Status varchar(32); MapVersionId uuid; CreatedAt, UpdatedAt timestamptz | Full graph SELECT; Id PK; EventId FK events CASCADE; indexes EventId, (EventId,StartAt), MapVersionId. |
| ticket_types | Id, ShowId uuid; SeatMapSectionId uuid; Name varchar(200); Price numeric(18,2); Capacity, MinPerOrder, MaxPerOrder integer; Description varchar(1000); ImageMediaId uuid; SaleStartAt, SaleEndAt timestamptz; Status varchar(32); Revision integer; CreatedAt, UpdatedAt timestamptz | Full read; UPDATE supplied fields and Revision; Id PK; ShowId FK shows CASCADE; required mapped fields NOT NULL; Revision DEFAULT 1; indexes/partial unique section per show; alternate key (Id,ShowId). |
| ticket_type_seat_allocations | ShowId, TicketTypeId, SeatDefinitionId uuid | Read/replace when specified; PK (ShowId,SeatDefinitionId); composite FK to ticket_types(Id,ShowId) CASCADE; index TicketTypeId. |
| map_versions | Id uuid; CatalogVenueId uuid; VersionNumber integer; SchemaVersion integer; SnapshotJson jsonb; CreatedAt timestamptz | Read for section/seat validation; PK Id; unique (CatalogVenueId,VersionNumber); nonnull fields. |

MapDefinition snapshot validates section/seat IDs; CatalogVenueId, SeatDefinitionId and Media IDs are loose refs.

## 5. Mapping hành động người dùng và database

### 5.1 Cập nhật ticket type → PUT /api/catalog/ticket-types/{id:guid}

- Handler: TicketTypesController.UpdateTicketType → UpdateTicketTypeCommandHandler.
- Access: RequirePermission/catalog.tickettypes.manage; actor/org context.
- Request: seatMapSectionId + seatMapSectionSpecified; capacity; seatDefinitionIds + seatDefinitionIdsSpecified; optional name/price/minPerOrder/maxPerOrder/description + descriptionSpecified/imageMediaId + imageMediaIdSpecified/saleStartAt/saleEndAt; expectedRevision.
- Response: HTTP 200, ApiResponse<TicketTypeDto> với currency event.
- Errors: 401/403; not found nếu ngoài scope; conflict nếu stale revision hoặc status không hợp lệ; validation nếu map/alloc/capacity không hợp lệ.
- DB: BEGIN; lock venue/event; reload aggregate; load ticket and compare Revision; check event/show state; update ticket columns + revision; replace allocations nếu specified; SaveChanges; COMMIT; projection đọc currency.

~~~sql
BEGIN;
SELECT * FROM public.events WHERE "Id"=@eventId FOR UPDATE;
UPDATE public.ticket_types
SET "Name"=@name,"Price"=@price,"Capacity"=@capacity,
    "SeatMapSectionId"=@sectionId,"Revision"="Revision"+1,"UpdatedAt"=@now
WHERE "Id"=@ticketTypeId AND "Revision"=@expectedRevision;
DELETE FROM public.ticket_type_seat_allocations
WHERE "ShowId"=@showId AND "TicketTypeId"=@ticketTypeId;
INSERT INTO public.ticket_type_seat_allocations ("ShowId","TicketTypeId","SeatDefinitionId")
VALUES (@showId,@ticketTypeId,@seatId);
COMMIT;
~~~

Transaction/lock/rollback: Ticket and allocation changes rollback together on stale revision, invalid transition or database failure; retries only for repository retryable PostgreSQL aborts.
