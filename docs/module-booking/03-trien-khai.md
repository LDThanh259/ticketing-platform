# Booking — triển khai và nghiệm thu

> Phạm vi là artefact production. Các lệnh dưới đây là runbook cần chạy trong CI/staging; audit này không thực thi build, migration, seed hay deploy.

## Điều kiện và cấu hình

- Runtime: .NET 10 cho backend; Node 24/nginx cho frontend; PostgreSQL 16 và RabbitMQ 3.13 theo compose production.
- Cấu hình liên quan: ConnectionStrings__Default, Inventory__HoldTtlMinutes.
- Secret chỉ cấp qua secret manager/environment ở thời điểm chạy; không commit và không in ra log.
- Database/context: BookingDbContext.
- Project/artefact: [Ticketing.Booking.csproj](../../production/backend/src/Modules/Ticketing.Booking/Ticketing.Booking.csproj).

## Môi trường mẫu

- Local: Windows/macOS/Linux có Docker; hoặc .NET SDK 9 và Node.js 24 cài trực tiếp. Dependency dùng PostgreSQL 16, RabbitMQ 3.13 và Keycloak theo cấu hình dự án.
- Staging/production: Linux container, filesystem/bucket bền vững cho media, TLS tại ingress, đồng bộ UTC/NTP, secret manager, backup và telemetry tập trung.
- Không dùng credential mặc định của compose cho staging/production.

