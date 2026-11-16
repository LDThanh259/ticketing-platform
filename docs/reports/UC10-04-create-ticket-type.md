# Báo cáo chức năng — UC10-04: Tạo hạng vé

## 1. Tóm tắt chức năng

Organizer thêm hạng vé GA hoặc reserved vào show của event Draft. Handler khóa/reload event aggregate, xác nhận ownership và trạng thái, kiểm tra giá/currency, sức chứa, ticket section và seat allocation qua Map Definition nếu là reserved seating. Ticket type và allocation được lưu cùng transaction; Media ownership được gắn sau commit bằng module contract. ClientId hỗ trợ retry phù hợp; API trả HTTP 200 với currency event.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| UC ID | UC10-04 |
| UC Name | Tạo hạng vé |
| Description | Thêm ticket type GA hoặc reserved cho show. |
| Actor(s) | Ban tổ chức có catalog.tickettypes.manage. |
| Priority | Must have |
| Trigger | POST /api/catalog/shows/{showId:guid}/ticket-types |
| Pre-Condition(s) | Đăng nhập; org context; show thuộc actor/org; event Draft với ticket type mới. |
| Post-Condition(s) | ticket_types và seat allocations được lưu; media owner được gắn nếu có. |
| Basic Flow | 1. Client gửi thông tin ticket và allocation.<br>2. API xác thực actor/org.<br>3. Handler kiểm tra idempotency, scope/status, giá/capacity và map section.<br>4. Catalog lưu ticket + seat allocation atomically.<br>5. Media contract gắn owner; query currency; trả DTO. |
| Alternative Flow | ClientId trùng ticket trong cùng show và request fingerprint khớp: trả lại ticket hiện tại và có thể repair media ownership. |
| Exception Flow | ClientId thuộc show khác hoặc fingerprint khác: conflict; event không Draft/show đóng, map/section/seat/capacity/price sai: validation/conflict. |
| Business Rule(s) | Capacity > 0; Price ≥ 0 và theo số chữ số thập phân currency event. Reserved ticket cần venue, show map version, section hợp lệ; seats mặc định lấy toàn bộ section nếu không truyền. GA không nhận SeatDefinitionIds. |
| Non-Functional Requirement | Ticket + allocations trong cùng PostgreSQL transaction; media attach là side effect sau commit. |

## 3. Sequence diagram

![UC10-04 — Tạo hạng vé](../diagrams/sequence/by-usecase/seq-UC10-04.png)

File chỉnh sửa: [seq-UC10-04.drawio](../diagrams/sequence/by-usecase/seq-UC10-04.drawio).

## 4. Bảng dữ liệu liên quan

CommitEventAsync đọc toàn aggregate trước khi thay đổi. Các cột event/show/ticket entity được nạp đầy đủ.

