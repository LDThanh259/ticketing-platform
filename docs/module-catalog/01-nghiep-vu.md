# Catalog — nghiệp vụ

> Phạm vi: đối chiếu mã nguồn trong `production/` và acceptance evidence tại commit `02f8e40`. Tài liệu audit tĩnh trước đó được giữ lại để truy vết; trạng thái hiện tại nằm ở các dòng “Trạng thái hiện tại” và report Phase 4.

## Mục tiêu và ranh giới

**Actor:** Khách và ban tổ chức

**Mục tiêu:** Quản lý địa điểm, sự kiện, suất diễn và hạng vé; công bố danh mục.

**Phụ thuộc:** Identity, Media reader, MapDefinition reader, Core và Infrastructure; Inventory nhận catalog.event.published; frontend đọc Catalog.

**Rủi ro đã xử lý:** Public DTO dùng whitelist; publish/outbox dùng transaction chung; manual review có approve/reject, optimistic guard và permission gate.

**Kết luận production-ready:** Chức năng `CATALOG-001..020` đã có implementation và acceptance evidence trong production. Go-live vẫn cần staging smoke/rollback drill theo cổng vận hành; trạng thái đó không phủ nhận việc hoàn tất phạm vi chức năng Phase 4.

> **Cập nhật acceptance 2026-09-10:** Bảng trạng thái hiện tại bên dưới supersedes kết luận audit tĩnh cũ trong từng mục. Evidence: [báo cáo Phase 4 đầy đủ](../reports/2026-09-10-CATALOG-001-020.md), API 267/267 pass, Catalog flow tests, PostgreSQL migration acceptance và runtime permission smoke `CATALOG-017` (401/403/200).
>
> Các đoạn “Đối chiếu nguồn” giữ lại nội dung audit lịch sử để truy vết; câu chữ “audit tĩnh...” trong các đoạn đó không phải trạng thái hiện tại. Trạng thái hiện tại là dòng **Trạng thái hiện tại** của từng mục và ma trận acceptance ở report liên kết.

## Danh mục chức năng

