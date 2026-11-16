# Catalog — Events

## Chức năng

1. Đọc danh sách/chi tiết event cho admin, public và organizer (`production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:41-56,58-123,142-185`).
2. Tạo và sửa thông tin event (`production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:223-282`).
3. Submit, review và cancel event theo lifecycle (`production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:283-342`).
4. Đọc show thuộc event để phục vụ admission (`production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:188-222`).

Event là phần mô tả chính của chương trình; show là một suất diễn cụ thể và được quản lý ở báo cáo [Shows, Ticket Types, Venues](sales-venues.md). Public endpoints chỉ đưa ra event ở trạng thái Published hoặc Completed, còn organizer đọc/sửa event trong scope tổ chức được cấp. Lifecycle chính là organizer tạo/cập nhật → submit để review → admin approve/reject hoặc organizer cancel; API trả event DTO sau khi command hoàn tất (`production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:58-123,142-185,223-342`).

## Endpoints

Base route `api/catalog`; handler mapping tại `production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:22-24`.

| Method / path | Handler; request → response | Quyền/lỗi và mutation |
|---|---|---|
| GET `/api/catalog/events/admin` | `GetAdminEvents`; danh sách admin `EventDto` (`production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:41-47`). | `RequirePermission(catalog.events.read.admin)`; query service. |
| GET `/api/catalog/events/admin/{id}` | `GetAdminEvent`; chi tiết admin (`production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:49-56`). | Cùng quyền; not-found/error do query layer. |
| GET `/api/catalog/events` | `GetPublicEvents`; tùy chọn tìm kiếm `q`, lọc category/categorySlug(s), khoảng thời gian `from/to`, `featured`, `uncategorized`, `sort`, `page/pageSize`; trả trang `PublicEventDto` gồm nội dung public và paging metadata (`production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:58-96`). | Anonymous. Query chỉ trả Published/Completed; lọc, count và paging thực hiện server-side, nên page là trên tập kết quả đã lọc. |
| GET `/api/catalog/events/{id}` | `GetPublicEvent`; path event ID, không body; trả public detail DTO của event (`production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:111-123`). | Anonymous; query layer áp dụng cùng public visibility, event không public được trả not-found theo projection/query. |
| GET `/api/catalog/events/mine` | `GetMyEvents`; danh sách event organizer (`production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:142`). | Permission annotation theo action; actor/org scope từ current user/header; read-only. |
| GET `/api/catalog/events/mine/{id}` | `GetMyEvent`; organizer detail (`production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:172`). | Permission/org scope; not-found/forbidden từ query. |
| GET `/api/catalog/events/{id}/admission-shows` | `GetAdmissionShows`; shows cho admission (`production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:188`). | Permission/ownership kiểm tra ở handler/query. |
| POST `/api/catalog/events` | `CreateEvent`; body `CreateEventRequest` → event DTO mới. Body bao gồm tiêu đề/mô tả, category slug(s), mode, venue/banner media, thời gian, currency, cách tổ chức/giao vé/hoàn tiền/hỗ trợ, SEO, thông tin organizer/ngân hàng và `ClientId` (`production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:223-245`; DTO `production/backend/src/Modules/Ticketing.Catalog/Api/DTOs/CatalogRequests.cs:5-40`). | Permission `catalog.events.create`; handler validate nội dung và actor/org scope, INSERT event cùng category assignments/details; domain/middleware trả lỗi validation hoặc permission. |
| PUT `/api/catalog/events/{id}` | `UpdateEvent`; path event ID + `UpdateEventRequest`; response là event DTO sau cập nhật. Các trường chỉnh sửa gồm title/description, categories, mode/venue/media, delivery/refund/support/SEO/bank/organizer, start/end và currency (`production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:253`; DTO `production/backend/src/Modules/Ticketing.Catalog/Api/DTOs/CatalogRequests.cs:42-74`). | Permission `catalog.events.update`; handler kiểm tra organizer sở hữu/scope và điều kiện trạng thái; UPDATE event fields, category links và media references. Validation, not-found, forbidden hoặc conflict được map từ command/middleware. |
| POST `/api/catalog/events/{id}/submit` | `SubmitEvent`; body `{AutoApprove}` chọn nhánh submit thông thường hoặc auto-approve nếu chính sách cho phép; trả event/state kết quả (`production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:283`; DTO `production/backend/src/Modules/Ticketing.Catalog/Api/DTOs/CatalogRequests.cs:76-82`). | Organizer permission; yêu cầu event ở state có thể submit và đủ thông tin. Domain/service từ chối state không hợp lệ hoặc thiếu dữ liệu; ghi trạng thái review/approval. |
| POST `/api/catalog/events/{id}/review` | `ReviewEvent`; body `{Approve,Reason,ExpectedUpdatedAt}`: quyết định duyệt/từ chối, ghi lý do và kiểm tra timestamp để phát hiện review trên bản cũ; trả event/state mới (`production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:301`; DTO `production/backend/src/Modules/Ticketing.Catalog/Api/DTOs/CatalogRequests.cs:176`). | Quyền review; stale expected timestamp trả conflict, event sai state/thiếu lý do trả validation/conflict từ service. UPDATE lifecycle fields và reviewer/audit metadata. |
| POST `/api/catalog/events/{id}/cancel` | `CancelEvent`; body `{Reason}` để lưu lý do hủy; trả kết quả event sau chuyển trạng thái (`production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:320`; DTO `production/backend/src/Modules/Ticketing.Catalog/Api/DTOs/CatalogRequests.cs:84-86`). | Quyền organizer/admin theo handler; chỉ state cho phép mới hủy. Ghi CancelReason/status và có thể phát lệnh downstream cancellation/outbox theo command handler. |

