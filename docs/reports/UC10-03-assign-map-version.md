# Báo cáo chức năng — UC10-03: Gán phiên bản sơ đồ cho suất diễn

## 1. Tóm tắt chức năng

Organizer gán snapshot Map Definition cho show của event Draft hoặc PendingReview. Handler xác nhận event Offline có venue, snapshot thuộc đúng venue và khớp live revision, đồng thời kiểm tra trạng thái show và tính hợp lệ của ticket section/capacity/allocation. CommitEventAsync khóa/reload event aggregate rồi cập nhật shows.MapVersionId và UpdatedAt. Không ghi outbox; API trả HTTP 200.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| UC ID | UC10-03 |
| UC Name | Gán phiên bản sơ đồ cho suất diễn |
| Description | Gắn immutable map snapshot phù hợp vào show. |
| Actor(s) | Ban tổ chức có catalog.shows.manage. |
| Priority | Must have |
| Trigger | POST /api/catalog/shows/{showId:guid}/map-version |
| Pre-Condition(s) | Đăng nhập; org context; show thuộc actor/org. |
| Post-Condition(s) | shows.MapVersionId trỏ tới snapshot hợp lệ. |
| Basic Flow | 1. Client gửi MapVersionId.<br>2. API xác nhận actor/org.<br>3. Handler đọc snapshot/revision Map Definition.<br>4. Catalog lock/reload aggregate và validate event/show/ticket allocation.<br>5. Update show, commit, trả DTO. |
| Alternative Flow | Khi đổi sang snapshot kế nhiệm, validation allocation được phép hoàn tất ở luồng cập nhật tương ứng; handler chỉ áp dụng validation hiện tại theo nhánh map cũ/mới. |
| Exception Flow | Event không Draft/PendingReview, không Offline/venue, show Cancelled/Completed, map thiếu/venue khác/stale revision hoặc allocation không hợp lệ: không commit. |
| Business Rule(s) | Snapshot phải thuộc CatalogVenueId của event và Version bằng live revision. Show không được Cancelled/Completed. |
| Non-Functional Requirement | Catalog aggregate mutation có row lock; Map Definition đọc qua module contract; không có shared transaction cross-module. |

## 3. Sequence diagram

![UC10-03 — Gán phiên bản sơ đồ cho suất diễn](../diagrams/sequence/by-usecase/seq-UC10-03.png)

File chỉnh sửa: [seq-UC10-03.drawio](../diagrams/sequence/by-usecase/seq-UC10-03.drawio).

## 4. Bảng dữ liệu liên quan

| Bảng | Cột đọc/ghi | Ràng buộc / quan hệ |
|---|---|---|
| events | Id, OrganizationId, OrganizerId uuid; Title varchar(300); Description varchar(4000); Category varchar(100); Mode varchar(32); VenueId uuid; BannerMediaId, BannerMobileMediaId, OrganizerLogoMediaId uuid; DeliveryMode, RefundPolicy varchar(32); SupportContactName varchar(300); SupportContactPhone varchar(50); SeoKeywords varchar(500); BankName varchar(200); BankAccountNumber varchar(100); BankAccountHolder, BankBranch, OrganizerName varchar(300); OrganizerInfo varchar(1000); Currency varchar(10); StartAt, EndAt timestamptz; Status varchar(32); IsFeatured boolean; ApprovedAt timestamptz; CancelReason varchar(1000); CreatedAt, UpdatedAt timestamptz | Full aggregate read; Id PK; required fields NOT NULL; defaults Currency=USD, IsFeatured=false; owner/org/status indexes. |
| event_categories, event_category_assignments | Categories: Id uuid, Slug varchar(100), Name varchar(200), IsActive boolean, SortOrder integer, CreatedAt/UpdatedAt timestamptz; assignments EventId/CategoryId uuid | Full graph read; category Slug UNIQUE; assignment composite PK, cascade FKs. |
| shows | Id, EventId uuid; StartAt, EndAt timestamptz; Status varchar(32); MapVersionId uuid; CreatedAt, UpdatedAt timestamptz | Full read; UPDATE MapVersionId, UpdatedAt; Id PK; EventId FK events CASCADE; index MapVersionId. |
| ticket_types, ticket_type_seat_allocations | TicketTypes: Id/ShowId uuid, SeatMapSectionId uuid, Name varchar(200), Price numeric(18,2), Capacity/MinPerOrder/MaxPerOrder integer, Description varchar(1000), ImageMediaId uuid, SaleStartAt/SaleEndAt timestamptz, Status varchar(32), Revision integer, CreatedAt/UpdatedAt timestamptz. Allocations: ShowId/TicketTypeId/SeatDefinitionId uuid | Full aggregate read; ticket_types.ShowId FK shows; Revision DEFAULT 1; indexes/partial unique section; allocations PK (ShowId,SeatDefinitionId), composite FK ticket_types(Id,ShowId), index TicketTypeId. |
| map_versions | Id uuid; CatalogVenueId uuid; VersionNumber integer; SchemaVersion integer; SnapshotJson jsonb; CreatedAt timestamptz | Read by map ID; Id PK; CatalogVenueId/VersionNumber UNIQUE; required fields NOT NULL; immutable snapshot by application guard. |
| map_venue_revisions | CatalogVenueId uuid; Version bigint; UpdatedAt timestamptz | Read live revision; CatalogVenueId PK; Version NOT NULL concurrency token; loose Catalog venue reference. |

Map section/seat definitions are read from snapshot validation. CatalogVenueId, MapVersionId, SeatDefinitionId are loose references without Catalog FK. No outbox/audit write.

## 5. Mapping hành động người dùng và database

### 5.1 Gán snapshot map → POST /api/catalog/shows/{showId:guid}/map-version

- Handler: ShowsController.AssignMapVersion → AssignMapVersionCommandHandler.
- Access: RequirePermission/catalog.shows.manage; actor/org context.
- Request: { mapVersionId }.
- Response: HTTP 200, ApiResponse<ShowDto>.
- Errors: 401/403; 404 khi scope/map không tồn tại; conflict/validation khi venue, revision, state hoặc allocation không hợp lệ.
- DB: đọc map_versions và map_venue_revisions; BEGIN CommitEventAsync; lock venue/event; reload aggregate; validate owner/org, Draft/PendingReview, Offline, show status và allocation; UPDATE shows.MapVersionId/UpdatedAt; commit.

~~~sql
SELECT "Id","CatalogVenueId","VersionNumber","SchemaVersion","SnapshotJson"
FROM public.map_versions WHERE "Id"=@mapVersionId;
SELECT "CatalogVenueId","Version" FROM public.map_venue_revisions
WHERE "CatalogVenueId"=@venueId;
BEGIN;
SELECT * FROM public.events WHERE "Id"=@eventId FOR UPDATE;
UPDATE public.shows SET "MapVersionId"=@mapVersionId,"UpdatedAt"=@now
WHERE "Id"=@showId AND "EventId"=@eventId;
COMMIT;
~~~

Transaction/lock/rollback: Catalog update rollback khi validation/save lỗi; Map Definition reads chạy ngoài transaction Catalog nên không có cross-database atomic snapshot check.
