# Operations — kỹ thuật

> Đây là đặc tả kỹ thuật và kết quả audit tĩnh cho mã nguồn `production/`. Chữ ký có nhãn “đề xuất” chưa tồn tại. Các ví dụ là contract mục tiêu, không phải log runtime đã thu thập.

## Kiến trúc module

Mục tiêu kỹ thuật: Build, migrate, triển khai, smoke, rollback và seed có kiểm soát. Dependency chung: Docker Compose, PostgreSQL 16, RabbitMQ 3.13, .NET 10, Node 24, nginx, GitHub Actions.

~~~mermaid
flowchart LR
  Caller["Actor / module gọi"] --> Entry["API, UI hoặc worker Operations"]
  Entry --> UseCase["Use case theo từng feature ID"]
  UseCase --> State["Persistence / external adapter"]
  UseCase --> Dependency["Module và hạ tầng phụ thuộc"]
~~~

### Thành phần và luồng dữ liệu

| Thành phần production | Vai trò |
|---|---|
| [Ticketing.Api.csproj](../../production/backend/src/Ticketing.Api/Ticketing.Api.csproj) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [Program.cs](../../production/backend/src/Ticketing.Api/Program.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [docker-compose.yml](../../production/docker-compose.yml) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [Ticketing.Api.Tests.csproj](../../production/tests/Ticketing.Api.Tests.csproj) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [Program.cs](../../production/backend/tools/DbSeeder/Program.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [Dockerfile](../../production/backend/Dockerfile) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |

Luồng chuẩn đi từ actor/caller qua endpoint, component hoặc worker; application/service áp quy tắc và scope; persistence/external adapter thực hiện tác dụng phụ; response hoặc event được trả/phát sau ranh giới transaction. Những feature “chưa triển khai” chỉ sử dụng sơ đồ này làm pattern đích.

### Schema dữ liệu dùng chung

Module không có EF model snapshot hiện hữu trong production. Schema đề xuất, nếu có, được ghi trong [hợp đồng chung](../00-tong-quan/hop-dong-chung.md) và từng feature; không được migrate trước khi contract, ownership và rollback được review.

### Dependency và cấu hình

- Thư viện/service/module: Docker Compose, PostgreSQL 16, RabbitMQ 3.13, .NET 10, Node 24, nginx, GitHub Actions.
- Biến môi trường/cấu hình: POSTGRES_*, RabbitMQ credentials, ASPNETCORE_ENVIRONMENT và secret của từng module.
- Secret phải đến từ secret manager hoặc environment tại runtime, không ghi trong repo/log.


## Quy ước

Envelope, Problem Details, tiền tệ, thời gian, transaction và mã lỗi chung: [Hợp đồng chung](../00-tong-quan/hop-dong-chung.md). Nghiệp vụ: [01-nghiep-vu.md](01-nghiep-vu.md). Triển khai: [03-trien-khai.md](03-trien-khai.md).

<a id="VAN_HANH-001"></a>
## VAN_HANH-001 — Build API và frontend production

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
| Điểm vào | [Ticketing.Api.csproj](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Api/Ticketing.Api.csproj:1) — `Điểm tích hợp: Build` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `Điểm tích hợp: Build` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Khôi phục dependencies theo project đúng.
2. Build API net10.0 và TypeScript frontend.
3. Đóng gói immutable artifact.
4. Chạy smoke tương thích API/SPA.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- production/Ticketing.sln trỏ backend/Ticketing.Api.csproj không tồn tại; production/backend/Ticketing.sln là solution thực; chưa chạy build trong audit read-only.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Ticketing.Api/Ticketing.Api.csproj`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Cập nhật solution/CI ở giai đoạn code; dùng đường dẫn project thực trong runbook; NuGetAudit=false hiện không cung cấp chứng cứ dependency scan.

<a id="VAN_HANH-002"></a>
## VAN_HANH-002 — Migration và boot database sạch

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
| Điểm vào | [Program.cs](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Api/Program.cs:269) — `private static async Task BootstrapPersistenceAsync(WebApplication app)` |
| Chữ ký | `private static async Task BootstrapPersistenceAsync(WebApplication app)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác định Postgres thật và quyền migration.
2. Apply từng context một lần bởi migration job.
3. Identity, Notification, Media, Catalog, MapDefinition, Inventory và Booking phải đủ schema.
4. Kiểm tra schema version trước nhận traffic.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Production có initial migration Booking, nhưng bootstrap tại composition root bỏ `BookingDbContext`; clean deploy qua bootstrap hiện tại vẫn thiếu schema Booking. Test harness `EnsureCreated` không thay thế deployment migration.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Ticketing.Api/Program.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Review initial migration Booking hiện có và đưa `BookingDbContext` vào migration job/trình tự phụ thuộc; chạy empty-DB smoke và upgrade existing DB; startup app không tự ghi schema khi Production trừ job chủ đích.

<a id="VAN_HANH-003"></a>
## VAN_HANH-003 — Chạy stack local và promotion staging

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
| Điểm vào | [docker-compose.yml](F:/Learn/ticketing-platform/production/docker-compose.yml:1) — `Điểm tích hợp: backend service` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `Điểm tích hợp: backend service` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Dựng Postgres và RabbitMQ với persistent volume.
2. Start API đúng entrypoint và apply migration local.
3. Start nginx SPA proxy.
4. Xác minh health và auth riêng với Keycloak.
5. Chỉ promote artifact sau go-live checklist.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Compose là Development với creds mẫu và broker UI; không phải cấu hình production được harden.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/docker-compose.yml`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Staging dùng secret injection, HTTPS/forwarded headers tin cậy, domain public đúng OIDC và DataProtection keys persisted/share; tách admin network. Giữ volume media/DB khi rollback.

<a id="VAN_HANH-004"></a>
## VAN_HANH-004 — Kiểm thử và nghiệm thu production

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
| Điểm vào | [Ticketing.Api.Tests.csproj](F:/Learn/ticketing-platform/production/tests/Ticketing.Api.Tests.csproj:1) — `Điểm tích hợp: Test suites` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `Điểm tích hợp: Test suites` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Chọn suite API/InventoryBooking/Catalog/Map/Media/Notification.
2. Dùng DB test biệt lập.
3. Chạy happy/error/concurrency theo tính năng.
4. Lưu test report và failure triage.
5. Không suy toàn suite xanh từ unit mock.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Có nhiều suite nhưng hai fail lịch sử chưa được kiểm chứng lại; audit này không chạy test vì phát sinh build artifacts/DB side effects.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/tests/Ticketing.Api.Tests.csproj`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chạy gói test đúng module trước release và lưu evidence commit/config/command/result; không dùng --no-build nếu chưa build test assembly; đối chiếu từng finding với test assertion.

<a id="VAN_HANH-005"></a>
## VAN_HANH-005 — Seed dữ liệu và kiểm tra seed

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
| Điểm vào | [Program.cs](F:/Learn/ticketing-platform/production/backend/tools/DbSeeder/Program.cs:1) — `Điểm tích hợp: top-level statements` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `Điểm tích hợp: top-level statements` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Chọn database development riêng.
2. Chạy check để xem inventory dự kiến.
3. Seed theo ID cố định chỉ trong môi trường cho phép.
4. Kiểm tra asset tồn tại và event/show/ticket/map khớp.
5. Không coi seed Published là bằng chứng workflow publish.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- DbSeeder có thao tác delete/reinsert theo ID demo và ghi media local; không có bằng chứng provisioning inventory theo event outbox khi seed trực tiếp.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/tools/DbSeeder/Program.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Document seed chỉ dev; kiểm tra inventory đầy đủ sau seed, không dùng production DB. Tạo chế độ seed đi qua API hoặc provisioning rõ ràng khi cần end-to-end.

<a id="VAN_HANH-006"></a>
## VAN_HANH-006 — Rollback và giám sát sau phát hành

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
| Điểm vào | [Dockerfile](F:/Learn/ticketing-platform/production/backend/Dockerfile:1) — `ENTRYPOINT` |
| Chữ ký | `ENTRYPOINT` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Gắn release ID và lưu image digest.
2. Trước rollout backup/PITR và schema compatibility.
3. Deploy canary, kiểm tra health cùng business smoke.
4. Nếu lỗi code và schema tương thích đổi image cũ.
5. Nếu có external payment side effect thì roll-forward và reconciliation.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Production artifact có Dockerfile/compose nhưng chưa có release rehearsal hiện tại; readiness không chứng minh checkout.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/Dockerfile`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Go-live theo feature flag, không mở Payment/Ticketing/Admission placeholder; ngưỡng đề xuất lỗi5xx>1% trong5phút hoặc bất kỳ oversell thì dừng tăng traffic; không down -v để rollback.

## Phụ lục schema DTO/model

Không nhận diện DTO C# trực tiếp cho nhóm này; contract đề xuất nằm ở từng chức năng.
