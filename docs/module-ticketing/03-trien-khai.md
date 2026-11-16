# Ticketing — triển khai và nghiệm thu

> Phạm vi là artefact production. Các lệnh dưới đây là runbook cần chạy trong CI/staging; audit này không thực thi build, migration, seed hay deploy.

## Điều kiện và cấu hình

- Runtime: .NET 10 cho backend; Node 24/nginx cho frontend; PostgreSQL 16 và RabbitMQ 3.13 theo compose production.
- Cấu hình liên quan: ConnectionStrings__Default, Ticketing__QrSigningKeyId, Ticketing__QrSigningPrivateKey (đề xuất qua secret store).
- Secret chỉ cấp qua secret manager/environment ở thời điểm chạy; không commit và không in ra log.
- Database/context: TicketingDbContext (đề xuất).
- Project/artefact: [Ticketing.Ticketing.csproj](../../production/backend/src/Modules/Ticketing.Ticketing/Ticketing.Ticketing.csproj).

## Môi trường mẫu

- Local: Windows/macOS/Linux có Docker; hoặc .NET SDK 10 và Node.js 24 cài trực tiếp. Dependency dùng PostgreSQL 16, RabbitMQ 3.13 và Keycloak theo cấu hình dự án.
- Staging/production: Linux container, filesystem/bucket bền vững cho media, TLS tại ingress, đồng bộ UTC/NTP, secret manager, backup và telemetry tập trung.
- Không dùng credential mặc định của compose cho staging/production.

| Biến | Giá trị mẫu không chứa secret thật |
|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Production` |
| `ConnectionStrings__Default` | `Host=<db-host>;...` |
| `Ticketing__QrSigningKeyId` | `<key-id>` |
| `Ticketing__QrSigningPrivateKey` | `<secret-reference>` |

Chưa có DbContext production hoàn chỉnh cho module này; không được chạy migration giả định. Hoàn thiện schema/rollback trong feature tương ứng trước khi tạo migration đầu tiên.

## Local, staging và production

1. Local: tạo file environment riêng đã bị ignore, khởi động dependency bằng compose, để API áp dụng migrations hiện có, chạy API/ticket-issuance worker/frontend và smoke các ID của module.
2. Staging: build image đúng commit, restore bản sao dữ liệu đã che, xác nhận schema hiện có, deploy API/worker/frontend và lưu bằng chứng acceptance.
3. Production: backup/restore-check, deploy canary bằng image digest đã qua staging, chạy smoke chỉ với dữ liệu kiểm soát rồi tăng traffic theo chỉ số.

## CI/CD

Pipeline phải build artefact production, chạy test phù hợp, kiểm tra migration SQL và secret/dependency scan, đẩy image theo digest, deploy staging, chạy smoke theo ID, giữ approval production và có bước rollback image. Đường dẫn CI hiện phải được rà lại theo project thật trong `production/backend/src/Ticketing.Api`; không dùng entry point legacy.


## Build, migration và khởi động

1. Restore/build `Ticketing.Api.csproj` và `Ticketing.TicketIssuance.Worker.csproj`; worker là target riêng trong [Dockerfile](../../production/backend/Dockerfile). Không dùng đường dẫn solution gốc đang trỏ project cũ.
2. Nhánh này không thêm schema migration: `inbox_messages`, `outbox_messages`, `tickets` và `ticket_issuance_failures` đã có. API bootstrap tiếp tục quản lý migrations; worker đợi schema trước khi consume.
3. Gắn digest/SBOM và khởi động PostgreSQL, RabbitMQ, API cùng `ticket-issuance-worker`. API không phụ thuộc health của worker; Outbox giữ message nếu broker/worker tạm thời không sẵn sàng.
4. Chờ API `/health/live` và `/health/ready`, worker `/health/ready`, sau đó chạy smoke qua nginx/reverse proxy thực. Worker chỉ báo ready khi đã consume queue.

## Smoke và quan sát

Smoke bắt buộc: paid event lặp, số vé đúng admission units, QR verify và revoke. Mỗi lần chạy phải lưu thời gian, commit/image digest, environment, request đã che dữ liệu nhạy cảm, status/response, correlation ID và kết quả DB/event có thể đối chiếu. Theo dõi error rate, latency, DB locks, worker lag, queue depth và log authorization trong thời gian canary.

## Ma trận nghiệm thu theo chức năng

| ID | Smoke tối thiểu | Gate trước go-live | Rollback chức năng |
|---|---|---|---|
| <a id="TICKETING-001"></a>[TICKETING-001](02-ky-thuat.md#TICKETING-001) | Outbox → dedicated RabbitMQ ticket queue → worker: happy path, chỉ khi Paid, duplicate + concurrent (PostgreSQL thật), durable retry/DLQ; không có public POST phát vé | Cần chạy suite local/CI, sau đó staging evidence, tương thích N-1, smoke 2 replica, phần **đọc** ghế ở check-in (Prompt 9), và consumer `payment.refunded` để thu hồi vé (TICKETING-003) | Giữ schema và queue bền vững; rollback binary API theo quy trình dưới đây, không xóa Outbox/Inbox hoặc purge RabbitMQ queue |
| <a id="TICKETING-002"></a>[TICKETING-002](02-ky-thuat.md#TICKETING-002) | GET /api/tickets; GET /api/tickets/{id}: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | Giữ feature flag/route tắt; không tạo dữ liệu mới |
| <a id="TICKETING-003"></a>[TICKETING-003](02-ky-thuat.md#TICKETING-003) | POST /api/admin/tickets/{id}/revoke: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | Giữ feature flag/route tắt; không tạo dữ liệu mới |

## Rollback và go-live

1. Trước deploy: xác nhận backup/restore, schema hiện có, tương thích N-1, quota và dashboard/alert. Không có migration mới trong nhánh này.
2. Deploy worker cùng image với API; xác nhận `/health/ready` và queue durable đã được khai báo trước khi bật nhận traffic phiên bản mới.
3. Canary; theo dõi Outbox backlog, RabbitMQ backlog/unacked/DLQ, latency và số ticket theo order.
4. Nếu rollback API về direct Outbox consumer cũ, để worker mới chạy tới khi queue chính/retry/unacked đã drain. Không xóa queue hoặc ledger; event chưa publish có thể do API cũ tiếp tục xử lý.
5. Sau rollback giữ Outbox/Inbox/audit, đối soát order/ticket/refund và ghi incident. Chỉ đánh dấu chức năng “đầy đủ” khi có bằng chứng runtime staging.