Request DTO contracts được diễn giải ở trên: create/update cập nhật mô tả public, phân loại, hình thức tổ chức, venue/media, lịch sự kiện, currency và các thông tin vận hành như giao vé/hoàn tiền/hỗ trợ/SEO/ngân hàng; create bổ sung ClientId để idempotency/nguồn client. Submit/review/cancel nhận riêng quyết định và lý do, không gửi toàn bộ event lại (`production/backend/src/Modules/Ticketing.Catalog/Api/DTOs/CatalogRequests.cs:5-86,176`). Controller gọi command handlers cho create/update/lifecycle, rồi trả DTO hoặc API problem (`production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:223-342`).

## Luồng và schema

Public/admin reads gọi PublicEventQueries / OrganizerEventQueries; lifecycle writes đi controller → command handler → catalog repository → CatalogDbContext (production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:41-96,111-123,223-320; CatalogDbContext.cs:12-18).

| Bảng | Cột và kiểu dữ liệu | Khóa, quan hệ, constraint/index |
|---|---|---|
| **events** | Id, OrganizationId UUID NOT NULL; OrganizerId UUID; VenueId, BannerMediaId, BannerMobileMediaId, OrganizerLogoMediaId UUID?; Title varchar(300) NOT NULL; Description varchar(4000)?, Category varchar(100)?; Mode, Status varchar(32); OrganizerName varchar(300)?, OrganizerInfo varchar(1000)?, DeliveryMode/RefundPolicy varchar(32)?; SupportContactName varchar(300)?, SupportContactPhone varchar(50)?, SeoKeywords varchar(500)?; BankName varchar(200)?, BankAccountNumber varchar(100)?, BankAccountHolder/BankBranch varchar(300)?; Currency varchar(10) NOT NULL default USD; IsFeatured bool default false; CancelReason varchar(1000)?; StartAt/EndAt, CreatedAt/UpdatedAt timestamps; ApprovedAt timestamp? | PK Id; index theo organizer, organization, status+start, status+featured+start. Venue/media/org IDs là liên kết cross-module trừ FK nào được mapping khai báo (CatalogDbContext.cs:29-59). |
| **event_categories** | Id UUID; Slug varchar(100) NOT NULL; Name varchar(200) NOT NULL; IsActive bool; SortOrder integer; CreatedAt/UpdatedAt timestamp | PK Id; unique Slug; index (IsActive,SortOrder) (CatalogDbContext.cs:67-76). |
| **event_category_assignments** | EventId, CategoryId UUID | PK composite (EventId,CategoryId); FK EventId→events, CategoryId→event_categories (CatalogDbContext.cs:78-86). |

Các request create/update ghi thông tin event; links categories được lưu ở bảng nối. Show, ticket type và venue là schema Catalog nhưng thuộc báo cáo [Shows, ticket types and venues](sales-venues.md); schema ghế/map thuộc Map Definition. Snapshot đầy đủ cột/nullable/index có ở CatalogDbContext và model snapshot.

### Sơ đồ quan hệ bảng

