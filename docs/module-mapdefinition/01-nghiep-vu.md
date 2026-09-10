# MapDefinition — nghiệp vụ

> Phạm vi: chỉ đối chiếu mã nguồn trong `production/` tại commit `ebf425424117de0351df03be4ae81bc877f469ce`. Tài liệu ngoài production chỉ là nguồn yêu cầu hoặc lịch sử. Không có build/test/runtime được chạy trong đợt audit tĩnh này.

## Mục tiêu và ranh giới

**Actor:** Ban tổ chức và khách xem sơ đồ

**Mục tiêu:** Lưu hình học venue, khu vực, hàng và định nghĩa ghế ổn định.

**Phụ thuộc:** CatalogVenueId là tham chiếu nghiệp vụ; Identity kiểm tra quyền; Catalog/Inventory đọc capacity/layout; Media lưu ảnh nền.

**Rủi ro chi phối:** Chưa có kiểm tra chủ sở hữu venue và version bất biến cho show đã publish.

**Kết luận production-ready:** Chưa. Nhóm này còn 2 chức năng P0 và 1 chức năng chưa triển khai; phải đóng các gate trong tài liệu triển khai và gắn bằng chứng runtime hiện tại trước go-live.

## Danh mục chức năng

| ID | Chức năng | Ưu tiên | Trạng thái nguồn |
|---|---|---:|---|
| [MAPDEFINITION-001](#MAPDEFINITION-001) | Đọc sơ đồ venue | P2 | ĐÃ TRIỂN KHAI CODE; chờ staging acceptance |
| [MAPDEFINITION-002](#MAPDEFINITION-002) | Lưu sơ đồ venue | P0 | ĐÃ TRIỂN KHAI CODE; chờ staging acceptance |
| [MAPDEFINITION-003](#MAPDEFINITION-003) | Đọc capacity cho Catalog | P1 | ĐÃ TRIỂN KHAI CODE; chờ staging acceptance |
| [MAPDEFINITION-004](#MAPDEFINITION-004) | Version sơ đồ bất biến cho published show | P0 | ĐÃ TRIỂN KHAI GUARD; chưa có snapshot version |

<a id="MAPDEFINITION-001"></a>
## MAPDEFINITION-001 — Đọc sơ đồ venue

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò ban tổ chức và khách xem sơ đồ, tôi cần đọc sơ đồ venue để lưu hình học venue, khu vực, hàng và định nghĩa ghế ổn định.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Đọc ảnh nền mới nhất theo CreatedAt.
2. Lấy section IDs của venue.
3. Load rows/seats có sort.
4. Trả DTO hình học không chứa giá/tồn kho.

**Ngoại lệ và quy tắc**

- Map rỗng cả ảnh và section trả404; type wire0=Ga,1=Seated; points là mảng tọa độ phẳng; updatedAt hiện trảnull.
- 404 khi tài nguyên không tồn tại hoặc không thuộc phạm vi actor.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: venueId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

Thành công trả envelope chứa [VenueMapDto](02-ky-thuat.md#schema-venuemapdto), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [VenueMapsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.MapDefinition/Api/Controllers/VenueMapsController.cs:39) — `public async Task<ActionResult<ApiResponse<VenueMapDto>>> GetVenueMap( Guid venueId, [FromServices] VenueMapService service, CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="MAPDEFINITION-002"></a>
## MAPDEFINITION-002 — Lưu sơ đồ venue

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò ban tổ chức và khách xem sơ đồ, tôi cần lưu sơ đồ venue để lưu hình học venue, khu vực, hàng và định nghĩa ghế ổn định.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Validate payload.
2. Cập nhật ảnh/rotation.
3. Match section theo ID hoặc tên.
4. Match rows và seats stable ID.
5. Xóa phần không còn trong replace-all.
6. SaveChangesAsync.
7. Reload full DTO.

**Ngoại lệ và quy tắc**

- 1..100sections; name1..200 không trùng; seated<=200rows, mỗi row<=200seats; RowLabel<=50; SeatNumber1..50 duy nhất trong row; GA capacity0..100000; points rỗng hoặc>=3đỉnh, chẵn và finite, |tọa độ|<=100000; rotation normalize0/90/180/270.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- PUT kiểm tra owner qua Catalog scope contract và trả 404/403; venue đã có event Published bị chặn 409. Resolve section theo ID/tên trước stale-delete để giữ stable ID; section đang được TicketType tham chiếu không được xóa và trả 409.

**Dữ liệu vào**

Route: venueId: uuid/string theo route constraint Body/query model: [SaveVenueMapRequest](02-ky-thuat.md#schema-savevenuemaprequest)

**Dữ liệu ra**

Thành công trả envelope chứa [SaveVenueMapResult](02-ky-thuat.md#schema-savevenuemapresult), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [VenueMapsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.MapDefinition/Api/Controllers/VenueMapsController.cs:61) — `public async Task<ActionResult<ApiResponse<SaveVenueMapResult>>> SaveVenueMap( Guid venueId, [FromBody] SaveVenueMapRequest request, [FromServices] VenueMapService service, CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="MAPDEFINITION-003"></a>
## MAPDEFINITION-003 — Đọc capacity cho Catalog

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò ban tổ chức và khách xem sơ đồ, tôi cần đọc capacity cho catalog để lưu hình học venue, khu vực, hàng và định nghĩa ghế ổn định.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Đọc section theo ID.
2. GA trả GaCapacity.
3. Seated đếm seat active.
4. Section thiếu trả null để Catalog reject.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Reader DB đã thay config cứng khi có Postgres; chưa có model version bất biến để định danh capacity tại thời điểm publish.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [DbSeatMapReader.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.MapDefinition/Infrastructure/Services/DbSeatMapReader.cs:22) — `public async Task<int?> GetSectionCapacityAsync( Guid sectionId, CancellationToken cancellationToken = default)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="MAPDEFINITION-004"></a>
## MAPDEFINITION-004 — Version sơ đồ bất biến cho published show

**Trạng thái:** [CHƯA TRIỂN KHAI].

**User story.** Với vai trò ban tổ chức và khách xem sơ đồ, tôi cần version sơ đồ bất biến cho published show để lưu hình học venue, khu vực, hàng và định nghĩa ghế ổn định.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Validate quyền venue và draft map.
2. Tạo version snapshot có ID/schemaVersion.
3. Validate unique labels và liên kết ticket type.
4. Gắn show vào version trong transaction publish.
5. Mọi thay đổi sau đó tạo version mới; show cũ giữ snapshot.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Chưa có MapVersion/Show.MapVersionId; thay vào đó PUT bị khóa sau khi venue có event Published. Snapshot version là phần mở rộng cần làm trước khi cần chỉnh map sau publish.

**Dữ liệu vào**

venueId UUID; expectedVersion string concurrency token; actor server.

**Dữ liệu ra**

201 {versionId,venueId,schemaVersion:1,publishedAt};403/404/409/422.

**Đối chiếu nguồn.** Production chưa có đường xử lý hoàn chỉnh. Luồng chuẩn và contract là đặc tả mục tiêu; tệp được dẫn là điểm tích hợp dự kiến hoặc mô hình nền. Nguồn chính: [MapDefinitionModuleExtensions.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.MapDefinition/MapDefinitionModuleExtensions.cs:1) — `Task<MapVersionView> PublishMapVersionAsync(Guid venueId, Guid actorId, string expectedVersion, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.
