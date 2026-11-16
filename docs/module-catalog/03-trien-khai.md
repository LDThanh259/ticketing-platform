# Catalog — triển khai và nghiệm thu

> Phạm vi là artefact production. Các lệnh dưới đây là runbook cần chạy trong CI/staging; audit này không thực thi build, migration, seed hay deploy.

## Điều kiện và cấu hình

- Runtime: .NET 10 cho backend; Node 24/nginx cho frontend; PostgreSQL 16 và RabbitMQ 3.13 theo compose production.
- Cấu hình liên quan: ConnectionStrings__Default, Media__PublicBaseUrl, AutoApproveEvents.
- Secret chỉ cấp qua secret manager/environment ở thời điểm chạy; không commit và không in ra log.
- Database/context: CatalogDbContext.
- Project/artefact: [Ticketing.Catalog.csproj](../../production/backend/src/Modules/Ticketing.Catalog/Ticketing.Catalog.csproj).

## Môi trường mẫu

- Local: Windows/macOS/Linux có Docker; hoặc .NET SDK 9 và Node.js 24 cài trực tiếp. Dependency dùng PostgreSQL 16, RabbitMQ 3.13 và Keycloak theo cấu hình dự án.
- Staging/production: Linux container, filesystem/bucket bền vững cho media, TLS tại ingress, đồng bộ UTC/NTP, secret manager, backup và telemetry tập trung.
- Không dùng credential mặc định của compose cho staging/production.

| Biến | Giá trị mẫu không chứa secret thật |
|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Production` |
| `ConnectionStrings__Default` | `Host=<db-host>;...` |
| `AutoApproveEvents` | `false` |
| `Media__PublicBaseUrl` | `https://<public-host>/api/media` |

Lệnh migration staging/production phải chạy qua job riêng, sau khi review SQL: `dotnet ef database update --project production/backend/src/Modules/Ticketing.Catalog/Ticketing.Catalog.csproj --startup-project production/backend/src/Ticketing.Api/Ticketing.Api.csproj --context CatalogDbContext`. Không chạy đồng thời trên nhiều API instance.

## Local, staging và production

1. Local: tạo file environment riêng đã bị ignore, khởi động dependency bằng compose, migrate database phát triển, chạy API/frontend và smoke các ID của module.
2. Staging: build image đúng commit, restore bản sao dữ liệu đã che, chạy migration job, deploy API/worker/frontend và lưu bằng chứng acceptance.
3. Production: backup/restore-check, deploy canary bằng image digest đã qua staging, chạy smoke chỉ với dữ liệu kiểm soát rồi tăng traffic theo chỉ số.

## CI/CD

Pipeline phải build artefact production, chạy test phù hợp, kiểm tra migration SQL và secret/dependency scan, đẩy image theo digest, deploy staging, chạy smoke theo ID, giữ approval production và có bước rollback image. Đường dẫn CI hiện phải được rà lại theo project thật trong `production/backend/src/Ticketing.Api`; không dùng entry point legacy.


## Build, migration và khởi động

1. Restore/build từ project thật `production/backend/src/Ticketing.Api/Ticketing.Api.csproj`; không dùng đường dẫn solution gốc đang trỏ project cũ.
2. Sinh SQL idempotent/review từ context `CatalogDbContext` với module project [Ticketing.Catalog.csproj](../../production/backend/src/Modules/Ticketing.Catalog/Ticketing.Catalog.csproj) và startup project `production/backend/src/Ticketing.Api/Ticketing.Api.csproj`; backup rồi áp dụng staging trước production.
3. Build image bằng [Dockerfile](../../production/backend/Dockerfile), gắn digest và SBOM; khởi động sau PostgreSQL/RabbitMQ/Keycloak theo dependency.
4. Chờ `/health/live` và `/health/ready`, sau đó chạy smoke qua nginx/reverse proxy thực.

## Smoke và quan sát

Smoke bắt buộc: public events, create/update venue-event-show-ticket type, submit và outbox. Mỗi lần chạy phải lưu thời gian, commit/image digest, environment, request đã che dữ liệu nhạy cảm, status/response, correlation ID và kết quả DB/event có thể đối chiếu. Theo dõi error rate, latency, DB locks, worker lag, queue depth và log authorization trong thời gian canary.

## Ma trận nghiệm thu theo chức năng

