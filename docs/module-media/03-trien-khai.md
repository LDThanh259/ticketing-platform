# Media — triển khai và nghiệm thu

> Phạm vi là artefact production. Các lệnh dưới đây là runbook cần chạy trong CI/staging; audit này không thực thi build, migration, seed hay deploy.

## Điều kiện và cấu hình

- Runtime: .NET 10 cho backend; Node 24/nginx cho frontend; PostgreSQL 16 và RabbitMQ 3.13 theo compose production.
- Cấu hình liên quan: ConnectionStrings__Default, Media__StorageProvider, Media__StoragePath, Media__MaxFileSizeBytes, Minio__*, RabbitMQ__*.
- Secret chỉ cấp qua secret manager/environment ở thời điểm chạy; không commit và không in ra log.
- Database/context: MediaDbContext.
- Project/artefact: [Ticketing.Media.csproj](../../production/backend/src/Modules/Ticketing.Media/Ticketing.Media.csproj).

## Môi trường mẫu

- Local: Windows/macOS/Linux có Docker; hoặc .NET SDK 9 và Node.js 24 cài trực tiếp. Dependency dùng PostgreSQL 16, RabbitMQ 3.13 và Keycloak theo cấu hình dự án.
- Staging/production: Linux container, filesystem/bucket bền vững cho media, TLS tại ingress, đồng bộ UTC/NTP, secret manager, backup và telemetry tập trung.
- Không dùng credential mặc định của compose cho staging/production.

