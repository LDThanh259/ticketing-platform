# Platform — kỹ thuật

> Đây là đặc tả kỹ thuật và kết quả audit tĩnh cho mã nguồn `production/`. Chữ ký có nhãn “đề xuất” chưa tồn tại. Các ví dụ là contract mục tiêu, không phải log runtime đã thu thập.

## Kiến trúc module

Mục tiêu kỹ thuật: Cung cấp contract, transaction, cache, hàng đợi, health, audit và middleware. Dependency chung: Core ← Infrastructure ← API composition root và modules; PostgreSQL, RabbitMQ, Serilog.

~~~mermaid
flowchart LR
  Caller["Actor / module gọi"] --> Entry["API, UI hoặc worker Platform"]
  Entry --> UseCase["Use case theo từng feature ID"]
  UseCase --> State["Persistence / external adapter"]
  UseCase --> Dependency["Module và hạ tầng phụ thuộc"]
~~~

### Thành phần và luồng dữ liệu

| Thành phần production | Vai trò |
|---|---|
| [OutboxController.cs](../../production/backend/src/Ticketing.Api/Controllers/OutboxController.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [HealthController.cs](../../production/backend/src/Ticketing.Api/Controllers/HealthController.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [CrossModuleUnitOfWork.cs](../../production/backend/src/Ticketing.Infrastructure/Persistence/CrossModuleUnitOfWork.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [OutboxRepository.cs](../../production/backend/src/Ticketing.Infrastructure/Outbox/OutboxRepository.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [RoutingOutboxPublisher.cs](../../production/backend/src/Ticketing.Infrastructure/Outbox/RoutingOutboxPublisher.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [ApiProblem.cs](../../production/backend/src/Ticketing.Infrastructure/Middleware/ApiProblem.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [MemoryKeyedLockProvider.cs](../../production/backend/src/Ticketing.Infrastructure/Caching/MemoryKeyedLockProvider.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [CsrfMiddleware.cs](../../production/backend/src/Ticketing.Infrastructure/Middleware/CsrfMiddleware.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |

Luồng chuẩn đi từ actor/caller qua endpoint, component hoặc worker; application/service áp quy tắc và scope; persistence/external adapter thực hiện tác dụng phụ; response hoặc event được trả/phát sau ranh giới transaction. Những feature “chưa triển khai” chỉ sử dụng sơ đồ này làm pattern đích.

### Schema dữ liệu dùng chung

Module không có EF model snapshot hiện hữu trong production. Schema đề xuất, nếu có, được ghi trong [hợp đồng chung](../00-tong-quan/hop-dong-chung.md) và từng feature; không được migrate trước khi contract, ownership và rollback được review.

### Dependency và cấu hình

- Thư viện/service/module: Core ← Infrastructure ← API composition root và modules; PostgreSQL, RabbitMQ, Serilog.
- Biến môi trường/cấu hình: ConnectionStrings__Default, Redis__ConnectionString, RabbitMQ__*, Serilog__*, ASPNETCORE_ENVIRONMENT.
- Secret phải đến từ secret manager hoặc environment tại runtime, không ghi trong repo/log.


## Quy ước

Envelope, Problem Details, tiền tệ, thời gian, transaction và mã lỗi chung: [Hợp đồng chung](../00-tong-quan/hop-dong-chung.md). Nghiệp vụ: [01-nghiep-vu.md](01-nghiep-vu.md). Triển khai: [03-trien-khai.md](03-trien-khai.md).

<a id="NEN_TANG-001"></a>
## NEN_TANG-001 — Ghi event thử nghiệm outbox

### Ví dụ contract tĩnh

Request POST /api/v1/outbox/events:

~~~json
{
  "aggregateType": null,
  "aggregateId": null,
  "eventType": "Mẫu minh họa",
  "payload": null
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


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | POST /api/v1/outbox/events |
| Auth | Không có `Authorize` trong nguồn hiện tại; route có thể được gọi công khai khi mounted. Đây là thiếu sót bảo mật nếu endpoint không được ingress/environment chặn; AUTH_REQUIRED/FORBIDDEN là contract đích sau hardening. |
| Điểm vào | [OutboxController.cs](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Api/Controllers/OutboxController.cs:21) — `public async Task<IActionResult> WriteFakeEvent([FromBody] FakeOutboxEventRequest request, CancellationToken cancellationToken)` |
| Chữ ký | `public async Task<IActionResult> WriteFakeEvent([FromBody] FakeOutboxEventRequest request, CancellationToken cancellationToken)` |
| Schema liên quan | [FakeOutboxEventRequest](#schema-fakeoutboxeventrequest) |

### Request

Body/query model: [FakeOutboxEventRequest](#schema-fakeoutboxeventrequest)

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Actor gửi yêu cầu ghi event thử nghiệm outbox cùng dữ liệu bắt buộc.
2. Máy chủ xác minh phiên/quyền và validate schema trước khi thay đổi dữ liệu.
3. Thực hiện string.IsNullOrWhiteSpace, ApiProblem.Result, _outboxRepository.WriteAsync, Guid.NewGuid, JsonSerializer.Serialize, theo quy tắc chức năng ở dưới.
4. Lưu thay đổi; chỉ xác nhận thành công sau khi trạng thái cần lưu đã hoàn tất, ghi audit cho thao tác đặc quyền.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Endpoint tạo event thử nghiệm cần được tách khỏi traffic production và các event nghiệp vụ authoritative.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `string.IsNullOrWhiteSpace`, `ApiProblem.Result`, `_outboxRepository.WriteAsync`, `Guid.NewGuid`, `JsonSerializer.Serialize`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chỉ bật trong Development hoặc policy quản trị riêng; không chấp nhận giả mạo event thanh toán/publish từ client.

<a id="NEN_TANG-002"></a>
## NEN_TANG-002 — Xem tồn đọng outbox

### Ví dụ contract tĩnh

Request GET /api/v1/outbox/backlog: không có request body.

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


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | GET /api/v1/outbox/backlog |
| Auth | Không có `Authorize` trong nguồn hiện tại; endpoint public theo thiết kế transport này. Các dòng AUTH_REQUIRED/FORBIDDEN trong bảng lỗi tổng quát phía trên không áp dụng nhánh thành công hiện tại. |
| Điểm vào | [OutboxController.cs](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Api/Controllers/OutboxController.cs:50) — `public async Task<IActionResult> GetBacklog(CancellationToken cancellationToken)` |
| Chữ ký | `public async Task<IActionResult> GetBacklog(CancellationToken cancellationToken)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Actor yêu cầu xem tồn đọng outbox với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua _outboxRepository.GetBacklogCountAsync, JsonSerializer.Serialize; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_outboxRepository.GetBacklogCountAsync`, `JsonSerializer.Serialize`.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="NEN_TANG-003"></a>
## NEN_TANG-003 — Kiểm tra tiến trình sống

### Ví dụ contract tĩnh

Request GET /health/live: không có request body.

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


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | GET /health/live |
| Auth | Không có `Authorize` trong nguồn hiện tại; endpoint public theo thiết kế transport này. Các dòng AUTH_REQUIRED/FORBIDDEN trong bảng lỗi tổng quát phía trên không áp dụng nhánh thành công hiện tại. |
| Điểm vào | [HealthController.cs](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Api/Controllers/HealthController.cs:16) — `public IActionResult Live()` |
| Chữ ký | `public IActionResult Live()` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. HTTP GET health/live.
2. Trả ApiResponse với data.status=live.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Không kiểm DB;200 chỉ nghĩa process đang phản hồi.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Ticketing.Api/Controllers/HealthController.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="NEN_TANG-004"></a>
## NEN_TANG-004 — Kiểm tra sẵn sàng cơ sở dữ liệu

### Ví dụ contract tĩnh

Request GET /health/ready: không có request body.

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


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | GET /health/ready |
| Auth | Không có `Authorize` trong nguồn hiện tại; endpoint public theo thiết kế transport này. Các dòng AUTH_REQUIRED/FORBIDDEN trong bảng lỗi tổng quát phía trên không áp dụng nhánh thành công hiện tại. |
| Điểm vào | [HealthController.cs](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Api/Controllers/HealthController.cs:19) — `public async Task<IActionResult> Ready(CancellationToken cancellationToken)` |
| Chữ ký | `public async Task<IActionResult> Ready(CancellationToken cancellationToken)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Chạy health checks đã đăng ký.
2. Healthy trả ready.
3. Khác Healthy trả503.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- HealthCheckService Healthy mới200; unhealthy trả503 Problem Details; không chứng minh payment provider/sales flow sẵn sàng.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `healthCheckService.CheckHealthAsync`, `ApiProblem.Result`.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.

<a id="NEN_TANG-005"></a>
## NEN_TANG-005 — Transaction xuyên Booking và Inventory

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
| Điểm vào | [CrossModuleUnitOfWork.cs](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Infrastructure/Persistence/CrossModuleUnitOfWork.cs:49) — `public async Task<DateTime> BeginAsync(CancellationToken ct)` |
| Chữ ký | `public async Task<DateTime> BeginAsync(CancellationToken ct)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Mở một Npgsql connection.
2. Begin transaction và SELECT NOW.
3. Enlist các DbContext cùng connection/tx.
4. Caller commit hoặc rollback toàn bộ.
5. Dispose đúng một lần.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- UoW tồn tại; replay return trước commit/rollback dựa dispose; lỗi realtime sau commit có thể khiến catch gọi rollback giao dịch đã commit.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Ticketing.Infrastructure/Persistence/CrossModuleUnitOfWork.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Tách trạng thái completed của UoW, không rollback sau commit; trong HandleAsync đặt notification best-effort ngoài catch transaction; test cancel/request timeout tại từng bước.

<a id="NEN_TANG-006"></a>
## NEN_TANG-006 — Ghi và claim outbox

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| CONFLICT | 409 | Xung đột trạng thái | Phiên bản, trạng thái, idempotency hoặc tài nguyên cạnh tranh không cho phép |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [OutboxRepository.cs](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Infrastructure/Outbox/OutboxRepository.cs:39) — `public Task WriteAsync(string aggregateType, string aggregateId, string eventType, object payload, CancellationToken cancellationToken = default)` |
| Chữ ký | `public Task WriteAsync(string aggregateType, string aggregateId, string eventType, object payload, CancellationToken cancellationToken = default)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Ghi message cùng transaction aggregate.
2. Claim pending bằng SKIP LOCKED và leaseUntil.
3. Commit claim.
4. Dispatch ngoài lock.
5. Mark published hoặc nextAttemptAt/backoff; lease hết hạn cho phép phục hồi.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- PostgresOutboxRepository.WriteAsync mở connection riêng; ClaimPendingAsync tăng attempts nhưng không đặt lease, unlock trước dispatch nên worker khác có thể claim cùng message.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Ticketing.Infrastructure/Outbox/OutboxRepository.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Thêm overload nhận connection/transaction hoặc EF outbox cùng context; claim cập nhật leaseUntil atomically và predicate loại leased; message consumer phải idempotent; test crash và2replica.

<a id="NEN_TANG-007"></a>
## NEN_TANG-007 — Dispatch outbox tới consumer

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| NOT_FOUND | 404 | Không tìm thấy | ID không tồn tại hoặc được che bởi owner scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [RoutingOutboxPublisher.cs](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Infrastructure/Outbox/RoutingOutboxPublisher.cs:16) — `public async Task PublishAsync(OutboxMessage message, CancellationToken ct = default)` |
| Chữ ký | `public async Task PublishAsync(OutboxMessage message, CancellationToken ct = default)` |
| Schema liên quan | [OutboxMessage](#schema-outboxmessage) |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Resolve tất cả consumer của EventType.
2. Mỗi consumer xử lý với inbox riêng.
3. Chỉ published khi các consumer bắt buộc đều thành công.
4. Event không có consumer xử lý theo registry, không giả định thành công.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- FirstOrDefault chỉ gọi consumer đầu tiên; fallback fake-publisher đánh processed cho event không có consumer.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Ticketing.Infrastructure/Outbox/RoutingOutboxPublisher.cs`; cần trace caller/callee trong acceptance.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Dispatch từng consumer phù hợp; giữ inbox theo consumer để retry không lặp side effect; unknown critical event báo failure/quarantine; test2consumer trong đó một lỗi rồi replay.

<a id="NEN_TANG-008"></a>
## NEN_TANG-008 — Chuẩn hóa lỗi và correlation

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| NOT_FOUND | 404 | Không tìm thấy | ID không tồn tại hoặc được che bởi owner scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [ApiProblem.cs](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Infrastructure/Middleware/ApiProblem.cs:11) — `public static async Task WriteAsync(HttpContext context, int status, int code, string? detail = null)` |
| Chữ ký | `public static async Task WriteAsync(HttpContext context, int status, int code, string? detail = null)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Gán correlation ID hợp lệ.
2. Map BusinessErrorCodes sang status/title/detail.
3. Trả application/problem+json với traceId.
4. Log lỗi nội bộ có correlation và không trả stack/secret.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Catalog/Media/Map/Notification còn envelope lỗi riêng và vài NotFound(ApiProblem.Result(...)) bọc IActionResult thành body.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Ticketing.Infrastructure/Middleware/ApiProblem.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Đồng bộ boundary filter/controllers; preserve HTTP status và code; bỏ nested IActionResult; contract tests cho400/401/403/404/409/422/429/500.

<a id="NEN_TANG-009"></a>
## NEN_TANG-009 — Cache quyền và khóa trong tiến trình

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
| Điểm vào | [MemoryKeyedLockProvider.cs](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Infrastructure/Caching/MemoryKeyedLockProvider.cs:27) — `public async ValueTask<IAsyncDisposable> AcquireAsync(string key, CancellationToken ct = default)` |
| Chữ ký | `public async ValueTask<IAsyncDisposable> AcquireAsync(string key, CancellationToken ct = default)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Khóa theo key khi tạo giá trị cache.
2. Đọc lại cache sau lock.
3. Chỉ lưu kết quả thành công theo TTL.
4. Invalidate khi quyền thay đổi.
5. Release lease khi cancel/dispose.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Cache và lock memory chỉ trong một process, không được dùng làm đảm bảo inventory/distributed authorization freshness.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Ticketing.Infrastructure/Caching/MemoryKeyedLockProvider.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Giữ database version-check cho quyền; xác định độ trễ tối đa khi override/membership đổi ở replica khác; test cross-instance nếu scale horizontal.

<a id="NEN_TANG-010"></a>
## NEN_TANG-010 — CSRF và session middleware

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
| Điểm vào | [CsrfMiddleware.cs](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Infrastructure/Middleware/CsrfMiddleware.cs:42) — `public async Task InvokeAsync(HttpContext context)` |
| Chữ ký | `public async Task InvokeAsync(HttpContext context)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Safe method đi qua.
2. Write bằng cookie phải có origin/referer được tin cậy.
3. So token cookie và header.
4. Invalid trả403 trước business mutation.
5. CORS chạy trước để lỗi có header đúng.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Báo cáo CORS fix khớp Program hiện tại; exception path cho provider/internal API phải được kiểm soát chặt.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Ticketing.Infrastructure/Middleware/CsrfMiddleware.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Giữ test origin lạ, missing/mismatch token và preflight; webhook chỉ exempt theo route cụ thể và vẫn verify provider signature.

## Phụ lục schema DTO/model

<a id="schema-fakeoutboxeventrequest"></a>
### FakeOutboxEventRequest

Nguồn: [production/backend/src/Ticketing.Api/Controllers/OutboxController.cs:64](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Api/Controllers/OutboxController.cs:64). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `aggregateType` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `aggregateId` | `string?` | nullable | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `eventType` | `string` | không có required explicit; default `"demo.event"` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `payload` | `object?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-outboxmessage"></a>
### OutboxMessage

Nguồn: [production/backend/src/Ticketing.Infrastructure/Outbox/OutboxRepository.cs:9](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Infrastructure/Outbox/OutboxRepository.cs:9). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `id` | `Guid` | required | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `aggregateType` | `string` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `aggregateId` | `string` | required | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `eventType` | `string` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `payloadJson` | `string` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `occurredAt` | `DateTimeOffset` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `publishedAt` | `DateTimeOffset?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `attempts` | `int` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `nextAttemptAt` | `DateTimeOffset` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `lastError` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
