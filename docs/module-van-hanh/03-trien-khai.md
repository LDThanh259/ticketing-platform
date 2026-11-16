# Operations — triển khai và nghiệm thu

> Phạm vi là artefact production. Các lệnh dưới đây là runbook cần chạy trong CI/staging; audit này không thực thi build, migration, seed hay deploy.

## Điều kiện và cấu hình

- Runtime: .NET 10 cho backend; Node 24/nginx cho frontend; PostgreSQL 16 và RabbitMQ 3.13 theo compose production.
- Cấu hình liên quan: POSTGRES_*, RabbitMQ credentials, ASPNETCORE_ENVIRONMENT và toàn bộ secret module qua secret manager.
- Secret chỉ cấp qua secret manager/environment ở thời điểm chạy; không commit và không in ra log.
- Database/context: Tất cả DbContext.
- Project/artefact: [docker-compose.yml](../../production/docker-compose.yml).

## Môi trường mẫu

- Local: Windows/macOS/Linux có Docker; hoặc .NET SDK 9 và Node.js 24 cài trực tiếp. Dependency dùng PostgreSQL 16, RabbitMQ 3.13 và Keycloak theo cấu hình dự án.
- Staging/production: Linux container, filesystem/bucket bền vững cho media, TLS tại ingress, đồng bộ UTC/NTP, secret manager, backup và telemetry tập trung.
- Không dùng credential mặc định của compose cho staging/production.

| Biến | Giá trị mẫu không chứa secret thật |
|---|---|
| `POSTGRES_DB` | `<db>` |
| `POSTGRES_USER` | `<user>` |
| `POSTGRES_PASSWORD` | `<secret>` |
| `ASPNETCORE_ENVIRONMENT` | `Production` |
| `RabbitMQ__HostName` | `<rabbit-host>` |

Chưa có DbContext production hoàn chỉnh cho module này; không được chạy migration giả định. Hoàn thiện schema/rollback trong feature tương ứng trước khi tạo migration đầu tiên.

## Local, staging và production

1. Local: tạo file environment riêng đã bị ignore, khởi động dependency bằng compose, migrate database phát triển, chạy API/frontend và smoke các ID của module.
2. Staging: build image đúng commit, restore bản sao dữ liệu đã che, chạy migration job, deploy API/worker/frontend và lưu bằng chứng acceptance.
3. Production: backup/restore-check, deploy canary bằng image digest đã qua staging, chạy smoke chỉ với dữ liệu kiểm soát rồi tăng traffic theo chỉ số.

## CI/CD

Pipeline phải build artefact production, chạy test phù hợp, kiểm tra migration SQL và secret/dependency scan, đẩy image theo digest, deploy staging, chạy smoke theo ID, giữ approval production và có bước rollback image. Đường dẫn CI hiện phải được rà lại theo project thật trong `production/backend/src/Ticketing.Api`; không dùng entry point legacy.


## Build, migration và khởi động

1. Backend: `dotnet restore production/backend/src/Ticketing.Api/Ticketing.Api.csproj --locked-mode` nếu lockfile được duy trì, rồi build/publish Release cùng project.
2. Frontend: `npm ci` và `npm run build` trong `production/frontend`.
3. Migrate từng DbContext bằng đúng module project và startup project `production/backend/src/Ticketing.Api/Ticketing.Api.csproj`; lưu SQL/review/backup trước production.
4. Khởi động dependency, API rồi frontend; chờ readiness trước nhận traffic.

## Smoke và quan sát

Smoke bắt buộc: build sạch, migrate staging, start dependencies, health, luồng E2E, log/metrics/backup restore. Mỗi lần chạy phải lưu thời gian, commit/image digest, environment, request đã che dữ liệu nhạy cảm, status/response, correlation ID và kết quả DB/event có thể đối chiếu. Theo dõi error rate, latency, DB locks, worker lag, queue depth và log authorization trong thời gian canary.

## Ma trận nghiệm thu theo chức năng

| ID | Smoke tối thiểu | Gate trước go-live | Rollback chức năng |
|---|---|---|---|
| <a id="VAN_HANH-001"></a>[VAN_HANH-001](02-ky-thuat.md#VAN_HANH-001) | Build API và frontend production: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | giữ image trước, backup đã kiểm chứng restore, runbook roll-forward/rollback và freeze migration phá hủy |
| <a id="VAN_HANH-002"></a>[VAN_HANH-002](02-ky-thuat.md#VAN_HANH-002) | Migration và boot database sạch: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | giữ image trước, backup đã kiểm chứng restore, runbook roll-forward/rollback và freeze migration phá hủy |
| <a id="VAN_HANH-003"></a>[VAN_HANH-003](02-ky-thuat.md#VAN_HANH-003) | Chạy stack local và promotion staging: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | giữ image trước, backup đã kiểm chứng restore, runbook roll-forward/rollback và freeze migration phá hủy |
| <a id="VAN_HANH-004"></a>[VAN_HANH-004](02-ky-thuat.md#VAN_HANH-004) | Kiểm thử và nghiệm thu production: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | giữ image trước, backup đã kiểm chứng restore, runbook roll-forward/rollback và freeze migration phá hủy |
| <a id="VAN_HANH-005"></a>[VAN_HANH-005](02-ky-thuat.md#VAN_HANH-005) | Seed dữ liệu và kiểm tra seed: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | giữ image trước, backup đã kiểm chứng restore, runbook roll-forward/rollback và freeze migration phá hủy |
| <a id="VAN_HANH-006"></a>[VAN_HANH-006](02-ky-thuat.md#VAN_HANH-006) | Rollback và giám sát sau phát hành: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | giữ image trước, backup đã kiểm chứng restore, runbook roll-forward/rollback và freeze migration phá hủy |

## Rollback và go-live

1. Trước deploy: xác nhận backup/restore, migration forward/down, tương thích N-1, quota và dashboard/alert.
2. Canary một instance/nhóm actor; kiểm tra smoke và chỉ số trên.
3. Nếu vượt ngưỡng lỗi hoặc sai dữ liệu: ngừng traffic/worker tạo mới, thực hiện giữ image trước, backup đã kiểm chứng restore, runbook roll-forward/rollback và freeze migration phá hủy.
4. Sau rollback: giữ ledger/outbox/inbox/audit, đối soát tác dụng phụ ngoài hệ thống và viết incident record.
5. Chỉ đánh dấu chức năng “đầy đủ” khi bằng chứng runtime được liên kết vào đúng ID trong tài liệu.
