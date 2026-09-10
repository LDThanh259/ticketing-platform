# MapDefinition — kỹ thuật

> Đây là đặc tả kỹ thuật và kết quả audit tĩnh cho mã nguồn `production/`. Chữ ký có nhãn “đề xuất” chưa tồn tại. Các ví dụ là contract mục tiêu, không phải log runtime đã thu thập.

## Kiến trúc module

Mục tiêu kỹ thuật: Lưu hình học venue, khu vực, hàng và định nghĩa ghế ổn định. Dependency chung: CatalogVenueId là tham chiếu nghiệp vụ; Identity kiểm tra quyền; Catalog/Inventory đọc capacity/layout; Media lưu ảnh nền.

~~~mermaid
flowchart LR
  Caller["Actor / module gọi"] --> Entry["API, UI hoặc worker MapDefinition"]
  Entry --> UseCase["Use case theo từng feature ID"]
  UseCase --> State["Persistence / external adapter"]
  UseCase --> Dependency["Module và hạ tầng phụ thuộc"]
~~~

### Thành phần và luồng dữ liệu

| Thành phần production | Vai trò |
|---|---|
| [VenueMapsController.cs](../../production/backend/src/Modules/Ticketing.MapDefinition/Api/Controllers/VenueMapsController.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [DbSeatMapReader.cs](../../production/backend/src/Modules/Ticketing.MapDefinition/Infrastructure/Services/DbSeatMapReader.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [MapDefinitionModuleExtensions.cs](../../production/backend/src/Modules/Ticketing.MapDefinition/MapDefinitionModuleExtensions.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |

Luồng chuẩn đi từ actor/caller qua endpoint, component hoặc worker; application/service áp quy tắc và scope; persistence/external adapter thực hiện tác dụng phụ; response hoặc event được trả/phát sau ranh giới transaction. Những feature “chưa triển khai” chỉ sử dụng sơ đồ này làm pattern đích.

### Schema dữ liệu dùng chung

| Bảng hiện hữu | Entity | PK | Index/check/FK |
|---|---|---|---|
| [map_rows](../00-tong-quan/schema-du-lieu-production.md#table-map_rows) | Row | Id | SectionId, RowLabel UNIQUE; SectionId → Section ON DELETE CASCADE |
| [map_seat_definitions](../00-tong-quan/schema-du-lieu-production.md#table-map_seat_definitions) | SeatDefinition | Id | IsActive PARTIAL; RowId, SeatNumber UNIQUE; RowId → Row ON DELETE CASCADE |
| [map_sections](../00-tong-quan/schema-du-lieu-production.md#table-map_sections) | Section | Id | CatalogVenueId; chk_section_type_capacity |
| [map_venue_images](../00-tong-quan/schema-du-lieu-production.md#table-map_venue_images) | VenueMapImage | Id | CatalogVenueId |

Chi tiết từng cột, kiểu, bắt buộc/default và nguồn snapshot nằm tại [schema dữ liệu production](../00-tong-quan/schema-du-lieu-production.md). Quan hệ sang module khác thường là UUID mềm và phải được kiểm tra ở application layer.

### Dependency và cấu hình

- Thư viện/service/module: CatalogVenueId là tham chiếu nghiệp vụ; Identity kiểm tra quyền; Catalog/Inventory đọc capacity/layout; Media lưu ảnh nền.
- Biến môi trường/cấu hình: ConnectionStrings__Default, Media__PublicBaseUrl.
- Secret phải đến từ secret manager hoặc environment tại runtime, không ghi trong repo/log.


## Quy ước

Envelope, Problem Details, tiền tệ, thời gian, transaction và mã lỗi chung: [Hợp đồng chung](../00-tong-quan/hop-dong-chung.md). Nghiệp vụ: [01-nghiep-vu.md](01-nghiep-vu.md). Triển khai: [03-trien-khai.md](03-trien-khai.md).

<a id="MAPDEFINITION-001"></a>
## MAPDEFINITION-001 — Đọc sơ đồ venue

### Ví dụ contract tĩnh

Request GET /api/map/venues/{venueId:guid}: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "venueId": "11111111-1111-4111-8111-111111111111",
    "mapImageUrl": "Mẫu minh họa",
    "mapImageRotation": 1,
    "updatedAt": "2026-10-01T12:00:00Z",
    "sections": []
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
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | GET /api/map/venues/{venueId:guid} |
| Auth | Anonymous theo attribute hiện tại |
| Điểm vào | [VenueMapsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.MapDefinition/Api/Controllers/VenueMapsController.cs:39) — `public async Task<ActionResult<ApiResponse<VenueMapDto>>> GetVenueMap( Guid venueId, [FromServices] VenueMapService service, CancellationToken ct)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<VenueMapDto>>> GetVenueMap( Guid venueId, [FromServices] VenueMapService service, CancellationToken ct)` |
| Schema liên quan | [VenueMapDto](#schema-venuemapdto), [VenueMapService](#schema-venuemapservice), [ApiResponse](#schema-apiresponse) |

### Request

Route: venueId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

Thành công trả envelope chứa [VenueMapDto](#schema-venuemapdto), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Đọc ảnh nền mới nhất theo CreatedAt.
2. Lấy section IDs của venue.
3. Load rows/seats có sort.
4. Trả DTO hình học không chứa giá/tồn kho.

### Lỗi và edge case

- 404 khi tài nguyên không tồn tại hoặc không thuộc phạm vi actor.
- Map rỗng cả ảnh và section trả404; type wire0=Ga,1=Seated; points là mảng tọa độ phẳng; updatedAt hiện trảnull.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `service.GetVenueMapAsync`, `events.update`.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="MAPDEFINITION-002"></a>
## MAPDEFINITION-002 — Lưu sơ đồ venue

### Ví dụ contract tĩnh

Request PUT /api/map/venues/{venueId:guid}:

~~~json
{
  "mapImageUrl": "Mẫu minh họa",
  "mapImageRotation": 1,
  "sections": []
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "venueId": "11111111-1111-4111-8111-111111111111",
    "sections": []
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
| CONFLICT | 409 | Xung đột trạng thái | Phiên bản, trạng thái, idempotency hoặc tài nguyên cạnh tranh không cho phép |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | PUT /api/map/venues/{venueId:guid} |
| Auth | Authenticated; permission `catalog.events.update` |
| Điểm vào | [VenueMapsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.MapDefinition/Api/Controllers/VenueMapsController.cs:61) — `public async Task<ActionResult<ApiResponse<SaveVenueMapResult>>> SaveVenueMap( Guid venueId, [FromBody] SaveVenueMapRequest request, [FromServices] VenueMapService service, CancellationToken ct)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<SaveVenueMapResult>>> SaveVenueMap( Guid venueId, [FromBody] SaveVenueMapRequest request, [FromServices] VenueMapService service, CancellationToken ct)` |
| Schema liên quan | [SaveVenueMapRequest](#schema-savevenuemaprequest), [SaveVenueMapResult](#schema-savevenuemapresult), [VenueMapService](#schema-venuemapservice), [ApiResponse](#schema-apiresponse) |

### Request

Route: venueId: uuid/string theo route constraint Body/query model: [SaveVenueMapRequest](#schema-savevenuemaprequest)

### Response

Thành công trả envelope chứa [SaveVenueMapResult](#schema-savevenuemapresult), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Validate payload.
2. Cập nhật ảnh/rotation.
3. Match section theo ID hoặc tên.
4. Match rows và seats stable ID.
5. Xóa phần không còn trong replace-all.
6. SaveChangesAsync.
7. Reload full DTO.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- 1..100sections; name1..200 không trùng; seated<=200rows, mỗi row<=200seats; RowLabel<=50; SeatNumber1..50 duy nhất trong row; GA capacity0..100000; points rỗng hoặc>=3đỉnh, chẵn và finite, |tọa độ|<=100000; rotation normalize0/90/180/270.
- Service nhận actorId cho write, gọi IMapDefinitionVenueScope (Catalog) để kiểm tra venue owner, published event và TicketType reference; sai scope trả 404/403, map đã dùng trả 409. Section được resolve trước replace-all delete để import thiếu ID vẫn giữ stable ID.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `service.SaveVenueMapAsync`, `_logger.LogInformation`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Kiểm tra quyền trên venue trước truy vấn ghi; reject sửa map đã gắn show published bằng 409; tạo version mới khi thay đổi; validate nhãn hàng trùng và kiểm thử stable ID.

<a id="MAPDEFINITION-003"></a>
## MAPDEFINITION-003 — Đọc capacity cho Catalog

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| INTERNAL_ERROR | 500 | Lỗi nội bộ | Lỗi không dự kiến; log correlationId và không lộ exception |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [DbSeatMapReader.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.MapDefinition/Infrastructure/Services/DbSeatMapReader.cs:22) — `public async Task<int?> GetSectionCapacityAsync( Guid sectionId, CancellationToken cancellationToken = default)` |
| Chữ ký | `public async Task<int?> GetSectionCapacityAsync( Guid sectionId, CancellationToken cancellationToken = default)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Đọc section theo ID.
2. GA trả GaCapacity.
3. Seated đếm seat active.
4. Section thiếu trả null để Catalog reject.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Reader DB đã thay config cứng khi có Postgres; chưa có model version bất biến để định danh capacity tại thời điểm publish.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.MapDefinition/Infrastructure/Services/DbSeatMapReader.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Giữ DB là source of truth; bổ sung versionId/published guard vào contract khi có version; không cache đến khi có invalidation đo được.

<a id="MAPDEFINITION-004"></a>
## MAPDEFINITION-004 — Version sơ đồ bất biến cho published show

### Ví dụ contract tĩnh

Request POST /api/map/venues/{venueId}/versions:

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
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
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
| RATE_LIMITED | 429 | Vượt giới hạn | Actor/IP vượt quota đã cấu hình |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | CHƯA TRIỂN KHAI |
| HTTP/event/job | POST /api/map/venues/{venueId}/versions |
| Auth | Đề xuất: authenticated và owner/tenant scope trừ khi đặc tả nghiệp vụ nói public. |
| Điểm vào | [MapDefinitionModuleExtensions.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.MapDefinition/MapDefinitionModuleExtensions.cs:1) — `Task<MapVersionView> PublishMapVersionAsync(Guid venueId, Guid actorId, string expectedVersion, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `Task<MapVersionView> PublishMapVersionAsync(Guid venueId, Guid actorId, string expectedVersion, CancellationToken ct)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

venueId UUID; expectedVersion string concurrency token; actor server.

### Response

201 {versionId,venueId,schemaVersion:1,publishedAt};403/404/409/422.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Validate quyền venue và draft map.
2. Tạo version snapshot có ID/schemaVersion.
3. Validate unique labels và liên kết ticket type.
4. Gắn show vào version trong transaction publish.
5. Mọi thay đổi sau đó tạo version mới; show cũ giữ snapshot.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Chưa có MapVersion/Show.MapVersionId; policy hiện tại là immutable guard sau Published. Không có migration mới trong Phase này.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.MapDefinition/MapDefinitionModuleExtensions.cs`; cần trace caller/callee trong acceptance.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Thêm MapVersion và Show.MapVersionId; published version read-only; migrate show hiện có bằng snapshot có kiểm chứng seat IDs, không xóa/reassign inventory đang giữ hoặc sold.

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

<a id="schema-savevenuemaprequest"></a>
### SaveVenueMapRequest

Nguồn: [production/backend/src/Modules/Ticketing.MapDefinition/Api/MapApiModels.cs:14](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.MapDefinition/Api/MapApiModels.cs:14). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `mapImageUrl` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `mapImageRotation` | `int?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `sections` | `IReadOnlyList<SectionRequest>` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-savevenuemapresult"></a>
### SaveVenueMapResult

Nguồn: [production/backend/src/Modules/Ticketing.MapDefinition/Api/MapApiModels.cs:90](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.MapDefinition/Api/MapApiModels.cs:90). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `venueId` | `Guid` | required | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `sections` | `IReadOnlyList<MapSectionDto>` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-venuemapdto"></a>
### VenueMapDto

Nguồn: [production/backend/src/Modules/Ticketing.MapDefinition/Api/MapApiModels.cs:51](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.MapDefinition/Api/MapApiModels.cs:51). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `venueId` | `Guid` | required | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `mapImageUrl` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `mapImageRotation` | `int` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `updatedAt` | `DateTime?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `sections` | `IReadOnlyList<MapSectionDto>` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-venuemapservice"></a>
### VenueMapService

Nguồn: [production/backend/src/Modules/Ticketing.MapDefinition/Application/VenueMapService.cs:22](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.MapDefinition/Application/VenueMapService.cs:22). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `db` | `MapDefinitionDbContext` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