```mermaid
erDiagram
    EVENTS ||--o{ EVENT_CATEGORY_ASSIGNMENTS : event_id
    EVENT_CATEGORIES ||--o{ EVENT_CATEGORY_ASSIGNMENTS : category_id
    EVENTS {
        uuid id PK
        uuid organization_id
        string title
        string status
        string currency
        timestamptz start_at
        timestamptz end_at
    }
    EVENT_CATEGORIES {
        uuid id PK
        string slug UK
        string name
        bool is_active
    }
    EVENT_CATEGORY_ASSIGNMENTS {
        uuid event_id PK
        uuid category_id PK
    }
```

Hai quan hệ thể hiện FK vật lý từ bảng nối tới event/category. Các ID venue, organization, organizer, media là tham chiếu ngoài bảng event theo mapping; schema show/ticket type được vẽ trong báo cáo [Shows, Ticket Types, Venues](sales-venues.md). Bảng schema phía trên liệt kê đầy đủ các cột event/category.

### Diễn biến schema qua migrations

Các migration nằm trong production/backend/src/Modules/Ticketing.Catalog/Infrastructure/Persistence/Migrations/.

| Mốc | Thay đổi cấu trúc |
|---|---|
| Khởi tạo | **Trước:** chưa có bảng Catalog. **Sau:** tạo events, venues, shows, ticket_types; show có FK tới event, ticket type FK tới show và các index tra cứu (20260821173129_InitialCatalogSchema.cs:14-137). |
| Thông tin organizer/wizard | **Trước:** event/ticket type chỉ có trường mô tả cơ bản. **Sau:** thêm thông tin organizer; media banner mobile; delivery/refund/support/bank/SEO; ticket type description và media (20260822124800_AddOrganizerFields.cs:14-36; 20260823130000_AddWizardDetailFields.cs:15-102). |
| Ràng buộc tổ chức | **Trước:** venue thiếu organizer/org scope và event chưa bắt buộc organization. **Sau:** backfill Venue.OrganizerId từ event; thêm OrganizationId vào events/venues, backfill rồi chuyển NOT NULL và thêm index/FK scope (20260910090000_AddVenueOrganizerScope.cs:17-24; 20260920030000_AddOrganizationScope.cs:15-56). |
| Phân loại và nổi bật | **Trước:** event lưu category dạng trường mô tả, chưa có danh mục/liên kết nhiều-nhiều và cờ featured. **Sau:** tạo event_categories/event_category_assignments; thêm IsFeatured và index listing public (20260920015106_AddEventCategories.cs:14-62; 20260920022517_AddEventFeatured.cs:13-23). |
| Currency và revision | **Trước:** events chưa lưu currency; ticket type chưa có revision. **Sau:** thêm Currency trên events, đặt default cho event mới là USD; thêm Revision trên ticket_types để phát hiện cập nhật cũ (20260925130000_AddEventCurrency.cs:32-41; 20261024100000_DefaultNewEventsToUsd.cs:15-23; 20260925125209_AddTicketRevision.cs:13-21). |

### Thay đổi dữ liệu từ API

| Luồng | Bảng/cột ghi | Nguồn giá trị và điều kiện |
|---|---|---|
| Create event | INSERT events; category links được tạo nếu command có categories | Request DTO sau validation; scope Organizer/Organization được lấy từ actor/context, status/timestamps do handler/domain đặt (EventsController.cs:223-252; CatalogRequests.cs:5-86). |
| Update event | UPDATE các trường nội dung, venue/media/currency và thông tin vận hành | Chỉ event người gọi có quyền; handler kiểm tra state/version và gán request values (EventsController.cs:254-275). |
| Submit/review/cancel | UPDATE Status, SubmittedAt/ReviewedAt, CancelReason và lifecycle fields | Decision/reason từ request; actor và thời gian từ server; các transition hợp lệ do handler kiểm tra (EventsController.cs:277-342). |
| Read endpoints | SELECT/projection | Public/admin/organizer query; không ghi DB (EventsController.cs:41-123). |

Transaction được quyết định trong command handler/repository; controller không chứng minh toàn bộ rollback boundary. Cancel có thể phát outbox/downstream command chỉ ở handler tương ứng; việc provider thực thi thành công không được xác minh từ controller.

## Chưa rõ

Public/admin/organizer list/detail response DTOs là projections; fields không được liệt kê riêng trong controller phải đọc `PublicEventDto`/`EventDto` definitions, nên báo cáo không tự suy ra mọi response property. Lỗi domain chi tiết được ánh xạ bởi command handlers/global middleware; các điều kiện known (scope, lifecycle, stale timestamp) đã nêu ở endpoint. Schema liệt kê cột liên quan và constraints cấu hình trong EF, không khẳng định migration đã được apply ngoài môi trường code (`production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:41-342`).


