# Ticketing — triển khai và nghiệm thu

> Phạm vi là artefact production. Các lệnh dưới đây là runbook cần chạy trong CI/staging; audit này không thực thi build, migration, seed hay deploy.

## Điều kiện và cấu hình

- Runtime: .NET 10 cho backend; Node 24/nginx cho frontend; PostgreSQL 16 và RabbitMQ 3.13 theo compose production.
- Cấu hình liên quan: ConnectionStrings__Default, Ticketing__QrSigningKeyId, Ticketing__QrSigningPrivateKey (đề xuất qua secret store).
- Secret chỉ cấp qua secret manager/environment ở thời điểm chạy; không commit và không in ra log.
- Database/context: TicketingDbContext (đề xuất).
- Project/artefact: [Ticketing.Ticketing.csproj](../../production/backend/src/Modules/Ticketing.Ticketing/Ticketing.Ticketing.csproj).

## Môi trường mẫu

- Local: Windows/macOS/Linux có Docker; hoặc .NET SDK 9 và Node.js 24 cài trực tiếp. Dependency dùng PostgreSQL 16, RabbitMQ 3.13 và Keycloak theo cấu hình dự án.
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

1. Local: tạo file environment riêng đã bị ignore, khởi động dependency bằng compose, migrate database phát triển, chạy API/frontend và smoke các ID của module.
2. Staging: build image đúng commit, restore bản sao dữ liệu đã che, chạy migration job, deploy API/worker/frontend và lưu bằng chứng acceptance.
3. Production: backup/restore-check, deploy canary bằng image digest đã qua staging, chạy smoke chỉ với dữ liệu kiểm soát rồi tăng traffic theo chỉ số.

## CI/CD

Pipeline phải build artefact production, chạy test phù hợp, kiểm tra migration SQL và secret/dependency scan, đẩy image theo digest, deploy staging, chạy smoke theo ID, giữ approval production và có bước rollback image. Đường dẫn CI hiện phải được rà lại theo project thật trong `production/backend/src/Ticketing.Api`; không dùng entry point legacy.


## Build, migration và khởi động

1. Restore/build từ project thật `production/backend/src/Ticketing.Api/Ticketing.Api.csproj`; không dùng đường dẫn solution gốc đang trỏ project cũ.
2. Chưa được tự động migrate module này: TicketingDbContext (đề xuất). Tạo/review migration production và thử restore trước khi mở chức năng.
3. Build image bằng [Dockerfile](../../production/backend/Dockerfile), gắn digest và SBOM; khởi động sau PostgreSQL/RabbitMQ/Keycloak theo dependency.
4. Chờ `/health/live` và `/health/ready`, sau đó chạy smoke qua nginx/reverse proxy thực.

## Smoke và quan sát

Smoke bắt buộc: paid event lặp, số vé đúng admission units, QR verify và revoke. Mỗi lần chạy phải lưu thời gian, commit/image digest, environment, request đã che dữ liệu nhạy cảm, status/response, correlation ID và kết quả DB/event có thể đối chiếu. Theo dõi error rate, latency, DB locks, worker lag, queue depth và log authorization trong thời gian canary.

## Ma trận nghiệm thu theo chức năng

| ID | Smoke tối thiểu | Gate trước go-live | Rollback chức năng |
|---|---|---|---|
| <a id="TICKETING-001"></a>[TICKETING-001](02-ky-thuat.md#TICKETING-001) | Consumer `payment.confirmed`, không có public POST phát vé: happy path, owner scoping, chỉ khi Paid, duplicate + concurrent (PostgreSQL thật) — **đã chạy local 2026-09-27**; thêm smoke snapshot ghế D9/D10a (vé reserved có `InventoryUnitId`/`SeatLabel`/`SectionId`/`MapVersionId`, vé GA để null, allocation lệch số vé thì không phát vé) — **đã chạy local 2026-10-01** | Đã đóng ở mức **local** cho cả write-side snapshot ghế. **Còn thiếu:** staging evidence, migration/rollback trên DB dùng chung, tương thích N-1, smoke 2 replica, phần **đọc** ghế ở check-in (Prompt 9), và consumer `payment.refunded` để thu hồi vé (TICKETING-003) | Bảng `tickets` rỗng; `Down` migration đã rehearsal pass trên PostgreSQL 16 local. `Down` của `20260930163229_AddTicketSeatSnapshot` và `20261001155110_AddOrderItemSeatAllocation` **xóa cột/bảng có dữ liệu thật** ⇒ chỉ chạy trên DB scratch rỗng, production ưu tiên rollback binary giữ schema hoặc roll-forward |
| <a id="TICKETING-002"></a>[TICKETING-002](02-ky-thuat.md#TICKETING-002) | GET /api/tickets; GET /api/tickets/{id}: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | Giữ feature flag/route tắt; không tạo dữ liệu mới |
| <a id="TICKETING-003"></a>[TICKETING-003](02-ky-thuat.md#TICKETING-003) | POST /api/admin/tickets/{id}/revoke: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | Giữ feature flag/route tắt; không tạo dữ liệu mới |

## Rollback và go-live

1. Trước deploy: xác nhận backup/restore, migration forward/down, tương thích N-1, quota và dashboard/alert.
2. Canary một instance/nhóm actor; kiểm tra smoke và chỉ số trên.
3. Nếu vượt ngưỡng lỗi hoặc sai dữ liệu: ngừng traffic/worker tạo mới, thực hiện dừng phát hành mới; giữ dữ liệu vé đã phát hành và khóa signing key cũ để verify.
4. Sau rollback: giữ ledger/outbox/inbox/audit, đối soát tác dụng phụ ngoài hệ thống và viết incident record.
5. Chỉ đánh dấu chức năng “đầy đủ” khi bằng chứng runtime được liên kết vào đúng ID trong tài liệu.
