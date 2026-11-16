# Báo cáo chức năng — UC08-05: Tạo sự kiện nháp

## 1. Tóm tắt chức năng

Organizer có permission tạo event trong organization hiện hành, kèm category và tùy chọn venue offline. Handler kiểm tra currency, category slug, banner/media ownership và venue ownership, sau đó tạo event ở trạng thái Draft. Catalog lưu event cùng category assignment trước khi gọi Media contract để gắn owner; Media failure sau bước lưu có thể được sửa bằng lần retry. API trả HTTP 200; không có outbox event cho thao tác tạo nháp.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| UC ID | UC08-05 |
| UC Name | Tạo sự kiện nháp |
| Description | Tạo event Draft thuộc organizer và organization hiện hành. |
| Actor(s) | Ban tổ chức có catalog.events.create. |
| Priority | Must have |
| Trigger | POST /api/catalog/events |
| Pre-Condition(s) | Đăng nhập; X-Organization-Id hợp lệ; có quyền tạo event. |
| Post-Condition(s) | Event và category assignments được lưu; response EventDto. |
| Basic Flow | 1. Client gửi thông tin event.<br>2. API lấy actor/org context.<br>3. Handler kiểm tra category, currency, media và venue.<br>4. Lưu event Draft và assignment.<br>5. Media contract gắn owner cho media IDs.<br>6. Trả HTTP 200. |
| Alternative Flow | ClientId đã gắn với event cùng owner/org: trả event hiện có sau kiểm tra/repair media ownership. |
| Exception Flow | ClientId thuộc scope khác: conflict. Category, currency, media, venue hoặc domain validation không hợp lệ: business validation error. Thiếu actor/org: 401/403. |
| Business Rule(s) | Banner bắt buộc; currency rỗng mặc định USD và phải được hỗ trợ; category slug được trim/lowercase/deduplicate và phải tồn tại/active; Offline cần venue cùng owner/org; EndAt phải sau StartAt. |
| Non-Functional Requirement | ClientId hỗ trợ retry idempotent theo event ID; media ownership là side effect qua module khác, không cùng transaction Catalog. |

## 3. Sequence diagram

![UC08-05 — Tạo sự kiện nháp](../diagrams/sequence/by-usecase/seq-UC08-05.png)

File chỉnh sửa: [seq-UC08-05.drawio](../diagrams/sequence/by-usecase/seq-UC08-05.drawio).

## 4. Bảng dữ liệu liên quan

### Catalog

| Bảng | Cột đọc/ghi | Ràng buộc / quan hệ |
|---|---|---|
| events | Id uuid; OrganizationId, OrganizerId uuid; Title varchar(300); Description varchar(4000); Category varchar(100); Mode varchar(32); VenueId uuid; BannerMediaId, BannerMobileMediaId, OrganizerLogoMediaId uuid; DeliveryMode, RefundPolicy varchar(32); SupportContactName varchar(300); SupportContactPhone varchar(50); SeoKeywords varchar(500); BankName varchar(200); BankAccountNumber varchar(100); BankAccountHolder, BankBranch, OrganizerName varchar(300); OrganizerInfo varchar(1000); Currency varchar(10); StartAt, EndAt timestamptz; Status varchar(32); IsFeatured boolean; ApprovedAt timestamptz; CancelReason varchar(1000); CreatedAt, UpdatedAt timestamptz | INSERT các mapped fields; Id PK; owner/org/title/mode/currency/dates/status/timestamps NOT NULL; Currency DEFAULT USD; IsFeatured DEFAULT false. Index OrganizerId, OrganizationId, (Status,StartAt), (Status,IsFeatured,StartAt). Venue/media IDs không FK vật lý. |
| event_categories | Id uuid; Slug varchar(100); Name varchar(200); IsActive boolean; SortOrder integer; CreatedAt, UpdatedAt timestamptz | SELECT để resolve slug; Id PK; Slug UNIQUE; fields NOT NULL; index (IsActive,SortOrder). |
| event_category_assignments | EventId, CategoryId uuid | INSERT; composite PK; FK events/categories ON DELETE CASCADE; index CategoryId. |
| venues | Id uuid; OrganizerId uuid NULL; OrganizationId uuid; Name varchar(300); Province, District, Ward varchar(100); AddressDetail varchar(500); CreatedAt, UpdatedAt timestamptz | Chỉ đọc khi event Offline; Id PK; OrganizationId/Name NOT NULL; index OrganizerId. Event.VenueId không có FK vật lý tới bảng này. |

Media metadata/ownership được xác minh và gắn qua IMediaReader; Catalog không truy vấn trực tiếp bảng Media. Không ghi shows, ticket_types, audit_logs hay outbox_messages.

## 5. Mapping hành động người dùng và database

### 5.1 Tạo event → POST /api/catalog/events

- Handler: EventsController.CreateEvent → CreateEventCommandHandler.
- Access: RequirePermission/catalog.events.create; actor từ ICurrentUserContext; organization từ X-Organization-Id.
- Request: title, description, categorySlugs/category/categorySlug, mode, venueId, bannerMediaId (bắt buộc), bannerMobileMediaId, organizerLogoMediaId, delivery/refund/support/SEO/bank/organizer fields, startAt, endAt, currency, clientId.
- Response: HTTP 200, ApiResponse<EventDto>, message Event created.
- Errors: 401/403 authorization; Conflict nếu ClientId đã thuộc scope khác; validation errors cho currency/category/media/venue/domain.
- Thứ tự xử lý: resolve category slugs và currency; kiểm tra media/venue; INSERT events với Status=Draft; INSERT assignment cho từng category; sau Catalog save, gọi Media AttachOwnerAsync. Catalog save dùng SaveChanges; không có lock row hoặc outbox.

~~~sql
SELECT * FROM public.event_categories
WHERE "Slug" = ANY(@normalizedSlugs) AND "IsActive" = true;
SELECT * FROM public.venues
WHERE "Id" = @venueId AND "OrganizerId" = @actorId AND "OrganizationId" = @organizationId;
INSERT INTO public.events ("Id","OrganizationId","OrganizerId","Title","Mode","VenueId","Currency","StartAt","EndAt","Status","CreatedAt","UpdatedAt")
VALUES (@id,@organizationId,@actorId,@title,@mode,@venueId,@currency,@startAt,@endAt,'Draft',now(),now());
INSERT INTO public.event_category_assignments ("EventId","CategoryId")
VALUES (@id,@categoryId);
~~~

Transaction/rollback: EF SaveChanges lưu event và category graph trong transaction của lần save; Media call chạy sau commit Catalog nên failure ở đó không rollback event. Không ghi outbox.
