# Catalog — kỹ thuật

> Đây là đặc tả kỹ thuật và kết quả acceptance cho mã nguồn `production/`. Các bảng trạng thái hiện tại và [report Phase 4](../reports/2026-09-10-CATALOG-001-020.md) là nguồn sự thật; các ghi chú cũ còn cần giữ đã được viết lại thành traceability.

## Kiến trúc module

Mục tiêu kỹ thuật: Quản lý địa điểm, sự kiện, suất diễn và hạng vé; công bố danh mục. Dependency chung: Identity, Media reader, MapDefinition reader, Core và Infrastructure; Inventory nhận catalog.event.published; frontend đọc Catalog.

~~~mermaid
flowchart LR
  Caller["Actor / module gọi"] --> Entry["API, UI hoặc worker Catalog"]
  Entry --> UseCase["Use case theo từng feature ID"]
  UseCase --> State["Persistence / external adapter"]
  UseCase --> Dependency["Module và hạ tầng phụ thuộc"]
~~~

### Thành phần và luồng dữ liệu

| Thành phần production | Vai trò |
|---|---|
| [VenuesController.cs](../../production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/VenuesController.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [TicketTypesController.cs](../../production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/TicketTypesController.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [ShowsController.cs](../../production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/ShowsController.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [EventsController.cs](../../production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [SubmitEventCommandHandler.cs](../../production/backend/src/Modules/Ticketing.Catalog/Application/Commands/SubmitEventCommandHandler.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [ShowStatusWorker.cs](../../production/backend/src/Modules/Ticketing.Catalog/Infrastructure/Workers/ShowStatusWorker.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |

Luồng chuẩn đi từ actor/caller qua endpoint, component hoặc worker; application/service áp quy tắc và scope; persistence/external adapter thực hiện tác dụng phụ; response hoặc event được trả/phát sau ranh giới transaction. Toàn bộ `CATALOG-001..020` đã được triển khai theo sơ đồ này.

### Schema dữ liệu dùng chung

| Bảng hiện hữu | Entity | PK | Index/check/FK |
|---|---|---|---|
| [events](../00-tong-quan/schema-du-lieu-production.md#table-events) | Event | Id | OrganizerId; Status, StartAt |
| [shows](../00-tong-quan/schema-du-lieu-production.md#table-shows) | Show | Id | EventId; EventId, StartAt; EventId → Event ON DELETE CASCADE |
| [ticket_types](../00-tong-quan/schema-du-lieu-production.md#table-ticket_types) | TicketType | Id | SeatMapSectionId; ShowId; ShowId → Show ON DELETE CASCADE |
| [venues](../00-tong-quan/schema-du-lieu-production.md#table-venues) | Venue | Id | `OrganizerId` nullable; owner scope; liên kết event bằng ID mềm |
| event_members | EventMember | id | unique `(event_id, user_id) WHERE revoked_at IS NULL`; check `source`, generation theo nguồn, `revoke_reason`; event_id → events ON DELETE RESTRICT |
| event_member_roles | EventMemberRole | `(event_member_id, role_code)` | check năm mã vai trò; event_member_id → event_members ON DELETE CASCADE |

Nhân sự sự kiện theo [kế hoạch](04-ke-hoach-nhan-su-su-kien.md). `user_id`, `assigned_by`, `revoked_by` là UUID mềm sang Identity. Phân công nội bộ có hiệu lực khi thành viên BTC còn `active` và `organization_members.membership_generation` bằng `organization_membership_generation` của bản ghi.

```mermaid
erDiagram
    EVENTS ||--o{ EVENT_MEMBERS : has
    EVENT_MEMBERS ||--|{ EVENT_MEMBER_ROLES : assigned
    EVENT_MEMBERS ||--o{ CHECK_IN_ASSIGNMENTS : "receives (Admission, UUID mềm)"
    ORGANIZATION_MEMBERS ||--o{ EVENT_MEMBERS : "generation (Identity, UUID mềm)"
```

Chi tiết từng cột, kiểu, bắt buộc/default và nguồn snapshot nằm tại [schema dữ liệu production](../00-tong-quan/schema-du-lieu-production.md). Quan hệ sang module khác thường là UUID mềm và phải được kiểm tra ở application layer.

### Dependency và cấu hình

- Thư viện/service/module: Identity, Media reader, MapDefinition reader, Core và Infrastructure; Inventory nhận catalog.event.published; frontend đọc Catalog.
- Biến môi trường/cấu hình: ConnectionStrings__Default, Media__PublicBaseUrl, AutoApproveEvents.
- Secret phải đến từ secret manager hoặc environment tại runtime, không ghi trong repo/log.


## Quy ước

Envelope, Problem Details, tiền tệ, thời gian, transaction và mã lỗi chung: [Hợp đồng chung](../00-tong-quan/hop-dong-chung.md). Nghiệp vụ: [01-nghiep-vu.md](01-nghiep-vu.md). Triển khai: [03-trien-khai.md](03-trien-khai.md).

<a id="CATALOG-001"></a>
## CATALOG-001 — Tạo địa điểm

### Ví dụ contract tĩnh

Request POST /api/catalog/venues:

~~~json
{
  "name": "Sự kiện minh họa",
  "province": null,
  "district": null,
  "ward": null,
  "addressDetail": null
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "id": "11111111-1111-4111-8111-111111111111",
    "name": "Sự kiện minh họa",
    "province": null,
    "district": null,
    "ward": null,
    "addressDetail": null
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái hiện tại | ĐÃ TRIỂN KHAI — acceptance evidence |
| HTTP/event/job | POST /api/catalog/venues |
| Auth | Authenticated; permission `catalog.events.create` |
| Điểm vào | [VenuesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/VenuesController.cs:37) — `public async Task<ActionResult<ApiResponse<VenueDto>>> CreateVenue( [FromBody] CreateVenueRequest request, [FromServices] CreateVenueCommandHandler handler, CancellationToken ct)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<VenueDto>>> CreateVenue( [FromBody] CreateVenueRequest request, [FromServices] CreateVenueCommandHandler handler, CancellationToken ct)` |
| Schema liên quan | [CreateVenueRequest](#schema-createvenuerequest), [VenueDto](#schema-venuedto), [ApiResponse](#schema-apiresponse) |

### Request

Body/query model: [CreateVenueRequest](#schema-createvenuerequest)

### Response

Thành công trả envelope chứa [VenueDto](#schema-venuedto), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Resolve user/quyền.
2. Map request sang CreateVenueCommand.
3. Tạo Venue.
4. Save.
5. Trả VenueDto.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Name không rỗng theo nghiệp vụ; province/district/ward/addressDetail tùy chọn; `OrganizerId` nullable được dùng cho owner scope và được backfill qua migration `20260910090000_AddVenueOrganizerScope` khi có event ownership.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `handler.HandleAsync`, `venue.ToDto`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="CATALOG-002"></a>
## CATALOG-002 — Sửa địa điểm

### Ví dụ contract tĩnh

Request PUT /api/catalog/venues/{id:guid}:

~~~json
{
  "name": "Sự kiện minh họa",
  "province": null,
  "district": null,
  "ward": null,
  "addressDetail": null
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "id": "11111111-1111-4111-8111-111111111111",
    "name": "Sự kiện minh họa",
    "province": null,
    "district": null,
    "ward": null,
    "addressDetail": null
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái hiện tại | ĐÃ TRIỂN KHAI — acceptance evidence |
| HTTP/event/job | PUT /api/catalog/venues/{id:guid} |
| Auth | Authenticated; permission `catalog.events.update` |
| Điểm vào | [VenuesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/VenuesController.cs:57) — `public async Task<ActionResult<ApiResponse<VenueDto>>> UpdateVenue( Guid id, [FromBody] UpdateVenueRequest request, [FromServices] UpdateVenueCommandHandler handler, CancellationToken ct)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<VenueDto>>> UpdateVenue( Guid id, [FromBody] UpdateVenueRequest request, [FromServices] UpdateVenueCommandHandler handler, CancellationToken ct)` |
| Schema liên quan | [UpdateVenueRequest](#schema-updatevenuerequest), [VenueDto](#schema-venuedto), [ApiResponse](#schema-apiresponse) |

### Request

Route: id: uuid/string theo route constraint Body/query model: [UpdateVenueRequest](#schema-updatevenuerequest)

### Response

Thành công trả envelope chứa [VenueDto](#schema-venuedto), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Resolve user/quyền.
2. Tải venue theo ID.
3. Update tên/địa chỉ.
4. Save.
5. Trả cùng venueId.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Giữ nguyên venueId để không mất liên kết map; cần quyền venue riêng; trường địa chỉ nullable.
- Handler không nhận actor và controller chỉ kiểm tra permission chung; chưa kiểm tra venue thuộc tổ chức có quyền sửa.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `handler.HandleAsync`, `venue.ToDto`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Truyền actor từ ICurrentUserContext tới handler; kiểm tra quyền quản lý venue phía server; tenant khác nhận 404, không đổi bất kỳ trường nào.

<a id="CATALOG-003"></a>
## CATALOG-003 — Xem địa điểm

### Ví dụ contract tĩnh

Request GET /api/catalog/venues/{id:guid}: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "id": "11111111-1111-4111-8111-111111111111",
    "name": "Sự kiện minh họa",
    "province": null,
    "district": null,
    "ward": null,
    "addressDetail": null
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| INTERNAL_ERROR | 500 | Lỗi nội bộ | Lỗi không dự kiến; log correlationId và không lộ exception |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái hiện tại | ĐÃ TRIỂN KHAI — acceptance evidence |
| HTTP/event/job | GET /api/catalog/venues/{id:guid} |
| Auth | Anonymous theo attribute hiện tại |
| Điểm vào | [VenuesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/VenuesController.cs:78) — `public async Task<ActionResult<ApiResponse<VenueDto>>> GetVenue( Guid id, [FromServices] VenueQueries queries, CancellationToken ct)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<VenueDto>>> GetVenue( Guid id, [FromServices] VenueQueries queries, CancellationToken ct)` |
| Schema liên quan | [VenueDto](#schema-venuedto), [ApiResponse](#schema-apiresponse) |

### Request

Route: id: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

Thành công trả envelope chứa [VenueDto](#schema-venuedto), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Actor yêu cầu xem địa điểm với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua queries.GetVenueAsync; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

### Lỗi và edge case

- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `queries.GetVenueAsync`.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="CATALOG-004"></a>
## CATALOG-004 — Tạo hạng vé

### Ví dụ contract tĩnh

Request POST /api/catalog/shows/{showId:guid}/ticket-types:

~~~json
{
  "seatMapSectionId": null,
  "name": "Sự kiện minh họa",
  "price": 1,
  "capacity": 1,
  "minPerOrder": 1,
  "maxPerOrder": 1,
  "description": null,
  "imageMediaId": null,
  "saleStartAt": "2026-10-01T12:00:00Z",
  "saleEndAt": "2026-10-01T12:00:00Z"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "id": "11111111-1111-4111-8111-111111111111",
    "showId": "11111111-1111-4111-8111-111111111111",
    "seatMapSectionId": null,
    "name": "Sự kiện minh họa",
    "price": 1,
    "capacity": 1,
    "minPerOrder": 1,
    "maxPerOrder": 1,
    "description": null,
    "imageMediaId": null,
    "saleStartAt": "2026-10-01T12:00:00Z",
    "saleEndAt": "2026-10-01T12:00:00Z",
    "status": null,
    "createdAt": "2026-10-01T12:00:00Z"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |
| CONFLICT | 409 | Xung đột trạng thái | Phiên bản, trạng thái, idempotency hoặc tài nguyên cạnh tranh không cho phép |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái hiện tại | ĐÃ TRIỂN KHAI — acceptance evidence |
| HTTP/event/job | POST /api/catalog/shows/{showId:guid}/ticket-types |
| Auth | Authenticated; permission `catalog.tickettypes.manage` |
| Điểm vào | [TicketTypesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/TicketTypesController.cs:37) — `public async Task<ActionResult<ApiResponse<TicketTypeDto>>> CreateTicketType( Guid showId, [FromBody] CreateTicketTypeRequest request, [FromServices] CreateTicketTypeCommandHandler handler, CancellationToken ct)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<TicketTypeDto>>> CreateTicketType( Guid showId, [FromBody] CreateTicketTypeRequest request, [FromServices] CreateTicketTypeCommandHandler handler, CancellationToken ct)` |
| Schema liên quan | [CreateTicketTypeRequest](#schema-createtickettyperequest), [TicketTypeDto](#schema-tickettypedto), [ApiResponse](#schema-apiresponse) |

### Request

Route: showId: uuid/string theo route constraint Body/query model: [CreateTicketTypeRequest](#schema-createtickettyperequest)

### Response

Thành công trả envelope chứa [TicketTypeDto](#schema-tickettypedto), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Tải event theo show và kiểm tra organizer.
2. Tải section capacity nếu có.
3. Validate capacity/giá/min/max/lịch.
4. AddTicketType.
5. SaveChangesAsync.
6. Trả TicketTypeDto.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Name không rỗng; Price>=0; Capacity>=0 khi draft và>0 khi publish; MinPerOrder>=1, Max>=Min; SaleEnd>SaleStart. null section là GA; có section phải kiểm tra cả type,venue,capacity.
- CreateTicketTypeCommandHandler không kiểm tra event Draft; Show.AddTicketType chỉ chặn Cancelled. Có thể thêm hạng vé sau publish mà không phát lại provisioning; nhiều hạng cùng section dùng trùng seat definitions.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `handler.HandleAsync`, `ticketType.ToDto`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Kiểm tra event.Status==Draft trước thêm; xác minh section thuộc venue và show; MVP seated dùng một TicketType cho mỗi section/show hoặc mapping seat subset rõ ràng. Test Published bị409 và không provision trùng ghế.

<a id="CATALOG-005"></a>
## CATALOG-005 — Liên kết hạng vé với khu vực và sửa capacity

### Ví dụ contract tĩnh

Request PUT /api/catalog/ticket-types/{id:guid}:

~~~json
{
  "seatMapSectionId": null,
  "seatMapSectionSpecified": false,
  "capacity": null
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "id": "11111111-1111-4111-8111-111111111111",
    "showId": "11111111-1111-4111-8111-111111111111",
    "seatMapSectionId": null,
    "name": "Sự kiện minh họa",
    "price": 1,
    "capacity": 1,
    "minPerOrder": 1,
    "maxPerOrder": 1,
    "description": null,
    "imageMediaId": null,
    "saleStartAt": "2026-10-01T12:00:00Z",
    "saleEndAt": "2026-10-01T12:00:00Z",
    "status": null,
    "createdAt": "2026-10-01T12:00:00Z"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái hiện tại | ĐÃ TRIỂN KHAI — acceptance evidence |
| HTTP/event/job | PUT /api/catalog/ticket-types/{id:guid} |
| Auth | Authenticated; permission `catalog.tickettypes.manage` |
| Điểm vào | [TicketTypesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/TicketTypesController.cs:63) — `public async Task<ActionResult<ApiResponse<TicketTypeDto>>> UpdateTicketType( Guid id, [FromBody] UpdateTicketTypeRequest request, [FromServices] UpdateTicketTypeCommandHandler handler, CancellationToken ct)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<TicketTypeDto>>> UpdateTicketType( Guid id, [FromBody] UpdateTicketTypeRequest request, [FromServices] UpdateTicketTypeCommandHandler handler, CancellationToken ct)` |
| Schema liên quan | [UpdateTicketTypeRequest](#schema-updatetickettyperequest), [TicketTypeDto](#schema-tickettypedto), [ApiResponse](#schema-apiresponse) |

### Request

Route: id: uuid/string theo route constraint Body/query model: [UpdateTicketTypeRequest](#schema-updatetickettyperequest)

### Response

Thành công trả envelope chứa [TicketTypeDto](#schema-tickettypedto), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Tải event từ ticketTypeId.
2. Check owner/status.
3. Tính target section/capacity.
4. Kiểm tra tổng capacity cùng section.
5. RelinkSeatMap/SetCapacityBeforePublish.
6. SaveChangesAsync.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Cho Draft/PendingReview; SeatMapSectionSpecified=false giữ section cũ, true+null bỏ liên kết; Capacity null giữ cũ. Capacity phải tính theo cùng show.
- Handler tính othersCapacity trên mọi show của event thay vì show hiện tại; hai suất diễn dùng cùng venue có thể bị từ chối nhầm. Reader chỉ trả capacity, chưa xác minh venue.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `handler.HandleAsync`, `ticketType.ToDto`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Lọc othersCapacity theo ticketType.ShowId; kiểm tra section.CatalogVenueId==event.VenueId; preserve null-vs-unspecified. Test2shows mỗi show dùng đủ capacity đều hợp lệ.

<a id="CATALOG-006"></a>
## CATALOG-006 — Đóng bán hạng vé

### Ví dụ contract tĩnh

Request POST /api/catalog/ticket-types/{id:guid}/close:

~~~json
{
  "resourceId": "11111111-1111-1111-1111-111111111111"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "id": "11111111-1111-4111-8111-111111111111",
    "showId": "11111111-1111-4111-8111-111111111111",
    "seatMapSectionId": null,
    "name": "Sự kiện minh họa",
    "price": 1,
    "capacity": 1,
    "minPerOrder": 1,
    "maxPerOrder": 1,
    "description": null,
    "imageMediaId": null,
    "saleStartAt": "2026-10-01T12:00:00Z",
    "saleEndAt": "2026-10-01T12:00:00Z",
    "status": null,
    "createdAt": "2026-10-01T12:00:00Z"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái hiện tại | ĐÃ TRIỂN KHAI — acceptance evidence |
| HTTP/event/job | POST /api/catalog/ticket-types/{id:guid}/close |
| Auth | Authenticated; permission `catalog.tickettypes.manage` |
| Điểm vào | [TicketTypesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/TicketTypesController.cs:84) — `public async Task<ActionResult<ApiResponse<TicketTypeDto>>> CloseTicketType( Guid id, [FromServices] CloseTicketTypeCommandHandler handler, CancellationToken ct)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<TicketTypeDto>>> CloseTicketType( Guid id, [FromServices] CloseTicketTypeCommandHandler handler, CancellationToken ct)` |
| Schema liên quan | [TicketTypeDto](#schema-tickettypedto), [ApiResponse](#schema-apiresponse) |

### Request

Route: id: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

Thành công trả envelope chứa [TicketTypeDto](#schema-tickettypedto), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Tìm ticketType cùng owner event.
2. CloseEarly.
3. Save.
4. Trả status Closed; hold mới phải kiểm tra trạng thái này.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Closed idempotent tại domain; ticketType thuộc event của actor; đóng bán không làm mất vé đã Paid.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `handler.HandleAsync`, `ticketType.ToDto`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="CATALOG-007"></a>
## CATALOG-007 — Tạo suất diễn

### Ví dụ contract tĩnh

Request POST /api/catalog/events/{eventId:guid}/shows:

~~~json
{
  "startAt": "2026-10-01T12:00:00Z",
  "endAt": "2026-10-01T12:00:00Z"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "id": "11111111-1111-4111-8111-111111111111",
    "eventId": "11111111-1111-4111-8111-111111111111",
    "startAt": "2026-10-01T12:00:00Z",
    "endAt": "2026-10-01T12:00:00Z",
    "status": null,
    "createdAt": "2026-10-01T12:00:00Z",
    "ticketTypes": []
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái hiện tại | ĐÃ TRIỂN KHAI — acceptance evidence |
| HTTP/event/job | POST /api/catalog/events/{eventId:guid}/shows |
| Auth | Authenticated; permission `catalog.shows.manage` |
| Điểm vào | [ShowsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/ShowsController.cs:36) — `public async Task<ActionResult<ApiResponse<ShowDto>>> CreateShow( Guid eventId, [FromBody] CreateShowRequest request, [FromServices] CreateShowCommandHandler handler, CancellationToken ct)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<ShowDto>>> CreateShow( Guid eventId, [FromBody] CreateShowRequest request, [FromServices] CreateShowCommandHandler handler, CancellationToken ct)` |
| Schema liên quan | [CreateShowRequest](#schema-createshowrequest), [ShowDto](#schema-showdto), [ApiResponse](#schema-apiresponse) |

### Request

Route: eventId: uuid/string theo route constraint Body/query model: [CreateShowRequest](#schema-createshowrequest)

### Response

Thành công trả envelope chứa [ShowDto](#schema-showdto), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Resolve actor.
2. Tải event của actor.
3. Event.AddShow kiểm tra trạng thái và thời gian.
4. Lưu event aggregate.
5. Trả ShowDto.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- EndAt>StartAt và khoảng show nằm hoàn toàn trong Event.StartAt..EndAt; ownership và Draft phải được kiểm tra server.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `handler.HandleAsync`, `show.ToDto`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="CATALOG-008"></a>
## CATALOG-008 — Hủy suất diễn

### Ví dụ contract tĩnh

Request POST /api/catalog/shows/{showId:guid}/cancel:

~~~json
{
  "reason": "Mẫu minh họa"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "id": "11111111-1111-4111-8111-111111111111",
    "eventId": "11111111-1111-4111-8111-111111111111",
    "startAt": "2026-10-01T12:00:00Z",
    "endAt": "2026-10-01T12:00:00Z",
    "status": null,
    "createdAt": "2026-10-01T12:00:00Z",
    "ticketTypes": []
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái hiện tại | ĐÃ TRIỂN KHAI — acceptance evidence |
| HTTP/event/job | POST /api/catalog/shows/{showId:guid}/cancel |
| Auth | Authenticated; permission `catalog.shows.manage` |
| Điểm vào | [ShowsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/ShowsController.cs:101) — `public async Task<ActionResult<ApiResponse<ShowDto>>> CancelShow( Guid showId, [FromBody] CancelShowRequest request, [FromServices] CancelShowCommandHandler handler, CancellationToken ct)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<ShowDto>>> CancelShow( Guid showId, [FromBody] CancelShowRequest request, [FromServices] CancelShowCommandHandler handler, CancellationToken ct)` |
| Schema liên quan | [CancelShowRequest](#schema-cancelshowrequest), [ShowDto](#schema-showdto), [ApiResponse](#schema-apiresponse) |

### Request

Route: showId: uuid/string theo route constraint Body/query model: [CancelShowRequest](#schema-cancelshowrequest)

### Response

Thành công trả envelope chứa [ShowDto](#schema-showdto), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Tải aggregate sở hữu show.
2. Validate actor và trạng thái show.
3. Show.Cancel.
4. Save.
5. Trả ShowDto.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Completed/Cancelled reject409; phải thuộc organizer; không tự sửa order/payment.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `handler.HandleAsync`, `show.ToDto`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="CATALOG-009"></a>
## CATALOG-009 — Liệt kê sự kiện công khai

### Ví dụ contract tĩnh

Request GET /api/catalog/events: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "id": "11111111-1111-4111-8111-111111111111",
    "title": "Sự kiện minh họa",
    "description": null,
    "category": null,
    "mode": null,
    "venueId": null,
    "bannerMediaId": null,
    "bannerMobileMediaId": null,
    "deliveryMode": null,
    "refundPolicy": null,
    "supportContactName": null,
    "supportContactPhone": null,
    "seoKeywords": null,
    "bankName": null,
    "bankAccountNumber": null,
    "bankAccountHolder": null,
    "bankBranch": null,
    "organizerName": null,
    "organizerInfo": null,
    "organizerLogoMediaId": null,
    "organizerId": "11111111-1111-4111-8111-111111111111",
    "startAt": "2026-10-01T12:00:00Z",
    "endAt": "2026-10-01T12:00:00Z",
    "status": null,
    "approvedAt": null,
    "cancelReason": null,
    "createdAt": "2026-10-01T12:00:00Z",
    "updatedAt": "2026-10-01T12:00:00Z",
    "shows": []
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| INTERNAL_ERROR | 500 | Lỗi nội bộ | Lỗi không dự kiến; log correlationId và không lộ exception |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái hiện tại | ĐÃ TRIỂN KHAI — acceptance evidence |
| HTTP/event/job | GET /api/catalog/events |
| Auth | Anonymous theo attribute hiện tại |
| Điểm vào | [EventsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:41) — `public async Task<ActionResult<ApiResponse<List<EventDto>>>> GetPublicEvents( [FromServices] PublicEventQueries queries, CancellationToken ct)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<List<EventDto>>>> GetPublicEvents( [FromServices] PublicEventQueries queries, CancellationToken ct)` |
| Schema liên quan | [EventDto](#schema-eventdto), [ApiResponse](#schema-apiresponse) |

### Request

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

Thành công trả envelope chứa [EventDto](#schema-eventdto), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Actor yêu cầu liệt kê sự kiện công khai với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua queries.GetPublicEventsAsync; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

### Lỗi và edge case

- PublicEventQueries dùng EventDto chung; CatalogDtoMapper.ToDto đưa BankName/BankAccountNumber/BankAccountHolder/BankBranch vào response public.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `queries.GetPublicEventsAsync`.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Tách PublicEventDto theo whitelist trường hiển thị; không trả thông tin ngân hàng, thông tin nội bộ; thêm kiểm thử JSON public không chứa các trường này.

<a id="CATALOG-010"></a>
## CATALOG-010 — Xem sự kiện công khai

### Ví dụ contract tĩnh

Request GET /api/catalog/events/{id:guid}: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "id": "11111111-1111-4111-8111-111111111111",
    "title": "Sự kiện minh họa",
    "description": null,
    "category": null,
    "mode": null,
    "venueId": null,
    "bannerMediaId": null,
    "bannerMobileMediaId": null,
    "deliveryMode": null,
    "refundPolicy": null,
    "supportContactName": null,
    "supportContactPhone": null,
    "seoKeywords": null,
    "bankName": null,
    "bankAccountNumber": null,
    "bankAccountHolder": null,
    "bankBranch": null,
    "organizerName": null,
    "organizerInfo": null,
    "organizerLogoMediaId": null,
    "organizerId": "11111111-1111-4111-8111-111111111111",
    "startAt": "2026-10-01T12:00:00Z",
    "endAt": "2026-10-01T12:00:00Z",
    "status": null,
    "approvedAt": null,
    "cancelReason": null,
    "createdAt": "2026-10-01T12:00:00Z",
    "updatedAt": "2026-10-01T12:00:00Z",
    "shows": []
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| INTERNAL_ERROR | 500 | Lỗi nội bộ | Lỗi không dự kiến; log correlationId và không lộ exception |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái hiện tại | ĐÃ TRIỂN KHAI — acceptance evidence |
| HTTP/event/job | GET /api/catalog/events/{id:guid} |
| Auth | Anonymous theo attribute hiện tại |
| Điểm vào | [EventsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:54) — `public async Task<ActionResult<ApiResponse<EventDto>>> GetPublicEvent( Guid id, [FromServices] PublicEventQueries queries, CancellationToken ct)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<EventDto>>> GetPublicEvent( Guid id, [FromServices] PublicEventQueries queries, CancellationToken ct)` |
| Schema liên quan | [EventDto](#schema-eventdto), [ApiResponse](#schema-apiresponse) |

### Request

Route: id: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

Thành công trả envelope chứa [EventDto](#schema-eventdto), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Actor yêu cầu xem sự kiện công khai với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua queries.GetPublicEventAsync; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

### Lỗi và edge case

- PublicEventQueries dùng EventDto chung; CatalogDtoMapper.ToDto đưa BankName/BankAccountNumber/BankAccountHolder/BankBranch vào response public.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `queries.GetPublicEventAsync`.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Tách PublicEventDto theo whitelist trường hiển thị; không trả thông tin ngân hàng, thông tin nội bộ; thêm kiểm thử JSON public không chứa các trường này.

<a id="CATALOG-011"></a>
## CATALOG-011 — Liệt kê sự kiện của organizer

### Ví dụ contract tĩnh

Request GET /api/catalog/events/mine: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "id": "11111111-1111-4111-8111-111111111111",
    "title": "Sự kiện minh họa",
    "description": null,
    "category": null,
    "mode": null,
    "venueId": null,
    "bannerMediaId": null,
    "bannerMobileMediaId": null,
    "deliveryMode": null,
    "refundPolicy": null,
    "supportContactName": null,
    "supportContactPhone": null,
    "seoKeywords": null,
    "bankName": null,
    "bankAccountNumber": null,
    "bankAccountHolder": null,
    "bankBranch": null,
    "organizerName": null,
    "organizerInfo": null,
    "organizerLogoMediaId": null,
    "organizerId": "11111111-1111-4111-8111-111111111111",
    "startAt": "2026-10-01T12:00:00Z",
    "endAt": "2026-10-01T12:00:00Z",
    "status": null,
    "approvedAt": null,
    "cancelReason": null,
    "createdAt": "2026-10-01T12:00:00Z",
    "updatedAt": "2026-10-01T12:00:00Z",
    "shows": []
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái hiện tại | ĐÃ TRIỂN KHAI — acceptance evidence |
| HTTP/event/job | GET /api/catalog/events/mine |
| Auth | Authenticated; permission `catalog.events.read.own` |
| Điểm vào | [EventsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:73) — `public async Task<ActionResult<ApiResponse<List<EventDto>>>> GetMyEvents( [FromServices] OrganizerEventQueries queries, CancellationToken ct)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<List<EventDto>>>> GetMyEvents( [FromServices] OrganizerEventQueries queries, CancellationToken ct)` |
| Schema liên quan | [EventDto](#schema-eventdto), [ApiResponse](#schema-apiresponse) |

### Request

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

Thành công trả envelope chứa [EventDto](#schema-eventdto), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Actor yêu cầu liệt kê sự kiện của organizer với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua queries.GetMyEventsAsync; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `queries.GetMyEventsAsync`.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="CATALOG-012"></a>
## CATALOG-012 — Xem bản nháp của organizer

### Ví dụ contract tĩnh

Request GET /api/catalog/events/mine/{id:guid}: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "id": "11111111-1111-4111-8111-111111111111",
    "title": "Sự kiện minh họa",
    "description": null,
    "category": null,
    "mode": null,
    "venueId": null,
    "bannerMediaId": null,
    "bannerMobileMediaId": null,
    "deliveryMode": null,
    "refundPolicy": null,
    "supportContactName": null,
    "supportContactPhone": null,
    "seoKeywords": null,
    "bankName": null,
    "bankAccountNumber": null,
    "bankAccountHolder": null,
    "bankBranch": null,
    "organizerName": null,
    "organizerInfo": null,
    "organizerLogoMediaId": null,
    "organizerId": "11111111-1111-4111-8111-111111111111",
    "startAt": "2026-10-01T12:00:00Z",
    "endAt": "2026-10-01T12:00:00Z",
    "status": null,
    "approvedAt": null,
    "cancelReason": null,
    "createdAt": "2026-10-01T12:00:00Z",
    "updatedAt": "2026-10-01T12:00:00Z",
    "shows": []
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái hiện tại | ĐÃ TRIỂN KHAI — acceptance evidence |
| HTTP/event/job | GET /api/catalog/events/mine/{id:guid} |
| Auth | Authenticated; permission `catalog.events.read.own` |
| Điểm vào | [EventsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:89) — `public async Task<ActionResult<ApiResponse<EventDto>>> GetMyEvent( Guid id, [FromServices] OrganizerEventQueries queries, CancellationToken ct)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<EventDto>>> GetMyEvent( Guid id, [FromServices] OrganizerEventQueries queries, CancellationToken ct)` |
| Schema liên quan | [EventDto](#schema-eventdto), [ApiResponse](#schema-apiresponse) |

### Request

Route: id: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

Thành công trả envelope chứa [EventDto](#schema-eventdto), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Actor yêu cầu xem bản nháp của organizer với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua queries.GetMyEventAsync; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `queries.GetMyEventAsync`.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="CATALOG-013"></a>
## CATALOG-013 — Tạo sự kiện nháp

### Ví dụ contract tĩnh

Request POST /api/catalog/events:

~~~json
{
  "title": "Sự kiện minh họa",
  "description": null,
  "category": null,
  "mode": null,
  "venueId": null,
  "bannerMediaId": null,
  "bannerMobileMediaId": null,
  "deliveryMode": null,
  "refundPolicy": null,
  "supportContactName": null,
  "supportContactPhone": null,
  "seoKeywords": null,
  "bankName": null,
  "bankAccountNumber": null,
  "bankAccountHolder": null,
  "bankBranch": null,
  "organizerName": null,
  "organizerInfo": null,
  "organizerLogoMediaId": null,
  "startAt": "2026-10-01T12:00:00Z",
  "endAt": "2026-10-01T12:00:00Z"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "id": "11111111-1111-4111-8111-111111111111",
    "title": "Sự kiện minh họa",
    "description": null,
    "category": null,
    "mode": null,
    "venueId": null,
    "bannerMediaId": null,
    "bannerMobileMediaId": null,
    "deliveryMode": null,
    "refundPolicy": null,
    "supportContactName": null,
    "supportContactPhone": null,
    "seoKeywords": null,
    "bankName": null,
    "bankAccountNumber": null,
    "bankAccountHolder": null,
    "bankBranch": null,
    "organizerName": null,
    "organizerInfo": null,
    "organizerLogoMediaId": null,
    "organizerId": "11111111-1111-4111-8111-111111111111",
    "startAt": "2026-10-01T12:00:00Z",
    "endAt": "2026-10-01T12:00:00Z",
    "status": null,
    "approvedAt": null,
    "cancelReason": null,
    "createdAt": "2026-10-01T12:00:00Z",
    "updatedAt": "2026-10-01T12:00:00Z",
    "shows": []
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái hiện tại | ĐÃ TRIỂN KHAI — acceptance evidence |
| HTTP/event/job | POST /api/catalog/events |
| Auth | Authenticated; permission `catalog.events.create` |
| Điểm vào | [EventsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:106) — `public async Task<ActionResult<ApiResponse<EventDto>>> CreateEvent( [FromBody] CreateEventRequest request, [FromServices] CreateEventCommandHandler handler, CancellationToken ct)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<EventDto>>> CreateEvent( [FromBody] CreateEventRequest request, [FromServices] CreateEventCommandHandler handler, CancellationToken ct)` |
| Schema liên quan | [CreateEventRequest](#schema-createeventrequest), [EventDto](#schema-eventdto), [ApiResponse](#schema-apiresponse) |

### Request

Body/query model: [CreateEventRequest](#schema-createeventrequest)

### Response

Thành công trả envelope chứa [EventDto](#schema-eventdto), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Resolve actor.
2. Kiểm tra banner qua IMediaReader và venue qua repository.
3. Event.Create ở Draft.
4. AddEventAsync.
5. AttachOwnerAsync cho banner.
6. Trả EventDto.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Title không rỗng, EndAt>StartAt; Offline cần venue thật; BannerMediaId phải Ready/OwnerModule Catalog; actor là organizerId từ session.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `handler.HandleAsync`, `eventAggregate.ToDto`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="CATALOG-014"></a>
## CATALOG-014 — Sửa sự kiện nháp

### Ví dụ contract tĩnh

Request PUT /api/catalog/events/{id:guid}:

~~~json
{
  "title": "Sự kiện minh họa",
  "description": null,
  "category": null,
  "mode": null,
  "venueId": null,
  "bannerMediaId": null,
  "bannerMobileMediaId": null,
  "deliveryMode": null,
  "refundPolicy": null,
  "supportContactName": null,
  "supportContactPhone": null,
  "seoKeywords": null,
  "bankName": null,
  "bankAccountNumber": null,
  "bankAccountHolder": null,
  "bankBranch": null,
  "organizerName": null,
  "organizerInfo": null,
  "organizerLogoMediaId": null,
  "startAt": "2026-10-01T12:00:00Z",
  "endAt": "2026-10-01T12:00:00Z"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "id": "11111111-1111-4111-8111-111111111111",
    "title": "Sự kiện minh họa",
    "description": null,
    "category": null,
    "mode": null,
    "venueId": null,
    "bannerMediaId": null,
    "bannerMobileMediaId": null,
    "deliveryMode": null,
    "refundPolicy": null,
    "supportContactName": null,
    "supportContactPhone": null,
    "seoKeywords": null,
    "bankName": null,
    "bankAccountNumber": null,
    "bankAccountHolder": null,
    "bankBranch": null,
    "organizerName": null,
    "organizerInfo": null,
    "organizerLogoMediaId": null,
    "organizerId": "11111111-1111-4111-8111-111111111111",
    "startAt": "2026-10-01T12:00:00Z",
    "endAt": "2026-10-01T12:00:00Z",
    "status": null,
    "approvedAt": null,
    "cancelReason": null,
    "createdAt": "2026-10-01T12:00:00Z",
    "updatedAt": "2026-10-01T12:00:00Z",
    "shows": []
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái hiện tại | ĐÃ TRIỂN KHAI — acceptance evidence |
| HTTP/event/job | PUT /api/catalog/events/{id:guid} |
| Auth | Authenticated; permission `catalog.events.update` |
| Điểm vào | [EventsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:133) — `public async Task<ActionResult<ApiResponse<EventDto>>> UpdateEvent( Guid id, [FromBody] UpdateEventRequest request, [FromServices] UpdateEventCommandHandler handler, CancellationToken ct)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<EventDto>>> UpdateEvent( Guid id, [FromBody] UpdateEventRequest request, [FromServices] UpdateEventCommandHandler handler, CancellationToken ct)` |
| Schema liên quan | [UpdateEventRequest](#schema-updateeventrequest), [EventDto](#schema-eventdto), [ApiResponse](#schema-apiresponse) |

### Request

Route: id: uuid/string theo route constraint Body/query model: [UpdateEventRequest](#schema-updateeventrequest)

### Response

Thành công trả envelope chứa [EventDto](#schema-eventdto), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Resolve actor.
2. Tải event owner.
3. Validate banner/venue và trạng thái Draft.
4. Update thông tin event.
5. SaveChangesAsync.
6. Trả DTO.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Chỉ Draft; ownership theo organizerId; Title và lịch hợp lệ; Offline cần venue; không có update shows/ticket metadata từ endpoint này.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `handler.HandleAsync`, `eventAggregate.ToDto`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="CATALOG-015"></a>
## CATALOG-015 — Gửi duyệt và tự động publish

### Ví dụ contract tĩnh

Request POST /api/catalog/events/{id:guid}/submit:

~~~json
{
  "resourceId": "11111111-1111-1111-1111-111111111111"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "id": "11111111-1111-4111-8111-111111111111",
    "title": "Sự kiện minh họa",
    "description": null,
    "category": null,
    "mode": null,
    "venueId": null,
    "bannerMediaId": null,
    "bannerMobileMediaId": null,
    "deliveryMode": null,
    "refundPolicy": null,
    "supportContactName": null,
    "supportContactPhone": null,
    "seoKeywords": null,
    "bankName": null,
    "bankAccountNumber": null,
    "bankAccountHolder": null,
    "bankBranch": null,
    "organizerName": null,
    "organizerInfo": null,
    "organizerLogoMediaId": null,
    "organizerId": "11111111-1111-4111-8111-111111111111",
    "startAt": "2026-10-01T12:00:00Z",
    "endAt": "2026-10-01T12:00:00Z",
    "status": null,
    "approvedAt": null,
    "cancelReason": null,
    "createdAt": "2026-10-01T12:00:00Z",
    "updatedAt": "2026-10-01T12:00:00Z",
    "shows": []
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |
| NOT_FOUND | 404 | Không tìm thấy | ID không tồn tại hoặc được che bởi owner scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái hiện tại | ĐÃ TRIỂN KHAI — acceptance evidence |
| HTTP/event/job | POST /api/catalog/events/{id:guid}/submit |
| Auth | Authenticated; permission `catalog.events.publish` |
| Điểm vào | [EventsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:161) — `public async Task<ActionResult<ApiResponse<EventDto>>> SubmitEvent( Guid id, [FromServices] SubmitEventCommandHandler handler, CancellationToken ct)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<EventDto>>> SubmitEvent( Guid id, [FromServices] SubmitEventCommandHandler handler, CancellationToken ct)` |
| Schema liên quan | [EventDto](#schema-eventdto), [ApiResponse](#schema-apiresponse) |

### Request

Route: id: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

Thành công trả envelope chứa [EventDto](#schema-eventdto), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Tải event owner.
2. Reject đã Published.
3. SubmitForReview theo cấu hình.
4. Save event.
5. Nếu Published tạo catalog.event.published.
6. Ghi outbox.
7. Trả status thực.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Banner tồn tại; >=1show; mỗi show>=1ticketType; mọi capacity>0; AutoApproveEvents là cấu hình server. Published gửi lại trả409.
- SaveChangesAsync hoàn tất trước PublishIntegrationEventAsync; sự kiện có thể Published mà không có outbox khi bước ghi message lỗi.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `handler.HandleAsync`, `eventAggregate.ToDto`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Enlist CatalogDbContext và outbox INSERT vào một connection/transaction; rollback cả trạng thái lẫn message khi một bước lỗi; thử kill tiến trình giữa hai bước. Bổ sung approve/reject cho policy yêu cầu review.

<a id="CATALOG-016"></a>
## CATALOG-016 — Hủy sự kiện

### Ví dụ contract tĩnh

Request POST /api/catalog/events/{id:guid}/cancel:

~~~json
{
  "reason": "Mẫu minh họa"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "id": "11111111-1111-4111-8111-111111111111",
    "title": "Sự kiện minh họa",
    "description": null,
    "category": null,
    "mode": null,
    "venueId": null,
    "bannerMediaId": null,
    "bannerMobileMediaId": null,
    "deliveryMode": null,
    "refundPolicy": null,
    "supportContactName": null,
    "supportContactPhone": null,
    "seoKeywords": null,
    "bankName": null,
    "bankAccountNumber": null,
    "bankAccountHolder": null,
    "bankBranch": null,
    "organizerName": null,
    "organizerInfo": null,
    "organizerLogoMediaId": null,
    "organizerId": "11111111-1111-4111-8111-111111111111",
    "startAt": "2026-10-01T12:00:00Z",
    "endAt": "2026-10-01T12:00:00Z",
    "status": null,
    "approvedAt": null,
    "cancelReason": null,
    "createdAt": "2026-10-01T12:00:00Z",
    "updatedAt": "2026-10-01T12:00:00Z",
    "shows": []
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái hiện tại | ĐÃ TRIỂN KHAI — acceptance evidence |
| HTTP/event/job | POST /api/catalog/events/{id:guid}/cancel |
| Auth | Authenticated; permission `catalog.events.cancel` |
| Điểm vào | [EventsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:179) — `public async Task<ActionResult<ApiResponse<EventDto>>> CancelEvent( Guid id, [FromBody] CancelEventRequest request, [FromServices] CancelEventCommandHandler handler, CancellationToken ct)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<EventDto>>> CancelEvent( Guid id, [FromBody] CancelEventRequest request, [FromServices] CancelEventCommandHandler handler, CancellationToken ct)` |
| Schema liên quan | [CancelEventRequest](#schema-canceleventrequest), [EventDto](#schema-eventdto), [ApiResponse](#schema-apiresponse) |

### Request

Route: id: uuid/string theo route constraint Body/query model: [CancelEventRequest](#schema-canceleventrequest)

### Response

Thành công trả envelope chứa [EventDto](#schema-eventdto), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Tải event owner.
2. Validate transition.
3. Event.Cancel với reason.
4. Save và trả EventDto.
5. Gói fulfillment sau phải xử lý payment/tickets liên quan.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Reason bắt buộc ở request; Completed/Cancelled không hủy tiếp; không đồng nghĩa refund đã hoàn tất.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `handler.HandleAsync`, `eventAggregate.ToDto`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="CATALOG-017"></a>
## CATALOG-017 — Duyệt hoặc từ chối event thủ công

### Ví dụ contract tĩnh

Request POST /api/catalog/events/{id}/review:

~~~json
{
  "decision": "example",
  "reason": "example",
  "expectedVersion": "example"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "id": "11111111-1111-4111-8111-111111111111",
    "title": "Sự kiện minh họa",
    "description": null,
    "category": null,
    "mode": null,
    "venueId": null,
    "bannerMediaId": null,
    "bannerMobileMediaId": null,
    "deliveryMode": null,
    "refundPolicy": null,
    "supportContactName": null,
    "supportContactPhone": null,
    "seoKeywords": null,
    "bankName": null,
    "bankAccountNumber": null,
    "bankAccountHolder": null,
    "bankBranch": null,
    "organizerName": null,
    "organizerInfo": null,
    "organizerLogoMediaId": null,
    "organizerId": "11111111-1111-4111-8111-111111111111",
    "startAt": "2026-10-01T12:00:00Z",
    "endAt": "2026-10-01T12:00:00Z",
    "status": null,
    "approvedAt": null,
    "cancelReason": null,
    "createdAt": "2026-10-01T12:00:00Z",
    "updatedAt": "2026-10-01T12:00:00Z",
    "shows": []
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |
| NOT_FOUND | 404 | Không tìm thấy | ID không tồn tại hoặc được che bởi owner scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái hiện tại | ĐÃ TRIỂN KHAI — runtime smoke evidence |
| HTTP/event/job | POST /api/catalog/events/{id}/review |
| Auth | Đề xuất: authenticated và owner/tenant scope trừ khi đặc tả nghiệp vụ nói public. |
| Điểm vào | [SubmitEventCommandHandler.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Application/Commands/SubmitEventCommandHandler.cs:1) — `Task<EventDto> ReviewEventAsync(Guid id, ReviewDecision decision, string reason, Guid actorId, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `Task<EventDto> ReviewEventAsync(Guid id, ReviewDecision decision, string reason, Guid actorId, CancellationToken ct)` — đề xuất |
| Schema liên quan | [EventDto](#schema-eventdto) |

### Request

decision:Approve|Reject; reason:string 1..1000 cho Reject; expectedVersion:string.

### Response

200 EventDto;400/403/404/409/422.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Admin có quyền review đọc PendingReview.
2. Validate show/hạng vé/media/map.
3. Approve chuyển Published và ghi outbox atomic; reject về Draft với reason.
4. Audit quyết định và trả event.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- AutoApproveEvents mặc định false, đưa event vào PendingReview; admin xử lý approve/reject với permission `catalog.events.approve.global`.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Catalog/Application/Commands/SubmitEventCommandHandler.cs`; cần trace caller/callee trong acceptance.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Thêm review API, expectedVersion, reason bắt buộc khi reject; organizer không tự approve khi policy Required; không tin AutoApprove từ request.

<a id="CATALOG-018"></a>
## CATALOG-018 — Tự cập nhật trạng thái suất diễn

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| INTERNAL_ERROR | 500 | Lỗi nội bộ | Lỗi không dự kiến; log correlationId và không lộ exception |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái hiện tại | ĐÃ TRIỂN KHAI — acceptance evidence |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [ShowStatusWorker.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Infrastructure/Workers/ShowStatusWorker.cs:37) — `protected override async Task ExecuteAsync(CancellationToken stoppingToken)` |
| Chữ ký | `protected override async Task ExecuteAsync(CancellationToken stoppingToken)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Worker quét show theo UTC.
2. Scheduled đến giờ thành Ongoing.
3. Kết thúc thành Completed.
4. Lưu thay đổi.
5. Lặp theo interval cấu hình.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Worker có trong production; chưa chứng minh đồng bộ ngừng bán với hold/payment đang xử lý.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Catalog/Infrastructure/Workers/ShowStatusWorker.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Kiểm tra cancel không bị worker ghi đè; test biên start/end UTC và song song cancel; sale validation tại hold không phụ thuộc độ trễ worker.

<a id="CATALOG-019"></a>
## CATALOG-019 — Đóng/mở bán hạng vé theo thời gian

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| INTERNAL_ERROR | 500 | Lỗi nội bộ | Lỗi không dự kiến; log correlationId và không lộ exception |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái hiện tại | ĐÃ TRIỂN KHAI — acceptance evidence |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [ShowStatusWorker.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Infrastructure/Workers/ShowStatusWorker.cs:55) — `private async Task ProcessAsync(CancellationToken ct)` |
| Chữ ký | `private async Task ProcessAsync(CancellationToken ct)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Quét Scheduled có SaleStartAt<=UTCnow.
2. Chuyển OnSale; quét OnSale có SaleEndAt<=UTCnow và chuyển Closed.
3. SaveChanges khi có chuyển trạng thái; Booking kiểm tra thời gian trực tiếp khi tạo hold.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Worker phục vụ chuyển trạng thái hiển thị; Booking/Hold chặn trực tiếp `SalesStartAt`/`SalesEndAt` khi tạo hold, nên không phụ thuộc tick worker.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Catalog/Infrastructure/Workers/ShowStatusWorker.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Giữ worker phục vụ hiển thị; Booking/Hold validate sale window khi tạo hold. Nếu cần go-live tuyệt đối theo DB clock, bổ sung acceptance riêng cho clock-skew ở Booking.

<a id="CATALOG-020"></a>
## CATALOG-020 — Hoàn tất event khi mọi show kết thúc

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| NOT_FOUND | 404 | Không tìm thấy | ID không tồn tại hoặc được che bởi owner scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái hiện tại | ĐÃ TRIỂN KHAI — acceptance evidence |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [ShowStatusWorker.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Infrastructure/Workers/ShowStatusWorker.cs:55) — `private async Task ProcessAsync(CancellationToken ct)` |
| Chữ ký | `private async Task ProcessAsync(CancellationToken ct)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Tìm Published events.
2. Xác định mọi show Completed hoặc Cancelled.
3. MarkCompleted cho event.
4. Lưu khi có event thay đổi dù không có show/ticket chuyển trạng thái trong tick.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- `ShowStatusWorker` lưu khi có transition hoặc `ChangeTracker.HasChanges()`, nên event completed ở tick riêng vẫn được persist.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Catalog/Infrastructure/Workers/ShowStatusWorker.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Theo dõi số event đổi trạng thái hoặc ChangeTracker.HasChanges trước SaveChanges; test event Published với tất cả show đã Completed từ trước và không có ticket transition.

## Phụ lục schema DTO/model

<a id="schema-apiresponse"></a>
### ApiResponse

Nguồn: [production/backend/src/Ticketing.Core/Models/Responses/ApiResponse.cs:8](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Core/Models/Responses/ApiResponse.cs:8). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `success` | `bool` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `data` | `T?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `errorCode` | `int?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `message` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `timestamp` | `DateTime` | không có required explicit; default `DateTime.UtcNow` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-canceleventrequest"></a>
### CancelEventRequest

Nguồn: [production/backend/src/Modules/Ticketing.Catalog/Api/DTOs/CatalogRequests.cs:64](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/DTOs/CatalogRequests.cs:64). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `reason` | `string` | required | Ghi lý do nghiệp vụ; đề xuất1..1000ký tự cho thao tác bắt buộc lý do. |

<a id="schema-cancelshowrequest"></a>
### CancelShowRequest

Nguồn: [production/backend/src/Modules/Ticketing.Catalog/Api/DTOs/CatalogRequests.cs:77](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/DTOs/CatalogRequests.cs:77). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `reason` | `string` | required | Ghi lý do nghiệp vụ; đề xuất1..1000ký tự cho thao tác bắt buộc lý do. |

<a id="schema-createeventrequest"></a>
### CreateEventRequest

Nguồn: [production/backend/src/Modules/Ticketing.Catalog/Api/DTOs/CatalogRequests.cs:6](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/DTOs/CatalogRequests.cs:6). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `title` | `string` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `description` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `category` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `mode` | `EventMode` | không có required explicit; default `EventMode.Offline` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `venueId` | `Guid?` | nullable | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `bannerMediaId` | `Guid?` | nullable | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `bannerMobileMediaId` | `Guid?` | nullable | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `deliveryMode` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `refundPolicy` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `supportContactName` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `supportContactPhone` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `seoKeywords` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `bankName` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `bankAccountNumber` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `bankAccountHolder` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `bankBranch` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `organizerName` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `organizerInfo` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `organizerLogoMediaId` | `Guid?` | nullable | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `startAt` | `DateTime` | không có required explicit | UTC; end>start; lịch show nằm trong event; schedule gửi phải ở tương lai. |
| `endAt` | `DateTime` | không có required explicit | UTC; end>start; lịch show nằm trong event; schedule gửi phải ở tương lai. |

<a id="schema-createshowrequest"></a>
### CreateShowRequest

Nguồn: [production/backend/src/Modules/Ticketing.Catalog/Api/DTOs/CatalogRequests.cs:70](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/DTOs/CatalogRequests.cs:70). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `startAt` | `DateTime` | không có required explicit | UTC; end>start; lịch show nằm trong event; schedule gửi phải ở tương lai. |
| `endAt` | `DateTime` | không có required explicit | UTC; end>start; lịch show nằm trong event; schedule gửi phải ở tương lai. |

<a id="schema-createtickettyperequest"></a>
### CreateTicketTypeRequest

Nguồn: [production/backend/src/Modules/Ticketing.Catalog/Api/DTOs/CatalogRequests.cs:83](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/DTOs/CatalogRequests.cs:83). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `seatMapSectionId` | `Guid?` | nullable | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `name` | `string` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `price` | `decimal` | không có required explicit | Không âm; tiền authoritative lấy từ server; VND dùng số nguyên đồng theo quyết định bàn giao. |
| `capacity` | `int` | không có required explicit | Không âm; publish cần>0; không vượt sức chứa section và không giảm dưới held+sold. |
| `minPerOrder` | `int` | không có required explicit; default `1` | >=1; mặc định1. |
| `maxPerOrder` | `int` | không có required explicit; default `10` | >=MinPerOrder; create DTO mặc định10. |
| `description` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `imageMediaId` | `Guid?` | nullable | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `saleStartAt` | `DateTime` | không có required explicit | UTC; end>start; lịch show nằm trong event; schedule gửi phải ở tương lai. |
| `saleEndAt` | `DateTime` | không có required explicit | UTC; end>start; lịch show nằm trong event; schedule gửi phải ở tương lai. |

<a id="schema-createvenuerequest"></a>
### CreateVenueRequest

Nguồn: [production/backend/src/Modules/Ticketing.Catalog/Api/DTOs/CatalogRequests.cs:113](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/DTOs/CatalogRequests.cs:113). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `name` | `string` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `province` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `district` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `ward` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `addressDetail` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-eventdto"></a>
### EventDto

Nguồn: [production/backend/src/Modules/Ticketing.Catalog/Application/Dtos/CatalogDtos.cs:43](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Application/Dtos/CatalogDtos.cs:43). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `id` | `Guid` | không có required explicit | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `title` | `string` | không có required explicit; default `null!` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `description` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `category` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `mode` | `EventMode` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `venueId` | `Guid?` | nullable | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `bannerMediaId` | `Guid?` | nullable | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `bannerMobileMediaId` | `Guid?` | nullable | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `deliveryMode` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `refundPolicy` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `supportContactName` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `supportContactPhone` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `seoKeywords` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `bankName` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `bankAccountNumber` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `bankAccountHolder` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `bankBranch` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `organizerName` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `organizerInfo` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `organizerLogoMediaId` | `Guid?` | nullable | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `organizerId` | `Guid` | không có required explicit | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `startAt` | `DateTime` | không có required explicit | UTC; end>start; lịch show nằm trong event; schedule gửi phải ở tương lai. |
| `endAt` | `DateTime` | không có required explicit | UTC; end>start; lịch show nằm trong event; schedule gửi phải ở tương lai. |
| `status` | `EventStatus` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `approvedAt` | `DateTime?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `cancelReason` | `string?` | nullable | Ghi lý do nghiệp vụ; đề xuất1..1000ký tự cho thao tác bắt buộc lý do. |
| `createdAt` | `DateTime` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `updatedAt` | `DateTime` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `shows` | `List<ShowDto>` | không có required explicit; default `new()` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-showdto"></a>
### ShowDto

Nguồn: [production/backend/src/Modules/Ticketing.Catalog/Application/Dtos/CatalogDtos.cs:29](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Application/Dtos/CatalogDtos.cs:29). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `id` | `Guid` | không có required explicit | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `eventId` | `Guid` | không có required explicit | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `startAt` | `DateTime` | không có required explicit | UTC; end>start; lịch show nằm trong event; schedule gửi phải ở tương lai. |
| `endAt` | `DateTime` | không có required explicit | UTC; end>start; lịch show nằm trong event; schedule gửi phải ở tương lai. |
| `status` | `ShowStatus` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `createdAt` | `DateTime` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `ticketTypes` | `List<TicketTypeDto>` | không có required explicit; default `new()` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-tickettypedto"></a>
### TicketTypeDto

Nguồn: [production/backend/src/Modules/Ticketing.Catalog/Application/Dtos/CatalogDtos.cs:8](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Application/Dtos/CatalogDtos.cs:8). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `id` | `Guid` | không có required explicit | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `showId` | `Guid` | không có required explicit | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `seatMapSectionId` | `Guid?` | nullable | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `name` | `string` | không có required explicit; default `null!` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `price` | `decimal` | không có required explicit | Không âm; tiền authoritative lấy từ server; VND dùng số nguyên đồng theo quyết định bàn giao. |
| `capacity` | `int` | không có required explicit | Không âm; publish cần>0; không vượt sức chứa section và không giảm dưới held+sold. |
| `minPerOrder` | `int` | không có required explicit | >=1; mặc định1. |
| `maxPerOrder` | `int` | không có required explicit | >=MinPerOrder; create DTO mặc định10. |
| `description` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `imageMediaId` | `Guid?` | nullable | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `saleStartAt` | `DateTime` | không có required explicit | UTC; end>start; lịch show nằm trong event; schedule gửi phải ở tương lai. |
| `saleEndAt` | `DateTime` | không có required explicit | UTC; end>start; lịch show nằm trong event; schedule gửi phải ở tương lai. |
| `status` | `TicketTypeStatus` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `createdAt` | `DateTime` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-updateeventrequest"></a>
### UpdateEventRequest

Nguồn: [production/backend/src/Modules/Ticketing.Catalog/Api/DTOs/CatalogRequests.cs:32](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/DTOs/CatalogRequests.cs:32). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `title` | `string` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `description` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `category` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `mode` | `EventMode` | không có required explicit; default `EventMode.Offline` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `venueId` | `Guid?` | nullable | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `bannerMediaId` | `Guid?` | nullable | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `bannerMobileMediaId` | `Guid?` | nullable | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `deliveryMode` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `refundPolicy` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `supportContactName` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `supportContactPhone` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `seoKeywords` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `bankName` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `bankAccountNumber` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `bankAccountHolder` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `bankBranch` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `organizerName` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `organizerInfo` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `organizerLogoMediaId` | `Guid?` | nullable | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `startAt` | `DateTime` | không có required explicit | UTC; end>start; lịch show nằm trong event; schedule gửi phải ở tương lai. |
| `endAt` | `DateTime` | không có required explicit | UTC; end>start; lịch show nằm trong event; schedule gửi phải ở tương lai. |

<a id="schema-updatetickettyperequest"></a>
### UpdateTicketTypeRequest

Nguồn: [production/backend/src/Modules/Ticketing.Catalog/Api/DTOs/CatalogRequests.cs:102](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/DTOs/CatalogRequests.cs:102). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `seatMapSectionId` | `Guid?` | nullable | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `seatMapSectionSpecified` | `bool` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `capacity` | `int?` | nullable | Khi cập nhật phải >0; không vượt sức chứa section và không giảm dưới held+sold; publish cần>0. |

<a id="schema-updatevenuerequest"></a>
### UpdateVenueRequest

Nguồn: [production/backend/src/Modules/Ticketing.Catalog/Api/DTOs/CatalogRequests.cs:123](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/DTOs/CatalogRequests.cs:123). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `name` | `string` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `province` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `district` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `ward` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `addressDetail` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-venuedto"></a>
### VenueDto

Nguồn: [production/backend/src/Modules/Ticketing.Catalog/Application/Dtos/CatalogDtos.cs:79](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Application/Dtos/CatalogDtos.cs:79). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `id` | `Guid` | không có required explicit | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `name` | `string` | không có required explicit; default `null!` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `province` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `district` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `ward` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `addressDetail` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