| Biến | Giá trị mẫu không chứa secret thật |
|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Production` |
| `ConnectionStrings__Default` | `Host=<db-host>;...` |
| `Inventory__HoldTtlMinutes` | `15` |

Lệnh migration staging/production phải chạy qua job riêng, sau khi review SQL: `dotnet ef database update --project production/backend/src/Modules/Ticketing.Booking/Ticketing.Booking.csproj --startup-project production/backend/src/Ticketing.Api/Ticketing.Api.csproj --context BookingDbContext`. Không chạy đồng thời trên nhiều API instance.

## Local, staging và production

1. Local: tạo file environment riêng đã bị ignore, khởi động dependency bằng compose, migrate database phát triển, chạy API/frontend và smoke các ID của module.
2. Staging: build image đúng commit, restore bản sao dữ liệu đã che, chạy migration job, deploy API/worker/frontend và lưu bằng chứng acceptance.
3. Production: backup/restore-check, deploy canary bằng image digest đã qua staging, chạy smoke chỉ với dữ liệu kiểm soát rồi tăng traffic theo chỉ số.

## CI/CD

Pipeline phải build artefact production, chạy test phù hợp, kiểm tra migration SQL và secret/dependency scan, đẩy image theo digest, deploy staging, chạy smoke theo ID, giữ approval production và có bước rollback image. Đường dẫn CI hiện phải được rà lại theo project thật trong `production/backend/src/Ticketing.Api`; không dùng entry point legacy.


## Build, migration và khởi động

1. Restore/build từ project thật `production/backend/src/Ticketing.Api/Ticketing.Api.csproj`; không dùng đường dẫn solution gốc đang trỏ project cũ.
2. Review và áp dụng migration `20260823121358_InitialBookingSchema` bằng migration job có kiểm soát; composition root hiện không đưa `BookingDbContext` vào bootstrap, nên phải thử cả empty DB lẫn upgrade/restore trước khi mở chức năng.
3. Build image bằng [Dockerfile](../../production/backend/Dockerfile), gắn digest và SBOM; khởi động sau PostgreSQL/RabbitMQ/Keycloak theo dependency.
4. Chờ `/health/live` và `/health/ready`, sau đó chạy smoke qua nginx/reverse proxy thực.

## Smoke và quan sát

Smoke bắt buộc: hold atomic, idempotency replay/conflict, expiry/confirm và ownership. Mỗi lần chạy phải lưu thời gian, commit/image digest, environment, request đã che dữ liệu nhạy cảm, status/response, correlation ID và kết quả DB/event có thể đối chiếu. Theo dõi error rate, latency, DB locks, worker lag, queue depth và log authorization trong thời gian canary.

## Ma trận nghiệm thu theo chức năng

> **Trạng thái code (2026-09-26)** — cột "Gate trước go-live" bên dưới vẫn **chưa** đạt:
> cần smoke trên môi trường thật, không chỉ test tự động. BOOKING-003..007 đã có route
> public mount tại `/api/booking/*` và đã có integration test trên PostgreSQL thật
> (`production/tests/Ticketing.InventoryBooking.Tests/BookingPublicApiTests.cs`, 44 case xanh);
> contract chốt nằm ở [02-ky-thuat.md → Public Booking API](02-ky-thuat.md#BOOKING-PUBLIC-API).
> Chưa đạt: migration `20260823121358_InitialBookingSchema` chưa được áp dụng có kiểm soát
> trên môi trường đích, chưa có smoke qua reverse proxy, chưa có E2E, chưa có bằng chứng
> thanh toán sandbox. Xem `docs/reports/2026-09-26-BACKEND-booking-public-api.md`.

| ID | Smoke tối thiểu | Gate trước go-live | Rollback chức năng |
|---|---|---|---|
| <a id="BOOKING-001"></a>[BOOKING-001](02-ky-thuat.md#BOOKING-001) | Tạo hold cho ghế và GA: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | dừng nhận hold mới; chờ hoặc release hold có kiểm soát; giữ nguyên schema/ledger Booking |
| <a id="BOOKING-002"></a>[BOOKING-002](02-ky-thuat.md#BOOKING-002) | Replay và xung đột idempotency hold: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | dừng nhận hold mới; chờ hoặc release hold có kiểm soát; giữ nguyên schema/ledger Booking |
| <a id="BOOKING-003"></a>[BOOKING-003](02-ky-thuat.md#BOOKING-003) | POST /api/booking/holds: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | Giữ feature flag/route tắt; không tạo dữ liệu mới |
| <a id="BOOKING-004"></a>[BOOKING-004](02-ky-thuat.md#BOOKING-004) | GET /api/booking/holds/{id}: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | Giữ feature flag/route tắt; không tạo dữ liệu mới |
| <a id="BOOKING-005"></a>[BOOKING-005](02-ky-thuat.md#BOOKING-005) | DELETE /api/booking/holds/{id}: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | Giữ feature flag/route tắt; không tạo dữ liệu mới |
| <a id="BOOKING-006"></a>[BOOKING-006](02-ky-thuat.md#BOOKING-006) | POST /api/booking/orders: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | Giữ feature flag/route tắt; không tạo dữ liệu mới |
| <a id="BOOKING-007"></a>[BOOKING-007](02-ky-thuat.md#BOOKING-007) | GET /api/booking/orders và GET /api/booking/orders/{id}: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | Giữ feature flag/route tắt; không tạo dữ liệu mới |
| <a id="BOOKING-008"></a>[BOOKING-008](02-ky-thuat.md#BOOKING-008) | POST /internal/holds/{holdId:guid}/confirm: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | dừng nhận hold mới; chờ hoặc release hold có kiểm soát; giữ nguyên schema/ledger Booking |

## Rollback và go-live

1. Trước deploy: xác nhận backup/restore, migration forward/down, tương thích N-1, quota và dashboard/alert.
2. Canary một instance/nhóm actor; kiểm tra smoke và chỉ số trên.
3. Nếu vượt ngưỡng lỗi hoặc sai dữ liệu: ngừng traffic/worker tạo mới, dừng nhận hold mới; chờ hoặc release hold có kiểm soát và giữ nguyên schema/ledger Booking.
4. Sau rollback: giữ ledger/outbox/inbox/audit, đối soát tác dụng phụ ngoài hệ thống và viết incident record.
5. Chỉ đánh dấu chức năng “đầy đủ” khi bằng chứng runtime được liên kết vào đúng ID trong tài liệu.
