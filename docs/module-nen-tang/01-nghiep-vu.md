# Platform — nghiệp vụ

> Phạm vi: chỉ đối chiếu mã nguồn trong `production/` tại commit `ebf425424117de0351df03be4ae81bc877f469ce`. Tài liệu ngoài production chỉ là nguồn yêu cầu hoặc lịch sử. Không có build/test/runtime được chạy trong đợt audit tĩnh này.

## Mục tiêu và ranh giới

**Actor:** Các module và đội vận hành

**Mục tiêu:** Cung cấp contract, transaction, cache, hàng đợi, health, audit và middleware.

**Phụ thuộc:** Core ← Infrastructure ← API composition root và modules; PostgreSQL, RabbitMQ, Serilog.

**Rủi ro chi phối:** Outbox tách transaction và dispatch consumer đầu tiên; chưa có lease chống claim trùng.

**Kết luận production-ready:** Chưa. Nhóm này còn 2 chức năng P0 và 0 chức năng chưa triển khai; phải đóng các gate trong tài liệu triển khai và gắn bằng chứng runtime hiện tại trước go-live.

## Danh mục chức năng

| ID | Chức năng | Ưu tiên | Trạng thái nguồn |
|---|---|---:|---|
| [NEN_TANG-001](#NEN_TANG-001) | Ghi event thử nghiệm outbox | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NEN_TANG-002](#NEN_TANG-002) | Xem tồn đọng outbox | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NEN_TANG-003](#NEN_TANG-003) | Kiểm tra tiến trình sống | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NEN_TANG-004](#NEN_TANG-004) | Kiểm tra sẵn sàng cơ sở dữ liệu | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NEN_TANG-005](#NEN_TANG-005) | Transaction xuyên Booking và Inventory | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NEN_TANG-006](#NEN_TANG-006) | Ghi và claim outbox | P0 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NEN_TANG-007](#NEN_TANG-007) | Dispatch outbox tới consumer | P0 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NEN_TANG-008](#NEN_TANG-008) | Chuẩn hóa lỗi và correlation | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NEN_TANG-009](#NEN_TANG-009) | Cache quyền và khóa trong tiến trình | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [NEN_TANG-010](#NEN_TANG-010) | CSRF và session middleware | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |

<a id="NEN_TANG-001"></a>
## NEN_TANG-001 — Ghi event thử nghiệm outbox

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò các module và đội vận hành, tôi cần ghi event thử nghiệm outbox để cung cấp contract, transaction, cache, hàng đợi, health, audit và middleware.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Actor gửi yêu cầu ghi event thử nghiệm outbox cùng dữ liệu bắt buộc.
2. Máy chủ xác minh phiên/quyền và validate schema trước khi thay đổi dữ liệu.
3. Thực hiện string.IsNullOrWhiteSpace, ApiProblem.Result, _outboxRepository.WriteAsync, Guid.NewGuid, JsonSerializer.Serialize, theo quy tắc chức năng ở dưới.
4. Lưu thay đổi; chỉ xác nhận thành công sau khi trạng thái cần lưu đã hoàn tất, ghi audit cho thao tác đặc quyền.

**Ngoại lệ và quy tắc**

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Endpoint tạo event thử nghiệm cần được tách khỏi traffic production và các event nghiệp vụ authoritative.

**Dữ liệu vào**

Body/query model: [FakeOutboxEventRequest](02-ky-thuat.md#schema-fakeoutboxeventrequest)

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [OutboxController.cs](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Api/Controllers/OutboxController.cs:21) — `public async Task<IActionResult> WriteFakeEvent([FromBody] FakeOutboxEventRequest request, CancellationToken cancellationToken)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NEN_TANG-002"></a>
## NEN_TANG-002 — Xem tồn đọng outbox

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò các module và đội vận hành, tôi cần xem tồn đọng outbox để cung cấp contract, transaction, cache, hàng đợi, health, audit và middleware.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Actor yêu cầu xem tồn đọng outbox với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua _outboxRepository.GetBacklogCountAsync, JsonSerializer.Serialize; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

**Ngoại lệ và quy tắc**

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [OutboxController.cs](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Api/Controllers/OutboxController.cs:50) — `public async Task<IActionResult> GetBacklog(CancellationToken cancellationToken)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NEN_TANG-003"></a>
## NEN_TANG-003 — Kiểm tra tiến trình sống

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò các module và đội vận hành, tôi cần kiểm tra tiến trình sống để cung cấp contract, transaction, cache, hàng đợi, health, audit và middleware.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. HTTP GET health/live.
2. Trả ApiResponse với data.status=live.

**Ngoại lệ và quy tắc**

- Không kiểm DB;200 chỉ nghĩa process đang phản hồi.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [HealthController.cs](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Api/Controllers/HealthController.cs:16) — `public IActionResult Live()`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NEN_TANG-004"></a>
## NEN_TANG-004 — Kiểm tra sẵn sàng cơ sở dữ liệu

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò các module và đội vận hành, tôi cần kiểm tra sẵn sàng cơ sở dữ liệu để cung cấp contract, transaction, cache, hàng đợi, health, audit và middleware.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Chạy health checks đã đăng ký.
2. Healthy trả ready.
3. Khác Healthy trả503.

**Ngoại lệ và quy tắc**

- HealthCheckService Healthy mới200; unhealthy trả503 Problem Details; không chứng minh payment provider/sales flow sẵn sàng.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [HealthController.cs](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Api/Controllers/HealthController.cs:19) — `public async Task<IActionResult> Ready(CancellationToken cancellationToken)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NEN_TANG-005"></a>
## NEN_TANG-005 — Transaction xuyên Booking và Inventory

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò các module và đội vận hành, tôi cần transaction xuyên booking và inventory để cung cấp contract, transaction, cache, hàng đợi, health, audit và middleware.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Mở một Npgsql connection.
2. Begin transaction và SELECT NOW.
3. Enlist các DbContext cùng connection/tx.
4. Caller commit hoặc rollback toàn bộ.
5. Dispose đúng một lần.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- UoW tồn tại; replay return trước commit/rollback dựa dispose; lỗi realtime sau commit có thể khiến catch gọi rollback giao dịch đã commit.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [CrossModuleUnitOfWork.cs](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Infrastructure/Persistence/CrossModuleUnitOfWork.cs:49) — `public async Task<DateTime> BeginAsync(CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NEN_TANG-006"></a>
## NEN_TANG-006 — Ghi và claim outbox

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò các module và đội vận hành, tôi cần ghi và claim outbox để cung cấp contract, transaction, cache, hàng đợi, health, audit và middleware.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Ghi message cùng transaction aggregate.
2. Claim pending bằng SKIP LOCKED và leaseUntil.
3. Commit claim.
4. Dispatch ngoài lock.
5. Mark published hoặc nextAttemptAt/backoff; lease hết hạn cho phép phục hồi.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- PostgresOutboxRepository.WriteAsync mở connection riêng; ClaimPendingAsync tăng attempts nhưng không đặt lease, unlock trước dispatch nên worker khác có thể claim cùng message.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [OutboxRepository.cs](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Infrastructure/Outbox/OutboxRepository.cs:39) — `public Task WriteAsync(string aggregateType, string aggregateId, string eventType, object payload, CancellationToken cancellationToken = default)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NEN_TANG-007"></a>
## NEN_TANG-007 — Dispatch outbox tới consumer

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò các module và đội vận hành, tôi cần dispatch outbox tới consumer để cung cấp contract, transaction, cache, hàng đợi, health, audit và middleware.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Resolve tất cả consumer của EventType.
2. Mỗi consumer xử lý với inbox riêng.
3. Chỉ published khi các consumer bắt buộc đều thành công.
4. Event không có consumer xử lý theo registry, không giả định thành công.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- FirstOrDefault chỉ gọi consumer đầu tiên; fallback fake-publisher đánh processed cho event không có consumer.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [RoutingOutboxPublisher.cs](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Infrastructure/Outbox/RoutingOutboxPublisher.cs:16) — `public async Task PublishAsync(OutboxMessage message, CancellationToken ct = default)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NEN_TANG-008"></a>
## NEN_TANG-008 — Chuẩn hóa lỗi và correlation

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò các module và đội vận hành, tôi cần chuẩn hóa lỗi và correlation để cung cấp contract, transaction, cache, hàng đợi, health, audit và middleware.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Gán correlation ID hợp lệ.
2. Map BusinessErrorCodes sang status/title/detail.
3. Trả application/problem+json với traceId.
4. Log lỗi nội bộ có correlation và không trả stack/secret.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Catalog/Media/Map/Notification còn envelope lỗi riêng và vài NotFound(ApiProblem.Result(...)) bọc IActionResult thành body.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [ApiProblem.cs](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Infrastructure/Middleware/ApiProblem.cs:11) — `public static async Task WriteAsync(HttpContext context, int status, int code, string? detail = null)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NEN_TANG-009"></a>
## NEN_TANG-009 — Cache quyền và khóa trong tiến trình

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò các module và đội vận hành, tôi cần cache quyền và khóa trong tiến trình để cung cấp contract, transaction, cache, hàng đợi, health, audit và middleware.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Khóa theo key khi tạo giá trị cache.
2. Đọc lại cache sau lock.
3. Chỉ lưu kết quả thành công theo TTL.
4. Invalidate khi quyền thay đổi.
5. Release lease khi cancel/dispose.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Cache và lock memory chỉ trong một process, không được dùng làm đảm bảo inventory/distributed authorization freshness.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [MemoryKeyedLockProvider.cs](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Infrastructure/Caching/MemoryKeyedLockProvider.cs:27) — `public async ValueTask<IAsyncDisposable> AcquireAsync(string key, CancellationToken ct = default)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="NEN_TANG-010"></a>
## NEN_TANG-010 — CSRF và session middleware

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò các module và đội vận hành, tôi cần csrf và session middleware để cung cấp contract, transaction, cache, hàng đợi, health, audit và middleware.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Safe method đi qua.
2. Write bằng cookie phải có origin/referer được tin cậy.
3. So token cookie và header.
4. Invalid trả403 trước business mutation.
5. CORS chạy trước để lỗi có header đúng.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Báo cáo CORS fix khớp Program hiện tại; exception path cho provider/internal API phải được kiểm soát chặt.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [CsrfMiddleware.cs](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Infrastructure/Middleware/CsrfMiddleware.cs:42) — `public async Task InvokeAsync(HttpContext context)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.