| ID | Smoke tối thiểu | Gate trước go-live | Rollback chức năng |
|---|---|---|---|
| <a id="CATALOG-001"></a>[CATALOG-001](02-ky-thuat.md#CATALOG-001) | POST /api/catalog/venues: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | ngừng publish, rollback ứng dụng; không xóa sự kiện đã public |
| <a id="CATALOG-002"></a>[CATALOG-002](02-ky-thuat.md#CATALOG-002) | PUT /api/catalog/venues/{id:guid}: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | ngừng publish, rollback ứng dụng; không xóa sự kiện đã public |
| <a id="CATALOG-003"></a>[CATALOG-003](02-ky-thuat.md#CATALOG-003) | GET /api/catalog/venues/{id:guid}: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | ngừng publish, rollback ứng dụng; không xóa sự kiện đã public |
| <a id="CATALOG-004"></a>[CATALOG-004](02-ky-thuat.md#CATALOG-004) | POST /api/catalog/shows/{showId:guid}/ticket-types: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | ngừng publish, rollback ứng dụng; không xóa sự kiện đã public |
| <a id="CATALOG-005"></a>[CATALOG-005](02-ky-thuat.md#CATALOG-005) | PUT /api/catalog/ticket-types/{id:guid}: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | ngừng publish, rollback ứng dụng; không xóa sự kiện đã public |
| <a id="CATALOG-006"></a>[CATALOG-006](02-ky-thuat.md#CATALOG-006) | POST /api/catalog/ticket-types/{id:guid}/close: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | ngừng publish, rollback ứng dụng; không xóa sự kiện đã public |
| <a id="CATALOG-007"></a>[CATALOG-007](02-ky-thuat.md#CATALOG-007) | POST /api/catalog/events/{eventId:guid}/shows: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | ngừng publish, rollback ứng dụng; không xóa sự kiện đã public |
| <a id="CATALOG-008"></a>[CATALOG-008](02-ky-thuat.md#CATALOG-008) | POST /api/catalog/shows/{showId:guid}/cancel: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | ngừng publish, rollback ứng dụng; không xóa sự kiện đã public |
| <a id="CATALOG-009"></a>[CATALOG-009](02-ky-thuat.md#CATALOG-009) | GET /api/catalog/events: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | ngừng publish, rollback ứng dụng; không xóa sự kiện đã public |
| <a id="CATALOG-010"></a>[CATALOG-010](02-ky-thuat.md#CATALOG-010) | GET /api/catalog/events/{id:guid}: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | ngừng publish, rollback ứng dụng; không xóa sự kiện đã public |
| <a id="CATALOG-011"></a>[CATALOG-011](02-ky-thuat.md#CATALOG-011) | GET /api/catalog/events/mine: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | ngừng publish, rollback ứng dụng; không xóa sự kiện đã public |
| <a id="CATALOG-012"></a>[CATALOG-012](02-ky-thuat.md#CATALOG-012) | GET /api/catalog/events/mine/{id:guid}: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | ngừng publish, rollback ứng dụng; không xóa sự kiện đã public |
| <a id="CATALOG-013"></a>[CATALOG-013](02-ky-thuat.md#CATALOG-013) | POST /api/catalog/events: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | ngừng publish, rollback ứng dụng; không xóa sự kiện đã public |
| <a id="CATALOG-014"></a>[CATALOG-014](02-ky-thuat.md#CATALOG-014) | PUT /api/catalog/events/{id:guid}: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | ngừng publish, rollback ứng dụng; không xóa sự kiện đã public |
| <a id="CATALOG-015"></a>[CATALOG-015](02-ky-thuat.md#CATALOG-015) | POST /api/catalog/events/{id:guid}/submit: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | ngừng publish, rollback ứng dụng; không xóa sự kiện đã public |
| <a id="CATALOG-016"></a>[CATALOG-016](02-ky-thuat.md#CATALOG-016) | POST /api/catalog/events/{id:guid}/cancel: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | ngừng publish, rollback ứng dụng; không xóa sự kiện đã public |
| <a id="CATALOG-017"></a>[CATALOG-017](02-ky-thuat.md#CATALOG-017) | POST /api/catalog/events/{id}/review: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | Giữ feature flag/route tắt; không tạo dữ liệu mới |
| <a id="CATALOG-018"></a>[CATALOG-018](02-ky-thuat.md#CATALOG-018) | Tự cập nhật trạng thái suất diễn: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | ngừng publish, rollback ứng dụng; không xóa sự kiện đã public |
| <a id="CATALOG-019"></a>[CATALOG-019](02-ky-thuat.md#CATALOG-019) | Đóng/mở bán hạng vé theo thời gian: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | ngừng publish, rollback ứng dụng; không xóa sự kiện đã public |
| <a id="CATALOG-020"></a>[CATALOG-020](02-ky-thuat.md#CATALOG-020) | Hoàn tất event khi mọi show kết thúc: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | ngừng publish, rollback ứng dụng; không xóa sự kiện đã public |

## Rollback và go-live

1. Trước deploy: xác nhận backup/restore, migration forward/down, tương thích N-1, quota và dashboard/alert.
2. Canary một instance/nhóm actor; kiểm tra smoke và chỉ số trên.
3. Nếu vượt ngưỡng lỗi hoặc sai dữ liệu: ngừng traffic/worker tạo mới, thực hiện ngừng publish, rollback ứng dụng; không xóa sự kiện đã public.
4. Sau rollback: giữ ledger/outbox/inbox/audit, đối soát tác dụng phụ ngoài hệ thống và viết incident record.
5. Chỉ đánh dấu chức năng “đầy đủ” khi bằng chứng runtime được liên kết vào đúng ID trong tài liệu.
