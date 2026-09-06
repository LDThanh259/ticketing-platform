# Notification — nghiệp vụ

> Phạm vi: chỉ đối chiếu mã nguồn trong `production/` tại commit `ebf425424117de0351df03be4ae81bc877f469ce`. Tài liệu ngoài production chỉ là nguồn yêu cầu hoặc lịch sử. Không có build/test/runtime được chạy trong đợt audit tĩnh này.

## Mục tiêu và ranh giới

**Actor:** Người nhận và quản trị nội dung thông báo

**Mục tiêu:** Thông báo in-app, email, push và lịch gửi; quản lý mẫu và lựa chọn nhận.

**Phụ thuộc:** Brevo, Firebase FCM, Telegram simulation, RabbitMQ, SignalR, PostgreSQL, Identity.

**Rủi ro chi phối:** Quyền quản trị template chỉ yêu cầu đăng nhập; worker lịch không claim atomic; SMS là mô phỏng.

**Kết luận production-ready:** Chưa. Nhóm này còn 9 chức năng P0 và 1 chức năng chưa triển khai; phải đóng các gate trong tài liệu triển khai và gắn bằng chứng runtime hiện tại trước go-live.

## Danh mục chức năng

| ID | Chức năng | Ưu tiên | Trạng thái nguồn |
|---|---|---:|---|
| [NOTIFICATION-001](#NOTIFICATION-001) | Liệt kê template | P0 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NOTIFICATION-002](#NOTIFICATION-002) | Xem template theo ID | P0 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NOTIFICATION-003](#NOTIFICATION-003) | Xem template theo mã | P0 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NOTIFICATION-004](#NOTIFICATION-004) | Tạo template | P0 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NOTIFICATION-005](#NOTIFICATION-005) | Cập nhật template | P0 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NOTIFICATION-006](#NOTIFICATION-006) | Liệt kê phiên bản template | P0 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NOTIFICATION-007](#NOTIFICATION-007) | Xem phiên bản template | P0 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NOTIFICATION-008](#NOTIFICATION-008) | Thêm phiên bản template | P0 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NOTIFICATION-009](#NOTIFICATION-009) | Gửi thông báo SignalR nội bộ | P0 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NOTIFICATION-010](#NOTIFICATION-010) | Đọc lựa chọn nhận thông báo | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NOTIFICATION-011](#NOTIFICATION-011) | Lưu lựa chọn nhận thông báo | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NOTIFICATION-012](#NOTIFICATION-012) | Tạo và gửi thông báo | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NOTIFICATION-013](#NOTIFICATION-013) | Xem trước thông báo | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NOTIFICATION-014](#NOTIFICATION-014) | Lên lịch thông báo | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NOTIFICATION-015](#NOTIFICATION-015) | Hủy lịch thông báo | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NOTIFICATION-016](#NOTIFICATION-016) | Liệt kê thông báo cá nhân | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NOTIFICATION-017](#NOTIFICATION-017) | Đánh dấu đã đọc | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NOTIFICATION-018](#NOTIFICATION-018) | Thống kê thông báo cá nhân | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NOTIFICATION-019](#NOTIFICATION-019) | Tìm và lọc thông báo | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NOTIFICATION-020](#NOTIFICATION-020) | Đếm thông báo chưa đọc | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NOTIFICATION-021](#NOTIFICATION-021) | Đăng ký token thiết bị | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NOTIFICATION-022](#NOTIFICATION-022) | Vô hiệu hóa token thiết bị | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NOTIFICATION-023](#NOTIFICATION-023) | Liệt kê token thiết bị | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NOTIFICATION-024](#NOTIFICATION-024) | Gửi email qua Brevo | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NOTIFICATION-025](#NOTIFICATION-025) | Gửi SMS thực | P2 | CHƯA TRIỂN KHAI |
| [NOTIFICATION-026](#NOTIFICATION-026) | Gửi push FCM và vô hiệu token lỗi | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NOTIFICATION-027](#NOTIFICATION-027) | Worker gửi thông báo theo lịch | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NOTIFICATION-028](#NOTIFICATION-028) | Tiếp nhận generic notification qua RabbitMQ | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |

<a id="NOTIFICATION-001"></a>
## NOTIFICATION-001 — Liệt kê template

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người nhận và quản trị nội dung thông báo, tôi cần liệt kê template để thông báo in-app, email, push và lịch gửi; quản lý mẫu và lựa chọn nhận.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Actor yêu cầu liệt kê template với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua GetAll; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

**Ngoại lệ và quy tắc**

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Mọi API template chỉ có [Authorize], chưa có permission quản trị template.

**Dữ liệu vào**

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

Thành công trả envelope chứa [TemplateDto](02-ky-thuat.md#schema-templatedto), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [TemplatesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:30) — `public async Task<ActionResult<ApiResponse<List<TemplateDto>>>> GetAll(CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NOTIFICATION-002"></a>
## NOTIFICATION-002 — Xem template theo ID

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người nhận và quản trị nội dung thông báo, tôi cần xem template theo id để thông báo in-app, email, push và lịch gửi; quản lý mẫu và lựa chọn nhận.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Actor yêu cầu xem template theo id với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua GetById; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

**Ngoại lệ và quy tắc**

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 404 khi tài nguyên không tồn tại hoặc không thuộc phạm vi actor.
- Mọi API template chỉ có [Authorize], chưa có permission quản trị template.

**Dữ liệu vào**

Route: id: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

Thành công trả envelope chứa [TemplateDetailDto](02-ky-thuat.md#schema-templatedetaildto), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [TemplatesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:55) — `public async Task<ActionResult<ApiResponse<TemplateDetailDto>>> GetById(Guid id, CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NOTIFICATION-003"></a>
## NOTIFICATION-003 — Xem template theo mã

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người nhận và quản trị nội dung thông báo, tôi cần xem template theo mã để thông báo in-app, email, push và lịch gửi; quản lý mẫu và lựa chọn nhận.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Actor yêu cầu xem template theo mã với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua GetByCode; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

**Ngoại lệ và quy tắc**

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 404 khi tài nguyên không tồn tại hoặc không thuộc phạm vi actor.
- Mọi API template chỉ có [Authorize], chưa có permission quản trị template.

**Dữ liệu vào**

Route: code: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

Thành công trả envelope chứa [TemplateDetailDto](02-ky-thuat.md#schema-templatedetaildto), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [TemplatesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:74) — `public async Task<ActionResult<ApiResponse<TemplateDetailDto>>> GetByCode(string code, CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NOTIFICATION-004"></a>
## NOTIFICATION-004 — Tạo template

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người nhận và quản trị nội dung thông báo, tôi cần tạo template để thông báo in-app, email, push và lịch gửi; quản lý mẫu và lựa chọn nhận.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Actor gửi yêu cầu tạo template cùng dữ liệu bắt buộc.
2. Máy chủ xác minh phiên/quyền và validate schema trước khi thay đổi dữ liệu.
3. Thực hiện NotificationTemplates.AnyAsync, NotificationTemplate.Create, template.UpdateChannelConfig, NotificationTemplates.Add, _context.SaveChangesAsync, theo quy tắc chức năng ở dưới.
4. Lưu thay đổi; chỉ xác nhận thành công sau khi trạng thái cần lưu đã hoàn tất, ghi audit cho thao tác đặc quyền.

**Ngoại lệ và quy tắc**

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- 409 khi trạng thái hoặc phiên bản xung đột.
- Mọi API template chỉ có [Authorize], chưa có permission quản trị template.

**Dữ liệu vào**

Body/query model: [CreateTemplateRequest](02-ky-thuat.md#schema-createtemplaterequest)

**Dữ liệu ra**

Thành công trả envelope chứa [TemplateDto](02-ky-thuat.md#schema-templatedto), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [TemplatesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:93) — `public async Task<ActionResult<ApiResponse<TemplateDto>>> Create( [FromBody] CreateTemplateRequest request, CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NOTIFICATION-005"></a>
## NOTIFICATION-005 — Cập nhật template

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người nhận và quản trị nội dung thông báo, tôi cần cập nhật template để thông báo in-app, email, push và lịch gửi; quản lý mẫu và lựa chọn nhận.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Actor gửi yêu cầu cập nhật template cùng dữ liệu bắt buộc.
2. Máy chủ xác minh phiên/quyền và validate schema trước khi thay đổi dữ liệu.
3. Thực hiện NotificationTemplates.FindAsync, template.UpdateChannelConfig, _context.SaveChangesAsync, theo quy tắc chức năng ở dưới.
4. Lưu thay đổi; chỉ xác nhận thành công sau khi trạng thái cần lưu đã hoàn tất, ghi audit cho thao tác đặc quyền.

**Ngoại lệ và quy tắc**

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- 404 khi tài nguyên không tồn tại hoặc không thuộc phạm vi actor.
- Mọi API template chỉ có [Authorize], chưa có permission quản trị template.

**Dữ liệu vào**

Route: id: uuid/string theo route constraint Body/query model: [UpdateTemplateRequest](02-ky-thuat.md#schema-updatetemplaterequest)

**Dữ liệu ra**

Thành công trả envelope chứa [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [TemplatesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:129) — `public async Task<ActionResult<ApiResponse<bool>>> Update( Guid id, [FromBody] UpdateTemplateRequest request, CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NOTIFICATION-006"></a>
## NOTIFICATION-006 — Liệt kê phiên bản template

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người nhận và quản trị nội dung thông báo, tôi cần liệt kê phiên bản template để thông báo in-app, email, push và lịch gửi; quản lý mẫu và lựa chọn nhận.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Actor yêu cầu liệt kê phiên bản template với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua GetVersions; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

**Ngoại lệ và quy tắc**

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Mọi API template chỉ có [Authorize], chưa có permission quản trị template.

**Dữ liệu vào**

Route: id: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

Thành công trả envelope chứa [TemplateVersionDto](02-ky-thuat.md#schema-templateversiondto), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [TemplatesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:148) — `public async Task<ActionResult<ApiResponse<List<TemplateVersionDto>>>> GetVersions(Guid id, CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NOTIFICATION-007"></a>
## NOTIFICATION-007 — Xem phiên bản template

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người nhận và quản trị nội dung thông báo, tôi cần xem phiên bản template để thông báo in-app, email, push và lịch gửi; quản lý mẫu và lựa chọn nhận.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Actor yêu cầu xem phiên bản template với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua GetVersion; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

**Ngoại lệ và quy tắc**

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 404 khi tài nguyên không tồn tại hoặc không thuộc phạm vi actor.
- Mọi API template chỉ có [Authorize], chưa có permission quản trị template.

**Dữ liệu vào**

Route: id: uuid/string theo route constraint; versionId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

Thành công trả envelope chứa [TemplateVersionDto](02-ky-thuat.md#schema-templateversiondto), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [TemplatesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:164) — `public async Task<ActionResult<ApiResponse<TemplateVersionDto>>> GetVersion( Guid id, Guid versionId, CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NOTIFICATION-008"></a>
## NOTIFICATION-008 — Thêm phiên bản template

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người nhận và quản trị nội dung thông báo, tôi cần thêm phiên bản template để thông báo in-app, email, push và lịch gửi; quản lý mẫu và lựa chọn nhận.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Kiểm tra template tồn tại.
2. Đọc Max(version).
3. Tạo snapshot nội dung version mới.
4. Save version.
5. Update parent.CurrentVersion.
6. Trả201 version.

**Ngoại lệ và quy tắc**

- Version tăng1 theo parent; language defaultvi; Variables danh sách placeholder; cần unique(templateId,version) và transaction parent.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- 404 khi tài nguyên không tồn tại hoặc không thuộc phạm vi actor.
- Mọi API template chỉ có [Authorize], chưa có permission quản trị template. Max(version)+1 và cập nhật CurrentVersion ở hai lần ghi, có race và trạng thái nửa chừng.

**Dữ liệu vào**

Route: id: uuid/string theo route constraint Body/query model: [CreateTemplateVersionRequest](02-ky-thuat.md#schema-createtemplateversionrequest)

**Dữ liệu ra**

Thành công trả envelope chứa [TemplateVersionDto](02-ky-thuat.md#schema-templateversiondto), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [TemplatesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/TemplatesController.cs:183) — `public async Task<ActionResult<ApiResponse<TemplateVersionDto>>> AddVersion( Guid id, [FromBody] CreateTemplateVersionRequest request, CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NOTIFICATION-009"></a>
## NOTIFICATION-009 — Gửi thông báo SignalR nội bộ

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người nhận và quản trị nội dung thông báo, tôi cần gửi thông báo signalr nội bộ để thông báo in-app, email, push và lịch gửi; quản lý mẫu và lựa chọn nhận.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác minh service caller.
2. Validate target/payload.
3. SendNotificationToUserAsync.
4. Trả delivery accepted, không hứa client đã nhận.

**Ngoại lệ và quy tắc**

- Đích service identity riêng; request.UserId là target; payload phải có schema và giới hạn kích thước, không chấp nhận mọi authenticated user.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- [Authorize] cho phép user đã đăng nhập gửi payload tới UserId tùy ý trên /api/internal/signalr/send.

**Dữ liệu vào**

Body/query model: [InternalNotificationRequest](02-ky-thuat.md#schema-internalnotificationrequest)

**Dữ liệu ra**

Thành công trả envelope chứa [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [SignalRInternalController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/SignalRInternalController.cs:30) — `public async Task<ActionResult<ApiResponse<bool>>> SendNotification([FromBody] InternalNotificationRequest request)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NOTIFICATION-010"></a>
## NOTIFICATION-010 — Đọc lựa chọn nhận thông báo

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người nhận và quản trị nội dung thông báo, tôi cần đọc lựa chọn nhận thông báo để thông báo in-app, email, push và lịch gửi; quản lý mẫu và lựa chọn nhận.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Resolve user.
2. Đọc/tạo preference cho mỗi type.
3. Map EnableApp/Web/Email.
4. Trả danh sách.

**Ngoại lệ và quy tắc**

- Lấy enum các NotificationType cho user; chưa có preference thì service tạo mặc định tất cả enabled.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

Thành công trả envelope chứa [NotificationPreferenceResponse](02-ky-thuat.md#schema-notificationpreferenceresponse), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [PreferencesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/PreferencesController.cs:35) — `public async Task<ActionResult<ApiResponse<List<NotificationPreferenceResponse>>>> GetPreferences()`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NOTIFICATION-011"></a>
## NOTIFICATION-011 — Lưu lựa chọn nhận thông báo

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người nhận và quản trị nội dung thông báo, tôi cần lưu lựa chọn nhận thông báo để thông báo in-app, email, push và lịch gửi; quản lý mẫu và lựa chọn nhận.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Resolve user.
2. Lấy hoặc tạo preference.
3. Apply từng trường có giá trị.
4. Save.
5. Trả true.

**Ngoại lệ và quy tắc**

- Các bool nullable nghĩa là giữ lựa chọn cũ; type hợp lệ; owner không lấy từ body.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Body/query model: [UpdatePreferenceRequest](02-ky-thuat.md#schema-updatepreferencerequest)

**Dữ liệu ra**

Thành công trả envelope chứa [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [PreferencesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/PreferencesController.cs:64) — `public async Task<ActionResult<ApiResponse<bool>>> UpdatePreference([FromBody] UpdatePreferenceRequest request)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NOTIFICATION-012"></a>
## NOTIFICATION-012 — Tạo và gửi thông báo

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người nhận và quản trị nội dung thông báo, tôi cần tạo và gửi thông báo để thông báo in-app, email, push và lịch gửi; quản lý mẫu và lựa chọn nhận.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Resolve actor.
2. Map attachments.
3. Render template hoặc fallback.
4. Create notification và Save.
5. Resolve kênh từ template/preference/user.
6. Dispatch và ghi log.
7. Trả NotificationResponse.

**Ngoại lệ và quy tắc**

- UserId từ session; TemplateCode/Data bắt buộc; template không thấy hiện dùng fallback in-app; priority mặc địnhNormal; expiry72giờ.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Lưu notification rồi dispatch trực tiếp; crash trước gửi hoặc trước log success có thể mất/gửi trùng.

**Dữ liệu vào**

Body/query model: [CreateNotificationRequest](02-ky-thuat.md#schema-createnotificationrequest)

**Dữ liệu ra**

Thành công trả envelope chứa [NotificationResponse](02-ky-thuat.md#schema-notificationresponse), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [NotificationsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationsController.cs:41) — `public async Task<ActionResult<ApiResponse<NotificationResponse>>> CreateNotification( [FromBody] CreateNotificationRequest request)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NOTIFICATION-013"></a>
## NOTIFICATION-013 — Xem trước thông báo

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người nhận và quản trị nội dung thông báo, tôi cần xem trước thông báo để thông báo in-app, email, push và lịch gửi; quản lý mẫu và lựa chọn nhận.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Tìm template theo code.
2. Render với Data.
3. Trả PushTitle/PushContent/EmailSubject/EmailBody/SmsContent.

**Ngoại lệ và quy tắc**

- Template tồn tại/active; không ghi notification và không gửi provider.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Body/query model: [PreviewNotificationRequest](02-ky-thuat.md#schema-previewnotificationrequest)

**Dữ liệu ra**

Thành công trả envelope chứa [NotificationPreview](02-ky-thuat.md#schema-notificationpreview), [PreviewNotificationRequest](02-ky-thuat.md#schema-previewnotificationrequest), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [NotificationsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationsController.cs:69) — `public async Task<ActionResult<ApiResponse<NotificationPreview>>> Preview( [FromBody] PreviewNotificationRequest request)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NOTIFICATION-014"></a>
## NOTIFICATION-014 — Lên lịch thông báo

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người nhận và quản trị nội dung thông báo, tôi cần lên lịch thông báo để thông báo in-app, email, push và lịch gửi; quản lý mẫu và lựa chọn nhận.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Resolve actor.
2. Validate thời gian và template.
3. Render snapshot.
4. Clone data và lưu action/payload/attachments.
5. Tạo ScheduledNotification.
6. Save.
7. Trả scheduleId.

**Ngoại lệ và quy tắc**

- ScheduledAt>UTCnow; template tồn tại/active; lưu content snapshot, timezoneUTC; retry budget model3.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Body/query model: [ScheduleNotificationRequest](02-ky-thuat.md#schema-schedulenotificationrequest)

**Dữ liệu ra**

Thành công trả envelope chứa [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [NotificationsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationsController.cs:80) — `public async Task<ActionResult<ApiResponse<Guid>>> ScheduleNotification( [FromBody] ScheduleNotificationRequest request)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NOTIFICATION-015"></a>
## NOTIFICATION-015 — Hủy lịch thông báo

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người nhận và quản trị nội dung thông báo, tôi cần hủy lịch thông báo để thông báo in-app, email, push và lịch gửi; quản lý mẫu và lựa chọn nhận.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Resolve actor.
2. Tìm schedule theoID/owner.
3. Cancel domain.
4. Save.
5. Trả true.

**Ngoại lệ và quy tắc**

- Chỉ schedule của actor; không thấy404; thao tác hủy không được thắng sau job đã gửi.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- 404 khi tài nguyên không tồn tại hoặc không thuộc phạm vi actor.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: scheduleId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

Thành công trả envelope chứa [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [NotificationsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationsController.cs:107) — `public async Task<ActionResult<ApiResponse<bool>>> CancelScheduled(Guid scheduleId)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NOTIFICATION-016"></a>
## NOTIFICATION-016 — Liệt kê thông báo cá nhân

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người nhận và quản trị nội dung thông báo, tôi cần liệt kê thông báo cá nhân để thông báo in-app, email, push và lịch gửi; quản lý mẫu và lựa chọn nhận.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Resolve actor.
2. Query owner và isRead.
3. Count/paging.
4. MapToResponse.
5. Trả PagedResult.

**Ngoại lệ và quy tắc**

- isRead optional; page1/pageSize20; owner predicate bắt buộc trước Count/ToList.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- pageSize nhận trực tiếp vào Take; page chưa được validate giới hạn trên và có nguy cơ overflow phép nhân.

**Dữ liệu vào**

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

Thành công trả envelope chứa [NotificationResponse](02-ky-thuat.md#schema-notificationresponse), [ApiResponse](02-ky-thuat.md#schema-apiresponse), [PagedResult](02-ky-thuat.md#schema-pagedresult); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [NotificationsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationsController.cs:129) — `public async Task<ActionResult<ApiResponse<PagedResult<NotificationResponse>>>> GetUserNotifications( [FromQuery] bool? isRead = null, [FromQuery] int page = 1, [FromQuery] int pageSize = 20)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NOTIFICATION-017"></a>
## NOTIFICATION-017 — Đánh dấu đã đọc

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người nhận và quản trị nội dung thông báo, tôi cần đánh dấu đã đọc để thông báo in-app, email, push và lịch gửi; quản lý mẫu và lựa chọn nhận.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Resolve actor.
2. Tải notification owner.
3. MarkAsRead.
4. Save.
5. NotifyNotificationReadAsync.
6. Trả true.

**Ngoại lệ và quy tắc**

- Tìm theo notificationId+UserId; không tồn tại404; marking read giữ actor scope; SignalR chỉ là đồng bộ UI.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- 404 khi tài nguyên không tồn tại hoặc không thuộc phạm vi actor.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: notificationId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

Thành công trả envelope chứa [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [NotificationsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationsController.cs:163) — `public async Task<ActionResult<ApiResponse<bool>>> MarkAsRead(Guid notificationId)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NOTIFICATION-018"></a>
## NOTIFICATION-018 — Thống kê thông báo cá nhân

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người nhận và quản trị nội dung thông báo, tôi cần thống kê thông báo cá nhân để thông báo in-app, email, push và lịch gửi; quản lý mẫu và lựa chọn nhận.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Resolve user.
2. Lọc owner.
3. Count theo trạng thái.
4. Group type và status.
5. Trả stats.

**Ngoại lệ và quy tắc**

- Đếm total,unread,sent,failed và group type/status; hiện nhiều query riêng không cùng snapshot.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

Thành công trả envelope chứa [NotificationStatsResponse](02-ky-thuat.md#schema-notificationstatsresponse), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [NotificationsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationsController.cs:186) — `public async Task<ActionResult<ApiResponse<NotificationStatsResponse>>> GetStats()`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NOTIFICATION-019"></a>
## NOTIFICATION-019 — Tìm và lọc thông báo

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người nhận và quản trị nội dung thông báo, tôi cần tìm và lọc thông báo để thông báo in-app, email, push và lịch gửi; quản lý mẫu và lựa chọn nhận.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Resolve actor.
2. Lọc owner.
3. Áp search/read/type.
4. Count.
5. Sort CreatedAt giảm dần,paging,projection.
6. Trả PagedResult.

**Ngoại lệ và quy tắc**

- search dùng PostgreSQL ILike trên push title/content; isRead và type optional; page mặc định1/pageSize20. Đích validate pageSize1..100.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- pageSize nhận trực tiếp vào Take; page chưa được validate giới hạn trên và có nguy cơ overflow phép nhân.

**Dữ liệu vào**

Body/query model: [NotificationQueryItem](02-ky-thuat.md#schema-notificationqueryitem)

**Dữ liệu ra**

Thành công trả envelope chứa [ApiResponse](02-ky-thuat.md#schema-apiresponse), [PagedResult](02-ky-thuat.md#schema-pagedresult); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [NotificationQueryController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationQueryController.cs:33) — `public async Task<ActionResult<ApiResponse<PagedResult<NotificationQueryItem>>>> GetNotifications( [FromQuery] string? search = null, [FromQuery] bool? isRead = null, [FromQuery] string? type = null, [FromQuery] int page = 1, [FromQuery] int pageSize = 20)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NOTIFICATION-020"></a>
## NOTIFICATION-020 — Đếm thông báo chưa đọc

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người nhận và quản trị nội dung thông báo, tôi cần đếm thông báo chưa đọc để thông báo in-app, email, push và lịch gửi; quản lý mẫu và lựa chọn nhận.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Resolve user.
2. CountAsync owner và !IsRead.
3. Trả số đếm.

**Ngoại lệ và quy tắc**

- Đếm chưa đọc theo owner; response int.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

Thành công trả envelope chứa [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [NotificationQueryController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/NotificationQueryController.cs:96) — `public async Task<ActionResult<ApiResponse<int>>> GetUnreadCount()`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NOTIFICATION-021"></a>
## NOTIFICATION-021 — Đăng ký token thiết bị

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người nhận và quản trị nội dung thông báo, tôi cần đăng ký token thiết bị để thông báo in-app, email, push và lịch gửi; quản lý mẫu và lựa chọn nhận.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Resolve user.
2. Tìm token.
3. Token của mình cập nhật lastUsed/reactivate; token mới Create.
4. Save.
5. Trả true.

**Ngoại lệ và quy tắc**

- Token là duy nhất; owner từ claims. Policy đích: token của user khác trả409, không tự gán/revive owner khác.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Khi token đã tồn tại, controller chỉ UpdateLastUsed/Reactivate; comment nói đổi owner nhưng không đổi UserId hoặc kiểm tra owner cũ.

**Dữ liệu vào**

Body/query model: [RegisterDeviceTokenRequest](02-ky-thuat.md#schema-registerdevicetokenrequest)

**Dữ liệu ra**

Thành công trả envelope chứa [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [DeviceTokensController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/DeviceTokensController.cs:36) — `public async Task<ActionResult<ApiResponse<bool>>> RegisterToken([FromBody] RegisterDeviceTokenRequest request)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NOTIFICATION-022"></a>
## NOTIFICATION-022 — Vô hiệu hóa token thiết bị

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người nhận và quản trị nội dung thông báo, tôi cần vô hiệu hóa token thiết bị để thông báo in-app, email, push và lịch gửi; quản lý mẫu và lựa chọn nhận.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Resolve user.
2. Tìm token theo token+UserId.
3. Deactivate và save.
4. Trả true.

**Ngoại lệ và quy tắc**

- Chỉ token thuộc user; không tồn tại trả404; soft deactivate.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- 404 khi tài nguyên không tồn tại hoặc không thuộc phạm vi actor.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: token: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

Thành công trả envelope chứa [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [DeviceTokensController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/DeviceTokensController.cs:80) — `public async Task<ActionResult<ApiResponse<bool>>> DeactivateToken(string token)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NOTIFICATION-023"></a>
## NOTIFICATION-023 — Liệt kê token thiết bị

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người nhận và quản trị nội dung thông báo, tôi cần liệt kê token thiết bị để thông báo in-app, email, push và lịch gửi; quản lý mẫu và lựa chọn nhận.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Resolve user.
2. Query active tokens AsNoTracking.
3. Project metadata.
4. Trả danh sách.

**Ngoại lệ và quy tắc**

- Lọc UserId và IsActive; trả Id,Token,DeviceType,Platform,AppVersion,LastUsedAt.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

Thành công trả envelope chứa [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [DeviceTokensController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Api/Controllers/DeviceTokensController.cs:106) — `public async Task<ActionResult<ApiResponse<List<object>>>> GetUserTokens()`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NOTIFICATION-024"></a>
## NOTIFICATION-024 — Gửi email qua Brevo

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người nhận và quản trị nội dung thông báo, tôi cần gửi email qua brevo để thông báo in-app, email, push và lịch gửi; quản lý mẫu và lựa chọn nhận.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Resolve email người nhận từ dữ liệu user.
2. Dựng request sender/to/subject/body.
3. Gắn API key từ cấu hình.
4. Gửi HTTP tới Brevo.
5. Chỉ ghi delivered/sent theo kết quả xác nhận.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Adapter tồn tại; delivery orchestration không có hàng đợi bền vững, snapshot audit không gửi email thật.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [EmailService.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Infrastructure/Email/EmailService.cs:26) — `public async Task SendEmailAsync(string to, string subject, string body, List<EmailAttachment>? attachments = null)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NOTIFICATION-025"></a>
## NOTIFICATION-025 — Gửi SMS thực

**Trạng thái:** [CHƯA TRIỂN KHAI].

**User story.** Với vai trò người nhận và quản trị nội dung thông báo, tôi cần gửi sms thực để thông báo in-app, email, push và lịch gửi; quản lý mẫu và lựa chọn nhận.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Kiểm tra số điện thoại/consent.
2. Tạo delivery có correlation.
3. Gửi provider SMS thật đã cấu hình.
4. Ghi kết quả hoặc thất bại để retry.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- SmsService chỉ mô phỏng bằng Telegram/log; không gửi SMS đến phoneNumber thực.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production chưa có đường xử lý hoàn chỉnh. Luồng chuẩn và contract là đặc tả mục tiêu; tệp được dẫn là điểm tích hợp dự kiến hoặc mô hình nền. Nguồn chính: [SmsService.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Infrastructure/Sms/SmsService.cs:26) — `Task SendSmsAsync(string phoneNumber, string message)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NOTIFICATION-026"></a>
## NOTIFICATION-026 — Gửi push FCM và vô hiệu token lỗi

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người nhận và quản trị nội dung thông báo, tôi cần gửi push fcm và vô hiệu token lỗi để thông báo in-app, email, push và lịch gửi; quản lý mẫu và lựa chọn nhận.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Đọc active tokens theo user và device type.
2. Gửi batch push chứa title/content/data.
3. Tổng hợp success/failure/invalid tokens.
4. Deactivate token invalid.
5. Ghi delivery result theo token/kênh.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Adapter FCM có; chưa có kết quả sandbox hiện tại và retry cho partial failure chưa được chứng minh.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [FcmService.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Infrastructure/PushNotification/FcmService.cs:290) — `public async Task<PushNotificationResult> SendAsync( List<string> tokens, string title, string body, IDictionary<string, string>? data = null, DomainNotificationPriority priority = DomainNotificationPriority.Normal, int ttlHours = 72, string? collapseKey = null)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NOTIFICATION-027"></a>
## NOTIFICATION-027 — Worker gửi thông báo theo lịch

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người nhận và quản trị nội dung thông báo, tôi cần worker gửi thông báo theo lịch để thông báo in-app, email, push và lịch gửi; quản lý mẫu và lựa chọn nhận.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Chọn Pending đến hạn bằng DB clock.
2. Claim batch tối đa100 bằng lease atomic.
3. Tạo notification duy nhất theo ScheduleId, giữ content/action/payload/attachments snapshot.
4. Gửi qua delivery queue.
5. Cập nhật schedule khi result đã lưu.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Hiện SELECT Pending rồi gửi; nhiều replica có thể tạo notification trùng; action/payload/attachments được giấu trong Data khi schedule nhưng SendScheduledNotificationAsync không map lại vào trường đích.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [ScheduledNotificationWorker.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Workers/ScheduledNotificationWorker.cs:62) — `private async Task ProcessScheduledNotificationsAsync(CancellationToken cancellationToken)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NOTIFICATION-028"></a>
## NOTIFICATION-028 — Tiếp nhận generic notification qua RabbitMQ

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người nhận và quản trị nội dung thông báo, tôi cần tiếp nhận generic notification qua rabbitmq để thông báo in-app, email, push và lịch gửi; quản lý mẫu và lựa chọn nhận.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Deserialize message.
2. Xác minh messageId,target,template và schema version.
3. Inbox dedup.
4. Ghi notification/delivery durable.
5. ACK sau commit; retry/DLQ cho failure.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Hiện không có inbox dedup trong handler; lỗi BasicNack requeue:false, queue chưa khai báo DLX nên có thể mất message.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [GenericNotificationWorker.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Workers/GenericNotificationWorker.cs:84) — `private async Task HandleMessageAsync( IChannel channel, BasicDeliverEventArgs ea, CancellationToken cancellationToken)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.
