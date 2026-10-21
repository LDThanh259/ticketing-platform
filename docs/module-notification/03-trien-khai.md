# Notification — triển khai và nghiệm thu

> Phạm vi là artefact production. Các lệnh dưới đây là runbook cần chạy trong CI/staging; audit này không thực thi build, migration, seed hay deploy.

## Điều kiện và cấu hình

- Runtime: .NET 10 cho backend; Node 24/nginx cho frontend; PostgreSQL 16 và RabbitMQ 3.13 theo compose production.
- Cấu hình liên quan: ConnectionStrings__Default, Brevo__ApiKey, Firebase__*, RabbitMQ__*, Telegram__* (SMS hiện chỉ mô phỏng).
- Secret chỉ cấp qua secret manager/environment ở thời điểm chạy; không commit và không in ra log.
- Database/context: NotificationDbContext.
- Project/artefact: [Ticketing.Notification.csproj](../../production/backend/src/Modules/Ticketing.Notification/Ticketing.Notification.csproj).

## Môi trường mẫu

- Local: Windows/macOS/Linux có Docker; hoặc .NET SDK 9 và Node.js 24 cài trực tiếp. Dependency dùng PostgreSQL 16, RabbitMQ 3.13 và Keycloak theo cấu hình dự án.
- Staging/production: Linux container, filesystem/bucket bền vững cho media, TLS tại ingress, đồng bộ UTC/NTP, secret manager, backup và telemetry tập trung.
- Không dùng credential mặc định của compose cho staging/production.