| Biến | Giá trị mẫu không chứa secret thật |
|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Production` |
| `ConnectionStrings__Default` | `Host=<db-host>;...` |
| `Media__StorageProvider` | `MinIO` |
| `Media__StoragePath` | `/app/App_Data/media` |
| `Minio__Endpoint` | `<object-store-host>` |
| `Minio__AccessKey` | `<secret>` |
| `Minio__SecretKey` | `<secret>` |

Lệnh migration staging/production phải chạy qua job riêng, sau khi review SQL: `dotnet ef database update --project production/backend/src/Modules/Ticketing.Media/Ticketing.Media.csproj --startup-project production/backend/src/Ticketing.Api/Ticketing.Api.csproj --context MediaDbContext`. Không chạy đồng thời trên nhiều API instance.

## Local, staging và production

1. Local: tạo file environment riêng đã bị ignore, khởi động dependency bằng compose, migrate database phát triển, chạy API/frontend và smoke các ID của module.
2. Staging: build image đúng commit, restore bản sao dữ liệu đã che, chạy migration job, deploy API/worker/frontend và lưu bằng chứng acceptance.
3. Production: backup/restore-check, deploy canary bằng image digest đã qua staging, chạy smoke chỉ với dữ liệu kiểm soát rồi tăng traffic theo chỉ số.

## CI/CD

Pipeline phải build artefact production, chạy test phù hợp, kiểm tra migration SQL và secret/dependency scan, đẩy image theo digest, deploy staging, chạy smoke theo ID, giữ approval production và có bước rollback image. Đường dẫn CI hiện phải được rà lại theo project thật trong `production/backend/src/Ticketing.Api`; không dùng entry point legacy.


## Build, migration và khởi động

1. Restore/build từ project thật `production/backend/src/Ticketing.Api/Ticketing.Api.csproj`; không dùng đường dẫn solution gốc đang trỏ project cũ.
2. Sinh SQL idempotent/review từ context `MediaDbContext` với module project [Ticketing.Media.csproj](../../production/backend/src/Modules/Ticketing.Media/Ticketing.Media.csproj) và startup project `production/backend/src/Ticketing.Api/Ticketing.Api.csproj`; backup rồi áp dụng staging trước production.
3. Build image bằng [Dockerfile](../../production/backend/Dockerfile), gắn digest và SBOM; khởi động sau PostgreSQL/RabbitMQ/Keycloak theo dependency.
4. Chờ `/health/live` và `/health/ready`, sau đó chạy smoke qua nginx/reverse proxy thực.

## Smoke và quan sát

Smoke bắt buộc: direct/presigned/multipart, MIME/checksum/ownership, download, delete, cleanup, transcode. Mỗi lần chạy phải lưu thời gian, commit/image digest, environment, request đã che dữ liệu nhạy cảm, status/response, correlation ID và kết quả DB/event có thể đối chiếu. Theo dõi error rate, latency, DB locks, worker lag, queue depth và log authorization trong thời gian canary.

## Ma trận nghiệm thu theo chức năng

| ID | Smoke tối thiểu | Gate trước go-live | Rollback chức năng |
|---|---|---|---|
| <a id="MEDIA-001"></a>[MEDIA-001](02-ky-thuat.md#MEDIA-001) | POST /api/media: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | giữ metadata và object; rollback ứng dụng, không xóa bucket/path dùng chung |
| <a id="MEDIA-002"></a>[MEDIA-002](02-ky-thuat.md#MEDIA-002) | POST /api/media/upload-intent: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | giữ metadata và object; rollback ứng dụng, không xóa bucket/path dùng chung |
| <a id="MEDIA-003"></a>[MEDIA-003](02-ky-thuat.md#MEDIA-003) | POST /api/media/{id:guid}/confirm: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | giữ metadata và object; rollback ứng dụng, không xóa bucket/path dùng chung |
| <a id="MEDIA-004"></a>[MEDIA-004](02-ky-thuat.md#MEDIA-004) | GET /api/media/{id:guid}: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | giữ metadata và object; rollback ứng dụng, không xóa bucket/path dùng chung |
| <a id="MEDIA-005"></a>[MEDIA-005](02-ky-thuat.md#MEDIA-005) | GET /api/media/{id:guid}/download: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | giữ metadata và object; rollback ứng dụng, không xóa bucket/path dùng chung |
| <a id="MEDIA-006"></a>[MEDIA-006](02-ky-thuat.md#MEDIA-006) | DELETE /api/media/{id:guid}: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | giữ metadata và object; rollback ứng dụng, không xóa bucket/path dùng chung |
| <a id="MEDIA-007"></a>[MEDIA-007](02-ky-thuat.md#MEDIA-007) | PUT /api/media/internal-upload/{**key}: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | giữ metadata và object; rollback ứng dụng, không xóa bucket/path dùng chung |
| <a id="MEDIA-008"></a>[MEDIA-008](02-ky-thuat.md#MEDIA-008) | GET /api/media/internal-download/{**key}: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | giữ metadata và object; rollback ứng dụng, không xóa bucket/path dùng chung |
| <a id="MEDIA-009"></a>[MEDIA-009](02-ky-thuat.md#MEDIA-009) | POST /api/media/large-upload/init: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | giữ metadata và object; rollback ứng dụng, không xóa bucket/path dùng chung |
| <a id="MEDIA-010"></a>[MEDIA-010](02-ky-thuat.md#MEDIA-010) | PUT /api/media/large-upload/{sessionId:guid}/parts/{partNumber:int}: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | giữ metadata và object; rollback ứng dụng, không xóa bucket/path dùng chung |
| <a id="MEDIA-011"></a>[MEDIA-011](02-ky-thuat.md#MEDIA-011) | GET /api/media/large-upload/{sessionId:guid}/parts: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | giữ metadata và object; rollback ứng dụng, không xóa bucket/path dùng chung |
| <a id="MEDIA-012"></a>[MEDIA-012](02-ky-thuat.md#MEDIA-012) | POST /api/media/large-upload/{sessionId:guid}/complete: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | giữ metadata và object; rollback ứng dụng, không xóa bucket/path dùng chung |
| <a id="MEDIA-013"></a>[MEDIA-013](02-ky-thuat.md#MEDIA-013) | DELETE /api/media/large-upload/{sessionId:guid}: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | giữ metadata và object; rollback ứng dụng, không xóa bucket/path dùng chung |
| <a id="MEDIA-014"></a>[MEDIA-014](02-ky-thuat.md#MEDIA-014) | GET /api/admin/media: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | giữ metadata và object; rollback ứng dụng, không xóa bucket/path dùng chung |
| <a id="MEDIA-015"></a>[MEDIA-015](02-ky-thuat.md#MEDIA-015) | Transcode video và thumbnail: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | Giữ feature flag/route tắt; không tạo dữ liệu mới |
| <a id="MEDIA-016"></a>[MEDIA-016](02-ky-thuat.md#MEDIA-016) | Dọn phiên upload hết hạn: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | giữ metadata và object; rollback ứng dụng, không xóa bucket/path dùng chung |
| <a id="MEDIA-017"></a>[MEDIA-017](02-ky-thuat.md#MEDIA-017) | Worker video RabbitMQ: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | giữ metadata và object; rollback ứng dụng, không xóa bucket/path dùng chung |

## Rollback và go-live

1. Trước deploy: xác nhận backup/restore, migration forward/down, tương thích N-1, quota và dashboard/alert.
2. Canary một instance/nhóm actor; kiểm tra smoke và chỉ số trên.
3. Nếu vượt ngưỡng lỗi hoặc sai dữ liệu: ngừng traffic/worker tạo mới, thực hiện giữ metadata và object; rollback ứng dụng, không xóa bucket/path dùng chung.
4. Sau rollback: giữ ledger/outbox/inbox/audit, đối soát tác dụng phụ ngoài hệ thống và viết incident record.
5. Chỉ đánh dấu chức năng “đầy đủ” khi bằng chứng runtime được liên kết vào đúng ID trong tài liệu.