| Bảng | Cột đọc/ghi | Ràng buộc / quan hệ |
|---|---|---|
| events | Id, OrganizationId, OrganizerId uuid; Title varchar(300); Description varchar(4000); Category varchar(100); Mode varchar(32); VenueId, BannerMediaId, BannerMobileMediaId, OrganizerLogoMediaId uuid; DeliveryMode, RefundPolicy varchar(32); SupportContactName varchar(300); SupportContactPhone varchar(50); SeoKeywords varchar(500); BankName varchar(200); BankAccountNumber varchar(100); BankAccountHolder, BankBranch, OrganizerName varchar(300); OrganizerInfo varchar(1000); Currency varchar(10); StartAt, EndAt timestamptz; Status varchar(32); IsFeatured boolean; ApprovedAt timestamptz; CancelReason varchar(1000); CreatedAt, UpdatedAt timestamptz | Full graph read; Id PK; required fields NOT NULL; Currency DEFAULT USD, IsFeatured DEFAULT false; owner/org/status indexes. |
| event_categories, event_category_assignments | Category fields: Id uuid, Slug varchar(100), Name varchar(200), IsActive boolean, SortOrder integer, CreatedAt/UpdatedAt timestamptz. Assignment EventId/CategoryId uuid | Full graph read; category Slug UNIQUE; assignment composite PK and cascade FKs. |
| shows | Id, EventId uuid; StartAt, EndAt timestamptz; Status varchar(32); MapVersionId uuid; CreatedAt, UpdatedAt timestamptz | Full graph read; Id PK; EventId FK events CASCADE; indexes EventId, (EventId,StartAt), MapVersionId. |
| ticket_types | Id, ShowId uuid; SeatMapSectionId uuid; Name varchar(200); Price numeric(18,2); Capacity, MinPerOrder, MaxPerOrder integer; Description varchar(1000); ImageMediaId uuid; SaleStartAt, SaleEndAt timestamptz; Status varchar(32); Revision integer; CreatedAt, UpdatedAt timestamptz | INSERT new row; Id PK; ShowId NOT NULL FK shows(Id) CASCADE; mapped core fields NOT NULL; Revision DEFAULT 1; index ShowId/SeatMapSectionId; partial unique (ShowId,SeatMapSectionId); alternate key (Id,ShowId). |
| ticket_type_seat_allocations | ShowId, TicketTypeId, SeatDefinitionId uuid | SELECT existing plus INSERT allocation; PK (ShowId,SeatDefinitionId) prevents duplicate seat allocation in a show; composite FK (TicketTypeId,ShowId) → ticket_types(Id,ShowId) CASCADE; index TicketTypeId. |
| map_versions | Id uuid; CatalogVenueId uuid; VersionNumber integer; SchemaVersion integer; SnapshotJson jsonb; CreatedAt timestamptz | Read assigned map snapshot; Id PK; unique (CatalogVenueId,VersionNumber); NOT NULL columns; immutable snapshot. |

Map section/seat validation uses the version snapshot through Map Definition contract. ImageMediaId and seat IDs are loose cross-module refs; Media ownership is not written by Catalog SQL.

## 5. Mapping hành động người dùng và database

### 5.1 Tạo ticket type → POST /api/catalog/shows/{showId:guid}/ticket-types

- Handler: TicketTypesController.CreateTicketType → CreateTicketTypeCommandHandler.
- Access: RequirePermission/catalog.tickettypes.manage; actor và X-Organization-Id.
- Request: { seatMapSectionId?, name, price, capacity, minPerOrder, maxPerOrder, description?, imageMediaId?, saleStartAt, saleEndAt, clientId?, seatDefinitionIds? }.
- Response: HTTP 200, ApiResponse<TicketTypeDto> kèm event currency.
- Errors: 401/403; not found ngoài scope; conflict với idempotency key/resource; validation cho ticket/map/capacity/seat/price.
- Thứ tự DB: validate media và idempotency; đọc map snapshot nếu reserved; BEGIN; lock venue/event; reload aggregate; kiểm tra status/scope; thêm ticket type và allocations; SaveChanges; COMMIT; Media AttachOwner; query currency.
- Status khởi tạo lấy từ domain: Scheduled nếu SaleStartAt còn ở tương lai, ngược lại OnSale.

~~~sql
BEGIN;
SELECT * FROM public.events WHERE "Id"=@eventId FOR UPDATE;
INSERT INTO public.ticket_types
("Id","ShowId","SeatMapSectionId","Name","Price","Capacity","MinPerOrder","MaxPerOrder","Description","ImageMediaId","SaleStartAt","SaleEndAt","Status","Revision","CreatedAt","UpdatedAt")
VALUES (@id,@showId,@sectionId,@name,@price,@capacity,@min,@max,@description,@imageId,@saleStart,@saleEnd,@statusFromSaleStart,1,now(),now());
INSERT INTO public.ticket_type_seat_allocations ("ShowId","TicketTypeId","SeatDefinitionId")
VALUES (@showId,@ticketTypeId,@seatId);
COMMIT;
~~~

Transaction/lock/rollback: ticket type và allocation cùng CommitEventAsync transaction; validation/persistence failure rollback. Media owner attach sau commit không thuộc transaction Catalog.