| ID | Chức năng | Ưu tiên | Trạng thái nguồn |
|---|---|---:|---|
| [CATALOG-001](#CATALOG-001) | Tạo địa điểm | P2 | ĐÃ TRIỂN KHAI — acceptance |
| [CATALOG-002](#CATALOG-002) | Sửa địa điểm | P0 | ĐÃ TRIỂN KHAI — acceptance |
| [CATALOG-003](#CATALOG-003) | Xem địa điểm | P2 | ĐÃ TRIỂN KHAI — acceptance |
| [CATALOG-004](#CATALOG-004) | Tạo hạng vé | P0 | ĐÃ TRIỂN KHAI — acceptance |
| [CATALOG-005](#CATALOG-005) | Liên kết hạng vé với khu vực và sửa capacity | P1 | ĐÃ TRIỂN KHAI — acceptance |
| [CATALOG-006](#CATALOG-006) | Đóng bán hạng vé | P2 | ĐÃ TRIỂN KHAI — acceptance |
| [CATALOG-007](#CATALOG-007) | Tạo suất diễn | P2 | ĐÃ TRIỂN KHAI — acceptance |
| [CATALOG-008](#CATALOG-008) | Hủy suất diễn | P2 | ĐÃ TRIỂN KHAI — acceptance |
| [CATALOG-009](#CATALOG-009) | Liệt kê sự kiện công khai | P0 | ĐÃ TRIỂN KHAI — acceptance |
| [CATALOG-010](#CATALOG-010) | Xem sự kiện công khai | P0 | ĐÃ TRIỂN KHAI — acceptance |
| [CATALOG-011](#CATALOG-011) | Liệt kê sự kiện của organizer | P2 | ĐÃ TRIỂN KHAI — acceptance |
| [CATALOG-012](#CATALOG-012) | Xem bản nháp của organizer | P2 | ĐÃ TRIỂN KHAI — acceptance |
| [CATALOG-013](#CATALOG-013) | Tạo sự kiện nháp | P2 | ĐÃ TRIỂN KHAI — acceptance |
| [CATALOG-014](#CATALOG-014) | Sửa sự kiện nháp | P2 | ĐÃ TRIỂN KHAI — acceptance |
| [CATALOG-015](#CATALOG-015) | Gửi duyệt và tự động publish | P0 | ĐÃ TRIỂN KHAI — acceptance |
| [CATALOG-016](#CATALOG-016) | Hủy sự kiện | P2 | ĐÃ TRIỂN KHAI — acceptance |
| [CATALOG-017](#CATALOG-017) | Duyệt hoặc từ chối event thủ công | P0 | ĐÃ TRIỂN KHAI — runtime smoke |
| [CATALOG-018](#CATALOG-018) | Tự cập nhật trạng thái suất diễn | P1 | ĐÃ TRIỂN KHAI — acceptance |
| [CATALOG-019](#CATALOG-019) | Đóng/mở bán hạng vé theo thời gian | P1 | ĐÃ TRIỂN KHAI — acceptance |
| [CATALOG-020](#CATALOG-020) | Hoàn tất event khi mọi show kết thúc | P1 | ĐÃ TRIỂN KHAI — acceptance |

<a id="CATALOG-001"></a>
## CATALOG-001 — Tạo địa điểm

**Trạng thái hiện tại:** [ĐÃ TRIỂN KHAI — acceptance evidence].

**User story.** Với vai trò khách và ban tổ chức, tôi cần tạo địa điểm để quản lý địa điểm, sự kiện, suất diễn và hạng vé; công bố danh mục.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Resolve user/quyền.
2. Map request sang CreateVenueCommand.
3. Tạo Venue.
4. Save.
5. Trả VenueDto.

**Ngoại lệ và quy tắc**

- Name không rỗng theo nghiệp vụ; province/district/ward/addressDetail tùy chọn; venue có `OrganizerId` nullable và owner scope được kiểm tra ở create/update/event attachment.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Body/query model: [CreateVenueRequest](02-ky-thuat.md#schema-createvenuerequest)

**Dữ liệu ra**

Thành công trả envelope chứa [VenueDto](02-ky-thuat.md#schema-venuedto), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [VenuesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/VenuesController.cs:37) — `public async Task<ActionResult<ApiResponse<VenueDto>>> CreateVenue( [FromBody] CreateVenueRequest request, [FromServices] CreateVenueCommandHandler handler, CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="CATALOG-002"></a>
## CATALOG-002 — Sửa địa điểm

**Trạng thái hiện tại:** [ĐÃ TRIỂN KHAI — acceptance evidence].

**User story.** Với vai trò khách và ban tổ chức, tôi cần sửa địa điểm để quản lý địa điểm, sự kiện, suất diễn và hạng vé; công bố danh mục.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Resolve user/quyền.
2. Tải venue theo ID.
3. Update tên/địa chỉ.
4. Save.
5. Trả cùng venueId.

**Ngoại lệ và quy tắc**

- Giữ nguyên venueId để không mất liên kết map; cần quyền venue riêng; trường địa chỉ nullable.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Handler không nhận actor và controller chỉ kiểm tra permission chung; chưa kiểm tra venue thuộc tổ chức có quyền sửa.

**Dữ liệu vào**

Route: id: uuid/string theo route constraint Body/query model: [UpdateVenueRequest](02-ky-thuat.md#schema-updatevenuerequest)

**Dữ liệu ra**

Thành công trả envelope chứa [VenueDto](02-ky-thuat.md#schema-venuedto), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [VenuesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/VenuesController.cs:57) — `public async Task<ActionResult<ApiResponse<VenueDto>>> UpdateVenue( Guid id, [FromBody] UpdateVenueRequest request, [FromServices] UpdateVenueCommandHandler handler, CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="CATALOG-003"></a>
## CATALOG-003 — Xem địa điểm

**Trạng thái hiện tại:** [ĐÃ TRIỂN KHAI — acceptance evidence].

**User story.** Với vai trò khách và ban tổ chức, tôi cần xem địa điểm để quản lý địa điểm, sự kiện, suất diễn và hạng vé; công bố danh mục.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Actor yêu cầu xem địa điểm với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua queries.GetVenueAsync; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

**Ngoại lệ và quy tắc**

- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: id: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

Thành công trả envelope chứa [VenueDto](02-ky-thuat.md#schema-venuedto), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [VenuesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/VenuesController.cs:78) — `public async Task<ActionResult<ApiResponse<VenueDto>>> GetVenue( Guid id, [FromServices] VenueQueries queries, CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="CATALOG-004"></a>
## CATALOG-004 — Tạo hạng vé

**Trạng thái hiện tại:** [ĐÃ TRIỂN KHAI — acceptance evidence].

**User story.** Với vai trò khách và ban tổ chức, tôi cần tạo hạng vé để quản lý địa điểm, sự kiện, suất diễn và hạng vé; công bố danh mục.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Tải event theo show và kiểm tra organizer.
2. Tải section capacity nếu có.
3. Validate capacity/giá/min/max/lịch.
4. AddTicketType.
5. SaveChangesAsync.
6. Trả TicketTypeDto.

**Ngoại lệ và quy tắc**

- Name không rỗng; Price>=0; Capacity>=0 khi draft và>0 khi publish; MinPerOrder>=1, Max>=Min; SaleEnd>SaleStart. null section là GA; có section phải kiểm tra cả type,venue,capacity.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- CreateTicketTypeCommandHandler không kiểm tra event Draft; Show.AddTicketType chỉ chặn Cancelled. Có thể thêm hạng vé sau publish mà không phát lại provisioning; nhiều hạng cùng section dùng trùng seat definitions.

**Dữ liệu vào**

Route: showId: uuid/string theo route constraint Body/query model: [CreateTicketTypeRequest](02-ky-thuat.md#schema-createtickettyperequest)

**Dữ liệu ra**

Thành công trả envelope chứa [TicketTypeDto](02-ky-thuat.md#schema-tickettypedto), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [TicketTypesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/TicketTypesController.cs:37) — `public async Task<ActionResult<ApiResponse<TicketTypeDto>>> CreateTicketType( Guid showId, [FromBody] CreateTicketTypeRequest request, [FromServices] CreateTicketTypeCommandHandler handler, CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="CATALOG-005"></a>
## CATALOG-005 — Liên kết hạng vé với khu vực và sửa capacity

**Trạng thái hiện tại:** [ĐÃ TRIỂN KHAI — acceptance evidence].

**User story.** Với vai trò khách và ban tổ chức, tôi cần liên kết hạng vé với khu vực và sửa capacity để quản lý địa điểm, sự kiện, suất diễn và hạng vé; công bố danh mục.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Tải event từ ticketTypeId.
2. Check owner/status.
3. Tính target section/capacity.
4. Kiểm tra tổng capacity cùng section.
5. RelinkSeatMap/SetCapacityBeforePublish.
6. SaveChangesAsync.

**Ngoại lệ và quy tắc**

- Cho Draft/PendingReview; SeatMapSectionSpecified=false giữ section cũ, true+null bỏ liên kết; Capacity null giữ cũ. Capacity phải tính theo cùng show.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Handler tính othersCapacity trên mọi show của event thay vì show hiện tại; hai suất diễn dùng cùng venue có thể bị từ chối nhầm. Reader chỉ trả capacity, chưa xác minh venue.

**Dữ liệu vào**

Route: id: uuid/string theo route constraint Body/query model: [UpdateTicketTypeRequest](02-ky-thuat.md#schema-updatetickettyperequest)

**Dữ liệu ra**

Thành công trả envelope chứa [TicketTypeDto](02-ky-thuat.md#schema-tickettypedto), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [TicketTypesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/TicketTypesController.cs:63) — `public async Task<ActionResult<ApiResponse<TicketTypeDto>>> UpdateTicketType( Guid id, [FromBody] UpdateTicketTypeRequest request, [FromServices] UpdateTicketTypeCommandHandler handler, CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="CATALOG-006"></a>
## CATALOG-006 — Đóng bán hạng vé

**Trạng thái hiện tại:** [ĐÃ TRIỂN KHAI — acceptance evidence].

**User story.** Với vai trò khách và ban tổ chức, tôi cần đóng bán hạng vé để quản lý địa điểm, sự kiện, suất diễn và hạng vé; công bố danh mục.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Tìm ticketType cùng owner event.
2. CloseEarly.
3. Save.
4. Trả status Closed; hold mới phải kiểm tra trạng thái này.

**Ngoại lệ và quy tắc**

- Closed idempotent tại domain; ticketType thuộc event của actor; đóng bán không làm mất vé đã Paid.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: id: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

Thành công trả envelope chứa [TicketTypeDto](02-ky-thuat.md#schema-tickettypedto), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [TicketTypesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/TicketTypesController.cs:84) — `public async Task<ActionResult<ApiResponse<TicketTypeDto>>> CloseTicketType( Guid id, [FromServices] CloseTicketTypeCommandHandler handler, CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="CATALOG-007"></a>
## CATALOG-007 — Tạo suất diễn

**Trạng thái hiện tại:** [ĐÃ TRIỂN KHAI — acceptance evidence].

**User story.** Với vai trò khách và ban tổ chức, tôi cần tạo suất diễn để quản lý địa điểm, sự kiện, suất diễn và hạng vé; công bố danh mục.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Resolve actor.
2. Tải event của actor.
3. Event.AddShow kiểm tra trạng thái và thời gian.
4. Lưu event aggregate.
5. Trả ShowDto.

**Ngoại lệ và quy tắc**

- EndAt>StartAt và khoảng show nằm hoàn toàn trong Event.StartAt..EndAt; ownership và Draft phải được kiểm tra server.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: eventId: uuid/string theo route constraint Body/query model: [CreateShowRequest](02-ky-thuat.md#schema-createshowrequest)

**Dữ liệu ra**

Thành công trả envelope chứa [ShowDto](02-ky-thuat.md#schema-showdto), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [ShowsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/ShowsController.cs:36) — `public async Task<ActionResult<ApiResponse<ShowDto>>> CreateShow( Guid eventId, [FromBody] CreateShowRequest request, [FromServices] CreateShowCommandHandler handler, CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="CATALOG-008"></a>
## CATALOG-008 — Hủy suất diễn

**Trạng thái hiện tại:** [ĐÃ TRIỂN KHAI — acceptance evidence].

**User story.** Với vai trò khách và ban tổ chức, tôi cần hủy suất diễn để quản lý địa điểm, sự kiện, suất diễn và hạng vé; công bố danh mục.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Tải aggregate sở hữu show.
2. Validate actor và trạng thái show.
3. Show.Cancel.
4. Save.
5. Trả ShowDto.

**Ngoại lệ và quy tắc**

- Completed/Cancelled reject409; phải thuộc organizer; không tự sửa order/payment.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: showId: uuid/string theo route constraint Body/query model: [CancelShowRequest](02-ky-thuat.md#schema-cancelshowrequest)

**Dữ liệu ra**

Thành công trả envelope chứa [ShowDto](02-ky-thuat.md#schema-showdto), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [ShowsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/ShowsController.cs:55) — `public async Task<ActionResult<ApiResponse<ShowDto>>> CancelShow( Guid showId, [FromBody] CancelShowRequest request, [FromServices] CancelShowCommandHandler handler, CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="CATALOG-009"></a>
## CATALOG-009 — Liệt kê sự kiện công khai

**Trạng thái hiện tại:** [ĐÃ TRIỂN KHAI — acceptance evidence].

**User story.** Với vai trò khách và ban tổ chức, tôi cần liệt kê sự kiện công khai để quản lý địa điểm, sự kiện, suất diễn và hạng vé; công bố danh mục.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Actor yêu cầu liệt kê sự kiện công khai với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua queries.GetPublicEventsAsync; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

**Ngoại lệ và quy tắc**

- PublicEventQueries dùng EventDto chung; CatalogDtoMapper.ToDto đưa BankName/BankAccountNumber/BankAccountHolder/BankBranch vào response public.

**Dữ liệu vào**

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

Thành công trả envelope chứa [EventDto](02-ky-thuat.md#schema-eventdto), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [EventsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:41) — `public async Task<ActionResult<ApiResponse<List<EventDto>>>> GetPublicEvents( [FromServices] PublicEventQueries queries, CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="CATALOG-010"></a>
## CATALOG-010 — Xem sự kiện công khai

**Trạng thái hiện tại:** [ĐÃ TRIỂN KHAI — acceptance evidence].

**User story.** Với vai trò khách và ban tổ chức, tôi cần xem sự kiện công khai để quản lý địa điểm, sự kiện, suất diễn và hạng vé; công bố danh mục.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Actor yêu cầu xem sự kiện công khai với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua queries.GetPublicEventAsync; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

**Ngoại lệ và quy tắc**

- PublicEventQueries dùng EventDto chung; CatalogDtoMapper.ToDto đưa BankName/BankAccountNumber/BankAccountHolder/BankBranch vào response public.

**Dữ liệu vào**

Route: id: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

Thành công trả envelope chứa [EventDto](02-ky-thuat.md#schema-eventdto), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [EventsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:54) — `public async Task<ActionResult<ApiResponse<EventDto>>> GetPublicEvent( Guid id, [FromServices] PublicEventQueries queries, CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="CATALOG-011"></a>
## CATALOG-011 — Liệt kê sự kiện của organizer

**Trạng thái hiện tại:** [ĐÃ TRIỂN KHAI — acceptance evidence].

**User story.** Với vai trò khách và ban tổ chức, tôi cần liệt kê sự kiện của organizer để quản lý địa điểm, sự kiện, suất diễn và hạng vé; công bố danh mục.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Actor yêu cầu liệt kê sự kiện của organizer với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua queries.GetMyEventsAsync; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

**Ngoại lệ và quy tắc**

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

Thành công trả envelope chứa [EventDto](02-ky-thuat.md#schema-eventdto), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [EventsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:73) — `public async Task<ActionResult<ApiResponse<List<EventDto>>>> GetMyEvents( [FromServices] OrganizerEventQueries queries, CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="CATALOG-012"></a>
## CATALOG-012 — Xem bản nháp của organizer

**Trạng thái hiện tại:** [ĐÃ TRIỂN KHAI — acceptance evidence].

**User story.** Với vai trò khách và ban tổ chức, tôi cần xem bản nháp của organizer để quản lý địa điểm, sự kiện, suất diễn và hạng vé; công bố danh mục.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Actor yêu cầu xem bản nháp của organizer với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua queries.GetMyEventAsync; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

**Ngoại lệ và quy tắc**

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: id: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

Thành công trả envelope chứa [EventDto](02-ky-thuat.md#schema-eventdto), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [EventsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:89) — `public async Task<ActionResult<ApiResponse<EventDto>>> GetMyEvent( Guid id, [FromServices] OrganizerEventQueries queries, CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="CATALOG-013"></a>
## CATALOG-013 — Tạo sự kiện nháp

**Trạng thái hiện tại:** [ĐÃ TRIỂN KHAI — acceptance evidence].

**User story.** Với vai trò khách và ban tổ chức, tôi cần tạo sự kiện nháp để quản lý địa điểm, sự kiện, suất diễn và hạng vé; công bố danh mục.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Resolve actor.
2. Kiểm tra banner qua IMediaReader và venue qua repository.
3. Event.Create ở Draft.
4. AddEventAsync.
5. AttachOwnerAsync cho banner.
6. Trả EventDto.

**Ngoại lệ và quy tắc**

- Title không rỗng, EndAt>StartAt; Offline cần venue thật; BannerMediaId phải Ready/OwnerModule Catalog; actor là organizerId từ session.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Body/query model: [CreateEventRequest](02-ky-thuat.md#schema-createeventrequest)

**Dữ liệu ra**

Thành công trả envelope chứa [EventDto](02-ky-thuat.md#schema-eventdto), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [EventsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:106) — `public async Task<ActionResult<ApiResponse<EventDto>>> CreateEvent( [FromBody] CreateEventRequest request, [FromServices] CreateEventCommandHandler handler, CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="CATALOG-014"></a>
## CATALOG-014 — Sửa sự kiện nháp

**Trạng thái hiện tại:** [ĐÃ TRIỂN KHAI — acceptance evidence].

**User story.** Với vai trò khách và ban tổ chức, tôi cần sửa sự kiện nháp để quản lý địa điểm, sự kiện, suất diễn và hạng vé; công bố danh mục.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Resolve actor.
2. Tải event owner.
3. Validate banner/venue và trạng thái Draft.
4. Update thông tin event.
5. SaveChangesAsync.
6. Trả DTO.

**Ngoại lệ và quy tắc**

- Chỉ Draft; ownership theo organizerId; Title và lịch hợp lệ; Offline cần venue; không có update shows/ticket metadata từ endpoint này.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: id: uuid/string theo route constraint Body/query model: [UpdateEventRequest](02-ky-thuat.md#schema-updateeventrequest)

**Dữ liệu ra**

Thành công trả envelope chứa [EventDto](02-ky-thuat.md#schema-eventdto), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [EventsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:133) — `public async Task<ActionResult<ApiResponse<EventDto>>> UpdateEvent( Guid id, [FromBody] UpdateEventRequest request, [FromServices] UpdateEventCommandHandler handler, CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="CATALOG-015"></a>
## CATALOG-015 — Gửi duyệt và tự động publish

**Trạng thái hiện tại:** [ĐÃ TRIỂN KHAI — acceptance evidence].

**User story.** Với vai trò khách và ban tổ chức, tôi cần gửi duyệt và tự động publish để quản lý địa điểm, sự kiện, suất diễn và hạng vé; công bố danh mục.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Tải event owner.
2. Reject đã Published.
3. SubmitForReview theo cấu hình.
4. Save event.
5. Nếu Published tạo catalog.event.published.
6. Ghi outbox.
7. Trả status thực.

**Ngoại lệ và quy tắc**

- Banner tồn tại; >=1show; mỗi show>=1ticketType; mọi capacity>0; AutoApproveEvents là cấu hình server. Published gửi lại trả409.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- SaveChangesAsync hoàn tất trước PublishIntegrationEventAsync; sự kiện có thể Published mà không có outbox khi bước ghi message lỗi.

**Dữ liệu vào**

Route: id: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

Thành công trả envelope chứa [EventDto](02-ky-thuat.md#schema-eventdto), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [EventsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:161) — `public async Task<ActionResult<ApiResponse<EventDto>>> SubmitEvent( Guid id, [FromServices] SubmitEventCommandHandler handler, CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="CATALOG-016"></a>
## CATALOG-016 — Hủy sự kiện

**Trạng thái hiện tại:** [ĐÃ TRIỂN KHAI — acceptance evidence].

**User story.** Với vai trò khách và ban tổ chức, tôi cần hủy sự kiện để quản lý địa điểm, sự kiện, suất diễn và hạng vé; công bố danh mục.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Tải event owner.
2. Validate transition.
3. Event.Cancel với reason.
4. Save và trả EventDto.
5. Gói fulfillment sau phải xử lý payment/tickets liên quan.

**Ngoại lệ và quy tắc**

- Reason bắt buộc ở request; Completed/Cancelled không hủy tiếp; không đồng nghĩa refund đã hoàn tất.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: id: uuid/string theo route constraint Body/query model: [CancelEventRequest](02-ky-thuat.md#schema-canceleventrequest)

**Dữ liệu ra**

Thành công trả envelope chứa [EventDto](02-ky-thuat.md#schema-eventdto), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [EventsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Api/Controllers/EventsController.cs:179) — `public async Task<ActionResult<ApiResponse<EventDto>>> CancelEvent( Guid id, [FromBody] CancelEventRequest request, [FromServices] CancelEventCommandHandler handler, CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="CATALOG-017"></a>
## CATALOG-017 — Duyệt hoặc từ chối event thủ công

**Trạng thái hiện tại:** [ĐÃ TRIỂN KHAI — runtime smoke evidence].

**User story.** Với vai trò khách và ban tổ chức, tôi cần duyệt hoặc từ chối event thủ công để quản lý địa điểm, sự kiện, suất diễn và hạng vé; công bố danh mục.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Admin có quyền review đọc PendingReview.
2. Validate show/hạng vé/media/map.
3. Approve chuyển Published và ghi outbox atomic; reject về Draft với reason.
4. Audit quyết định và trả event.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- AutoApproveEvents=false đưa PendingReview nhưng không có endpoint approve/reject.

**Dữ liệu vào**

decision:Approve|Reject; reason:string 1..1000 cho Reject; expectedVersion:string.

**Dữ liệu ra**

200 EventDto;400/403/404/409/422.

**Đối chiếu nguồn.** Production chưa có đường xử lý hoàn chỉnh. Luồng chuẩn và contract là đặc tả mục tiêu; tệp được dẫn là điểm tích hợp dự kiến hoặc mô hình nền. Nguồn chính: [SubmitEventCommandHandler.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Application/Commands/SubmitEventCommandHandler.cs:1) — `Task<EventDto> ReviewEventAsync(Guid id, ReviewDecision decision, string reason, Guid actorId, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="CATALOG-018"></a>
## CATALOG-018 — Tự cập nhật trạng thái suất diễn

**Trạng thái hiện tại:** [ĐÃ TRIỂN KHAI — acceptance evidence].

**User story.** Với vai trò khách và ban tổ chức, tôi cần tự cập nhật trạng thái suất diễn để quản lý địa điểm, sự kiện, suất diễn và hạng vé; công bố danh mục.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Worker quét show theo UTC.
2. Scheduled đến giờ thành Ongoing.
3. Kết thúc thành Completed.
4. Lưu thay đổi.
5. Lặp theo interval cấu hình.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Worker có trong production; chưa chứng minh đồng bộ ngừng bán với hold/payment đang xử lý.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [ShowStatusWorker.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Infrastructure/Workers/ShowStatusWorker.cs:37) — `protected override async Task ExecuteAsync(CancellationToken stoppingToken)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="CATALOG-019"></a>
## CATALOG-019 — Đóng/mở bán hạng vé theo thời gian

**Trạng thái hiện tại:** [ĐÃ TRIỂN KHAI — acceptance evidence].

**User story.** Với vai trò khách và ban tổ chức, tôi cần đóng/mở bán hạng vé theo thời gian để quản lý địa điểm, sự kiện, suất diễn và hạng vé; công bố danh mục.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Quét Scheduled có SaleStartAt<=UTCnow.
2. Chuyển OnSale; quét OnSale có SaleEndAt<=UTCnow và chuyển Closed.
3. SaveChanges khi có chuyển trạng thái; Booking kiểm tra thời gian trực tiếp khi tạo hold.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Worker poll60giây và dùng app time, không đủ để khóa sale window chính xác; handler hold chưa so SalesStartAt/SalesEndAt.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [ShowStatusWorker.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Infrastructure/Workers/ShowStatusWorker.cs:55) — `private async Task ProcessAsync(CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="CATALOG-020"></a>
## CATALOG-020 — Hoàn tất event khi mọi show kết thúc

**Trạng thái hiện tại:** [ĐÃ TRIỂN KHAI — acceptance evidence].

**User story.** Với vai trò khách và ban tổ chức, tôi cần hoàn tất event khi mọi show kết thúc để quản lý địa điểm, sự kiện, suất diễn và hạng vé; công bố danh mục.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Tìm Published events.
2. Xác định mọi show Completed hoặc Cancelled.
3. MarkCompleted cho event.
4. Lưu khi có event thay đổi dù không có show/ticket chuyển trạng thái trong tick.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- SaveChangesAsync chỉ chạy nếu toOngoing/toCompleted/toOnSale/toClosed có phần tử; event chỉ MarkCompleted trong tick riêng có thể không được lưu.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [ShowStatusWorker.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Infrastructure/Workers/ShowStatusWorker.cs:55) — `private async Task ProcessAsync(CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.