| Biến | Giá trị mẫu không chứa secret thật |
|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Production` |
| `ConnectionStrings__Default` | `Host=<db-host>;...` |
| `Brevo__ApiKey` | `<secret>` |
| `RabbitMQ__HostName` | `<rabbit-host>` |
| `Firebase__CredentialsPath` | `<mounted-secret-path>` |

Lệnh migration staging/production phải chạy qua job riêng, sau khi review SQL: `dotnet ef database update --project production/backend/src/Modules/Ticketing.Notification/Ticketing.Notification.csproj --startup-project production/backend/src/Ticketing.Api/Ticketing.Api.csproj --context NotificationDbContext`. Không chạy đồng thời trên nhiều API instance.

RabbitMQ rollout: `notification.generic-request` now declares a dead-letter route to `notification.generic-request.dlq`. If the main queue already exists without those arguments, RabbitMQ rejects redeclaration as inequivalent; drain or migrate the existing queue before deploying the updated publisher/worker. Keep publishers paused until the queue declaration is consistent.

## Local, staging và production

1. Local: tạo file environment riêng đã bị ignore, khởi động dependency bằng compose, migrate database phát triển, chạy API/frontend và smoke các ID của module.
2. Staging: build image đúng commit, restore bản sao dữ liệu đã che, chạy migration job, deploy API/worker/frontend và lưu bằng chứng acceptance.
3. Production: backup/restore-check, deploy canary bằng image digest đã qua staging, chạy smoke chỉ với dữ liệu kiểm soát rồi tăng traffic theo chỉ số.

## CI/CD

Pipeline phải build artefact production, chạy test phù hợp, kiểm tra migration SQL và secret/dependency scan, đẩy image theo digest, deploy staging, chạy smoke theo ID, giữ approval production và có bước rollback image. Đường dẫn CI hiện phải được rà lại theo project thật trong `production/backend/src/Ticketing.Api`; không dùng entry point legacy.


## Build, migration và khởi động

1. Restore/build từ project thật `production/backend/src/Ticketing.Api/Ticketing.Api.csproj`; không dùng đường dẫn solution gốc đang trỏ project cũ.
2. Sinh SQL idempotent/review từ context `NotificationDbContext` với module project [Ticketing.Notification.csproj](../../production/backend/src/Modules/Ticketing.Notification/Ticketing.Notification.csproj) và startup project `production/backend/src/Ticketing.Api/Ticketing.Api.csproj`; backup rồi áp dụng staging trước production.
3. Build image bằng [Dockerfile](../../production/backend/Dockerfile), gắn digest và SBOM; khởi động sau PostgreSQL/RabbitMQ/Keycloak theo dependency.
4. Chờ `/health/live` và `/health/ready`, sau đó chạy smoke qua nginx/reverse proxy thực.

## Smoke và quan sát

Smoke bắt buộc: Identity profile sync (kể cả replay cho user cũ), email xác thực/đặt lại mật khẩu/cảnh báo đổi mật khẩu theo template, in-app, push (khi FCM được bật), template version đồng thời, scheduled claim/retry sau lỗi, generic queue redelivery/DLQ, preference, phân trang và SignalR authorization. Mỗi lần chạy phải lưu thời gian, commit/image digest, environment, request đã che dữ liệu nhạy cảm, status/response, correlation ID và kết quả DB/event có thể đối chiếu. Theo dõi error rate, latency, DB locks, worker lag, queue depth và log authorization trong thời gian canary.

## Ma trận nghiệm thu theo chức năng

| ID | Smoke tối thiểu | Gate trước go-live | Rollback chức năng |
|---|---|---|---|
| <a id="NOTIFICATION-001"></a>[NOTIFICATION-001](02-ky-thuat.md#NOTIFICATION-001) | GET /api/notification-templates: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | dừng producer/worker mới; giữ delivery log và lịch pending để replay có kiểm soát |
| <a id="NOTIFICATION-002"></a>[NOTIFICATION-002](02-ky-thuat.md#NOTIFICATION-002) | GET /api/notification-templates/{id:guid}: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | dừng producer/worker mới; giữ delivery log và lịch pending để replay có kiểm soát |
| <a id="NOTIFICATION-003"></a>[NOTIFICATION-003](02-ky-thuat.md#NOTIFICATION-003) | GET /api/notification-templates/by-code/{code}: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | dừng producer/worker mới; giữ delivery log và lịch pending để replay có kiểm soát |
| <a id="NOTIFICATION-004"></a>[NOTIFICATION-004](02-ky-thuat.md#NOTIFICATION-004) | POST /api/notification-templates: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | dừng producer/worker mới; giữ delivery log và lịch pending để replay có kiểm soát |
| <a id="NOTIFICATION-005"></a>[NOTIFICATION-005](02-ky-thuat.md#NOTIFICATION-005) | PUT /api/notification-templates/{id:guid}: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | dừng producer/worker mới; giữ delivery log và lịch pending để replay có kiểm soát |
| <a id="NOTIFICATION-006"></a>[NOTIFICATION-006](02-ky-thuat.md#NOTIFICATION-006) | GET /api/notification-templates/{id:guid}/versions: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | dừng producer/worker mới; giữ delivery log và lịch pending để replay có kiểm soát |
| <a id="NOTIFICATION-007"></a>[NOTIFICATION-007](02-ky-thuat.md#NOTIFICATION-007) | GET /api/notification-templates/{id:guid}/versions/{versionId:guid}: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | dừng producer/worker mới; giữ delivery log và lịch pending để replay có kiểm soát |
| <a id="NOTIFICATION-008"></a>[NOTIFICATION-008](02-ky-thuat.md#NOTIFICATION-008) | POST /api/notification-templates/{id:guid}/versions: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | dừng producer/worker mới; giữ delivery log và lịch pending để replay có kiểm soát |
| <a id="NOTIFICATION-009"></a>[NOTIFICATION-009](02-ky-thuat.md#NOTIFICATION-009) | POST /api/internal/signalr/send: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | dừng producer/worker mới; giữ delivery log và lịch pending để replay có kiểm soát |
| <a id="NOTIFICATION-010"></a>[NOTIFICATION-010](02-ky-thuat.md#NOTIFICATION-010) | GET /api/preferences: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | dừng producer/worker mới; giữ delivery log và lịch pending để replay có kiểm soát |
| <a id="NOTIFICATION-011"></a>[NOTIFICATION-011](02-ky-thuat.md#NOTIFICATION-011) | PUT /api/preferences: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | dừng producer/worker mới; giữ delivery log và lịch pending để replay có kiểm soát |
| <a id="NOTIFICATION-012"></a>[NOTIFICATION-012](02-ky-thuat.md#NOTIFICATION-012) | POST /api/notifications: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | dừng producer/worker mới; giữ delivery log và lịch pending để replay có kiểm soát |
| <a id="NOTIFICATION-013"></a>[NOTIFICATION-013](02-ky-thuat.md#NOTIFICATION-013) | POST /api/notifications/preview: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | dừng producer/worker mới; giữ delivery log và lịch pending để replay có kiểm soát |
| <a id="NOTIFICATION-014"></a>[NOTIFICATION-014](02-ky-thuat.md#NOTIFICATION-014) | POST /api/notifications/schedule: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | dừng producer/worker mới; giữ delivery log và lịch pending để replay có kiểm soát |
| <a id="NOTIFICATION-015"></a>[NOTIFICATION-015](02-ky-thuat.md#NOTIFICATION-015) | DELETE /api/notifications/schedule/{scheduleId:guid}: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | dừng producer/worker mới; giữ delivery log và lịch pending để replay có kiểm soát |
| <a id="NOTIFICATION-016"></a>[NOTIFICATION-016](02-ky-thuat.md#NOTIFICATION-016) | GET /api/notifications: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | dừng producer/worker mới; giữ delivery log và lịch pending để replay có kiểm soát |
| <a id="NOTIFICATION-017"></a>[NOTIFICATION-017](02-ky-thuat.md#NOTIFICATION-017) | PUT /api/notifications/{notificationId:guid}/read: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | dừng producer/worker mới; giữ delivery log và lịch pending để replay có kiểm soát |
| <a id="NOTIFICATION-018"></a>[NOTIFICATION-018](02-ky-thuat.md#NOTIFICATION-018) | GET /api/notifications/stats: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | dừng producer/worker mới; giữ delivery log và lịch pending để replay có kiểm soát |
| <a id="NOTIFICATION-019"></a>[NOTIFICATION-019](02-ky-thuat.md#NOTIFICATION-019) | GET /api/notifications/query: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | dừng producer/worker mới; giữ delivery log và lịch pending để replay có kiểm soát |
| <a id="NOTIFICATION-020"></a>[NOTIFICATION-020](02-ky-thuat.md#NOTIFICATION-020) | GET /api/notifications/query/unread-count: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | dừng producer/worker mới; giữ delivery log và lịch pending để replay có kiểm soát |
| <a id="NOTIFICATION-021"></a>[NOTIFICATION-021](02-ky-thuat.md#NOTIFICATION-021) | POST /api/device-tokens: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | dừng producer/worker mới; giữ delivery log và lịch pending để replay có kiểm soát |
| <a id="NOTIFICATION-022"></a>[NOTIFICATION-022](02-ky-thuat.md#NOTIFICATION-022) | DELETE /api/device-tokens/{token}: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | dừng producer/worker mới; giữ delivery log và lịch pending để replay có kiểm soát |
| <a id="NOTIFICATION-023"></a>[NOTIFICATION-023](02-ky-thuat.md#NOTIFICATION-023) | GET /api/device-tokens: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | dừng producer/worker mới; giữ delivery log và lịch pending để replay có kiểm soát |
| <a id="NOTIFICATION-024"></a>[NOTIFICATION-024](02-ky-thuat.md#NOTIFICATION-024) | Gửi email qua Brevo: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | dừng producer/worker mới; giữ delivery log và lịch pending để replay có kiểm soát |
| <a id="NOTIFICATION-025"></a>[NOTIFICATION-025](02-ky-thuat.md#NOTIFICATION-025) | Adapter nội bộ; không public send SMS: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | Giữ feature flag/route tắt; không tạo dữ liệu mới |
| <a id="NOTIFICATION-026"></a>[NOTIFICATION-026](02-ky-thuat.md#NOTIFICATION-026) | Gửi push FCM và vô hiệu token lỗi: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | dừng producer/worker mới; giữ delivery log và lịch pending để replay có kiểm soát |
| <a id="NOTIFICATION-027"></a>[NOTIFICATION-027](02-ky-thuat.md#NOTIFICATION-027) | Worker gửi thông báo theo lịch: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | dừng producer/worker mới; giữ delivery log và lịch pending để replay có kiểm soát |
| <a id="NOTIFICATION-028"></a>[NOTIFICATION-028](02-ky-thuat.md#NOTIFICATION-028) | Tiếp nhận generic notification qua RabbitMQ: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | dừng producer/worker mới; giữ delivery log và lịch pending để replay có kiểm soát |

## Rollback và go-live

1. Trước deploy: xác nhận backup/restore, migration forward/down, tương thích N-1, quota và dashboard/alert.
2. Canary một instance/nhóm actor; kiểm tra smoke và chỉ số trên.
3. Nếu vượt ngưỡng lỗi hoặc sai dữ liệu: ngừng traffic/worker tạo mới, thực hiện dừng producer/worker mới; giữ delivery log và lịch pending để replay có kiểm soát.
4. Sau rollback: giữ ledger/outbox/inbox/audit, đối soát tác dụng phụ ngoài hệ thống và viết incident record.
5. Chỉ đánh dấu chức năng “đầy đủ” khi bằng chứng runtime được liên kết vào đúng ID trong tài liệu.
