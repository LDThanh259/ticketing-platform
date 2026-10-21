# Platform — triển khai và nghiệm thu

> Phạm vi là artefact production. Các lệnh dưới đây là runbook cần chạy trong CI/staging; audit này không thực thi build, migration, seed hay deploy.

## Điều kiện và cấu hình

- Runtime: .NET 10 cho backend; Node 24/nginx cho frontend; PostgreSQL 16 và RabbitMQ 3.13 theo compose production.
- Cấu hình liên quan: ConnectionStrings__Default, Redis__ConnectionString, RabbitMQ__*, Serilog__*, ASPNETCORE_ENVIRONMENT.
- Secret chỉ cấp qua secret manager/environment ở thời điểm chạy; không commit và không in ra log.
- Database/context: Inbox/Outbox DDL và các module DbContext.
- Project/artefact: [Ticketing.Api.csproj](../../production/backend/src/Ticketing.Api/Ticketing.Api.csproj).

## Môi trường mẫu

- Local: Windows/macOS/Linux có Docker; hoặc .NET SDK 9 và Node.js 24 cài trực tiếp. Dependency dùng PostgreSQL 16, RabbitMQ 3.13 và Keycloak theo cấu hình dự án.
- Staging/production: Linux container, filesystem/bucket bền vững cho media, TLS tại ingress, đồng bộ UTC/NTP, secret manager, backup và telemetry tập trung.
- Không dùng credential mặc định của compose cho staging/production.

| Biến | Giá trị mẫu không chứa secret thật |
|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Production` |
| `ConnectionStrings__Default` | `Host=<db-host>;...` |
| `Redis__ConnectionString` | `<redis-host>:6379` |
| `RabbitMQ__HostName` | `<rabbit-host>` |
| `Serilog__MinimumLevel` | `Information` |

Migration phải chạy lần lượt cho Identity, Catalog, MapDefinition, Inventory, Booking, Media và Notification bằng module project tương ứng. DDL inbox/outbox trong composition root cũng phải được version hóa, review và kiểm chứng idempotency.

## Local, staging và production

1. Local: tạo file environment riêng đã bị ignore, khởi động dependency bằng compose, migrate database phát triển, chạy API/frontend và smoke các ID của module.
2. Staging: build image đúng commit, restore bản sao dữ liệu đã che, chạy migration job, deploy API/worker/frontend và lưu bằng chứng acceptance.
3. Production: backup/restore-check, deploy canary bằng image digest đã qua staging, chạy smoke chỉ với dữ liệu kiểm soát rồi tăng traffic theo chỉ số.

## CI/CD

Pipeline phải build artefact production, chạy test phù hợp, kiểm tra migration SQL và secret/dependency scan, đẩy image theo digest, deploy staging, chạy smoke theo ID, giữ approval production và có bước rollback image. Đường dẫn CI hiện phải được rà lại theo project thật trong `production/backend/src/Ticketing.Api`; không dùng entry point legacy.


## Build, migration và khởi động

1. Restore/build từ project thật `production/backend/src/Ticketing.Api/Ticketing.Api.csproj`; không dùng đường dẫn solution gốc đang trỏ project cũ.
2. Sinh SQL idempotent/review từ context `Inbox/Outbox DDL và các module DbContext` với module project [Ticketing.Api.csproj](../../production/backend/src/Ticketing.Api/Ticketing.Api.csproj) và startup project `production/backend/src/Ticketing.Api/Ticketing.Api.csproj`; backup rồi áp dụng staging trước production.
3. Build image bằng [Dockerfile](../../production/backend/Dockerfile), gắn digest và SBOM; khởi động sau PostgreSQL/RabbitMQ/Keycloak theo dependency.
4. Chờ `/health/live` và `/health/ready`, sau đó chạy smoke qua nginx/reverse proxy thực.

## Smoke và quan sát

Smoke bắt buộc: /health/live, /health/ready, exception/CSRF/rate-limit, outbox retry và audit correlation. Mỗi lần chạy phải lưu thời gian, commit/image digest, environment, request đã che dữ liệu nhạy cảm, status/response, correlation ID và kết quả DB/event có thể đối chiếu. Theo dõi error rate, latency, DB locks, worker lag, queue depth và log authorization trong thời gian canary.

## Ma trận nghiệm thu theo chức năng

| ID | Smoke tối thiểu | Gate trước go-live | Rollback chức năng |
|---|---|---|---|
| <a id="NEN_TANG-001"></a>[NEN_TANG-001](02-ky-thuat.md#NEN_TANG-001) | POST /api/v1/outbox/events: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | rollback image; giữ database/outbox/inbox và quan sát backlog trước khi bật worker |
| <a id="NEN_TANG-002"></a>[NEN_TANG-002](02-ky-thuat.md#NEN_TANG-002) | GET /api/v1/outbox/backlog: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback image; giữ database/outbox/inbox và quan sát backlog trước khi bật worker |
| <a id="NEN_TANG-003"></a>[NEN_TANG-003](02-ky-thuat.md#NEN_TANG-003) | GET /health/live: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback image; giữ database/outbox/inbox và quan sát backlog trước khi bật worker |
| <a id="NEN_TANG-004"></a>[NEN_TANG-004](02-ky-thuat.md#NEN_TANG-004) | GET /health/ready: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback image; giữ database/outbox/inbox và quan sát backlog trước khi bật worker |
| <a id="NEN_TANG-005"></a>[NEN_TANG-005](02-ky-thuat.md#NEN_TANG-005) | Transaction xuyên Booking và Inventory: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | rollback image; giữ database/outbox/inbox và quan sát backlog trước khi bật worker |
| <a id="NEN_TANG-006"></a>[NEN_TANG-006](02-ky-thuat.md#NEN_TANG-006) | Ghi và claim outbox: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | rollback image; giữ database/outbox/inbox và quan sát backlog trước khi bật worker |
| <a id="NEN_TANG-007"></a>[NEN_TANG-007](02-ky-thuat.md#NEN_TANG-007) | Dispatch outbox tới consumer: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | rollback image; giữ database/outbox/inbox và quan sát backlog trước khi bật worker |
| <a id="NEN_TANG-008"></a>[NEN_TANG-008](02-ky-thuat.md#NEN_TANG-008) | Chuẩn hóa lỗi và correlation: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | rollback image; giữ database/outbox/inbox và quan sát backlog trước khi bật worker |
| <a id="NEN_TANG-009"></a>[NEN_TANG-009](02-ky-thuat.md#NEN_TANG-009) | Cache quyền và khóa trong tiến trình: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | rollback image; giữ database/outbox/inbox và quan sát backlog trước khi bật worker |
| <a id="NEN_TANG-010"></a>[NEN_TANG-010](02-ky-thuat.md#NEN_TANG-010) | CSRF và session middleware: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | rollback image; giữ database/outbox/inbox và quan sát backlog trước khi bật worker |

## Rollback và go-live

1. Trước deploy: xác nhận backup/restore, migration forward/down, tương thích N-1, quota và dashboard/alert.
2. Canary một instance/nhóm actor; kiểm tra smoke và chỉ số trên.
3. Nếu vượt ngưỡng lỗi hoặc sai dữ liệu: ngừng traffic/worker tạo mới, thực hiện rollback image; giữ database/outbox/inbox và quan sát backlog trước khi bật worker.
4. Sau rollback: giữ ledger/outbox/inbox/audit, đối soát tác dụng phụ ngoài hệ thống và viết incident record.
5. Chỉ đánh dấu chức năng “đầy đủ” khi bằng chứng runtime được liên kết vào đúng ID trong tài liệu.
