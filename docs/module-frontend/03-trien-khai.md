# Frontend — triển khai và nghiệm thu

> Phạm vi là artefact production. Acceptance local ngày 2026-09-19 đã chạy; chưa có migration/seed/deploy hoặc runtime/staging evidence.

## Điều kiện và cấu hình

- Runtime: .NET 10 cho backend; Node 24/nginx cho frontend; PostgreSQL 16 và RabbitMQ 3.13 theo compose production.
- Cấu hình liên quan: VITE_API_BASE_URL, VITE_SIGNALR_BASE_URL; giá trị public, không chứa secret.
- Secret chỉ cấp qua secret manager/environment ở thời điểm chạy; không commit và không in ra log.
- Database/context: Không có.
- Project/artefact: [package.json](../../production/frontend/package.json).

## Môi trường mẫu

- Local: Windows/macOS/Linux có Docker; hoặc .NET SDK 9 và Node.js 24 cài trực tiếp. Dependency dùng PostgreSQL 16, RabbitMQ 3.13 và Keycloak theo cấu hình dự án.
- Staging/production: Linux container, filesystem/bucket bền vững cho media, TLS tại ingress, đồng bộ UTC/NTP, secret manager, backup và telemetry tập trung.
- Không dùng credential mặc định của compose cho staging/production.

| Biến | Giá trị mẫu không chứa secret thật |
|---|---|
| `VITE_API_BASE_URL` | `/api` |
| `VITE_SIGNALR_BASE_URL` | `/hubs` |

Chưa có DbContext production hoàn chỉnh cho module này; không được chạy migration giả định. Hoàn thiện schema/rollback trong feature tương ứng trước khi tạo migration đầu tiên.

## Local, staging và production

1. Local: tạo file environment riêng đã bị ignore, khởi động dependency bằng compose, migrate database phát triển, chạy API/frontend và smoke các ID của module.
2. Staging: build image đúng commit, restore bản sao dữ liệu đã che, chạy migration job, deploy API/worker/frontend và lưu bằng chứng acceptance.
3. Production: backup/restore-check, deploy canary bằng image digest đã qua staging, chạy smoke chỉ với dữ liệu kiểm soát rồi tăng traffic theo chỉ số.

## CI/CD

Pipeline phải build artefact production, chạy test phù hợp, kiểm tra migration SQL và secret/dependency scan, đẩy image theo digest, deploy staging, chạy smoke theo ID, giữ approval production và có bước rollback image. Đường dẫn CI hiện phải được rà lại theo project thật trong `production/backend/src/Ticketing.Api`; không dùng entry point legacy.


## Build, migration và khởi động

1. Chạy `npm ci` trong `production/frontend` với lockfile đã review.
2. Chạy `npm run build`; kiểm tra bundle không chứa secret và route fallback của nginx.
3. Build image từ `production/frontend/Dockerfile`, gắn digest bất biến.
4. Triển khai sau khi API tương thích contract; smoke qua reverse proxy thật.

## Smoke và quan sát

Smoke bắt buộc: login, route public/admin/organizer, create/edit event, map save/relink, reconnect realtime. Mỗi lần chạy phải lưu thời gian, commit/image digest, environment, request đã che dữ liệu nhạy cảm, status/response, correlation ID và kết quả DB/event có thể đối chiếu. Theo dõi error rate, latency, DB locks, worker lag, queue depth và log authorization trong thời gian canary.

## Ma trận nghiệm thu theo chức năng

| ID | Smoke tối thiểu | Gate trước go-live | Rollback chức năng |
|---|---|---|---|
| <a id="FRONTEND-001"></a>[FRONTEND-001](02-ky-thuat.md#FRONTEND-001) | Routing và bảo vệ trang: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | phục hồi bundle/nginx image trước; cache-bust asset; API phải tương thích contract cũ |
| <a id="FRONTEND-002"></a>[FRONTEND-002](02-ky-thuat.md#FRONTEND-002) | Trang chủ và phân nhóm sự kiện: API-only, nhóm category, loading/error/empty/retry | Local frontend build/test pass; còn staging smoke và regression luồng phụ thuộc | phục hồi bundle/nginx image trước; cache-bust asset; API phải tương thích contract cũ |
| <a id="FRONTEND-003"></a>[FRONTEND-003](02-ky-thuat.md#FRONTEND-003) | Tìm kiếm/lọc/phân trang server-side với URL state và UTC date contract | Local frontend + Catalog tests pass; còn staging contract/performance smoke | phục hồi bundle/nginx image trước; cache-bust asset; API phải tương thích contract cũ |
| <a id="FRONTEND-004"></a>[FRONTEND-004](02-ky-thuat.md#FRONTEND-004) | Public detail, 404 distinction, sanitizer, public-image policy, optional map/media | Local frontend + Catalog + Media tests pass; còn staging/reverse-proxy smoke và checkout gate | phục hồi bundle/nginx image trước; cache-bust asset; API phải tương thích contract cũ |
| <a id="FRONTEND-005"></a>[FRONTEND-005](02-ky-thuat.md#FRONTEND-005) | Tạo sự kiện qua wizard: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | phục hồi bundle/nginx image trước; cache-bust asset; API phải tương thích contract cũ |
| <a id="FRONTEND-006"></a>[FRONTEND-006](02-ky-thuat.md#FRONTEND-006) | Sửa lịch và hạng vé trong wizard: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | phục hồi bundle/nginx image trước; cache-bust asset; API phải tương thích contract cũ |
| <a id="FRONTEND-007"></a>[FRONTEND-007](02-ky-thuat.md#FRONTEND-007) | Danh sách sự kiện của organizer: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | phục hồi bundle/nginx image trước; cache-bust asset; API phải tương thích contract cũ |
| <a id="FRONTEND-008"></a>[FRONTEND-008](02-ky-thuat.md#FRONTEND-008) | Vẽ polygon và chỉnh khu vực: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | phục hồi bundle/nginx image trước; cache-bust asset; API phải tương thích contract cũ |
| <a id="FRONTEND-009"></a>[FRONTEND-009](02-ky-thuat.md#FRONTEND-009) | Chỉnh hàng và layout ghế: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | phục hồi bundle/nginx image trước; cache-bust asset; API phải tương thích contract cũ |
| <a id="FRONTEND-010"></a>[FRONTEND-010](02-ky-thuat.md#FRONTEND-010) | Upload và xoay ảnh nền map: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | phục hồi bundle/nginx image trước; cache-bust asset; API phải tương thích contract cũ |
| <a id="FRONTEND-011"></a>[FRONTEND-011](02-ky-thuat.md#FRONTEND-011) | Lưu map và liên kết hạng vé: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | phục hồi bundle/nginx image trước; cache-bust asset; API phải tương thích contract cũ |
| <a id="FRONTEND-012"></a>[FRONTEND-012](02-ky-thuat.md#FRONTEND-012) | Nhập và xuất JSON map: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | phục hồi bundle/nginx image trước; cache-bust asset; API phải tương thích contract cũ |
| <a id="FRONTEND-013"></a>[FRONTEND-013](02-ky-thuat.md#FRONTEND-013) | Viewer sơ đồ và chọn khu vực: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | phục hồi bundle/nginx image trước; cache-bust asset; API phải tương thích contract cũ |
| <a id="FRONTEND-014"></a>[FRONTEND-014](02-ky-thuat.md#FRONTEND-014) | Đồng bộ availability và reconnect: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | phục hồi bundle/nginx image trước; cache-bust asset; API phải tương thích contract cũ |
| <a id="FRONTEND-015"></a>[FRONTEND-015](02-ky-thuat.md#FRONTEND-015) | Đăng nhập và phiên BFF trên SPA: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | phục hồi bundle/nginx image trước; cache-bust asset; API phải tương thích contract cũ |
| <a id="FRONTEND-016"></a>[FRONTEND-016](02-ky-thuat.md#FRONTEND-016) | Quản trị tài khoản: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | phục hồi bundle/nginx image trước; cache-bust asset; API phải tương thích contract cũ |
| <a id="FRONTEND-017"></a>[FRONTEND-017](02-ky-thuat.md#FRONTEND-017) | Quản trị vai trò: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | phục hồi bundle/nginx image trước; cache-bust asset; API phải tương thích contract cũ |
| <a id="FRONTEND-018"></a>[FRONTEND-018](02-ky-thuat.md#FRONTEND-018) | Quản trị quyền: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | phục hồi bundle/nginx image trước; cache-bust asset; API phải tương thích contract cũ |
| <a id="FRONTEND-019"></a>[FRONTEND-019](02-ky-thuat.md#FRONTEND-019) | Quản trị quyền thành viên tổ chức: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | phục hồi bundle/nginx image trước; cache-bust asset; API phải tương thích contract cũ |
| <a id="FRONTEND-020"></a>[FRONTEND-020](02-ky-thuat.md#FRONTEND-020) | Tra cứu audit trên SPA: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | phục hồi bundle/nginx image trước; cache-bust asset; API phải tương thích contract cũ |
| <a id="FRONTEND-021"></a>[FRONTEND-021](02-ky-thuat.md#FRONTEND-021) | Quản lý thông báo trên SPA: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | phục hồi bundle/nginx image trước; cache-bust asset; API phải tương thích contract cũ |
| <a id="FRONTEND-022"></a>[FRONTEND-022](02-ky-thuat.md#FRONTEND-022) | Quản lý template trên SPA: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | phục hồi bundle/nginx image trước; cache-bust asset; API phải tương thích contract cũ |
| <a id="FRONTEND-023"></a>[FRONTEND-023](02-ky-thuat.md#FRONTEND-023) | Cấu hình nhận thông báo trên SPA: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | phục hồi bundle/nginx image trước; cache-bust asset; API phải tương thích contract cũ |
| <a id="FRONTEND-024"></a>[FRONTEND-024](02-ky-thuat.md#FRONTEND-024) | Quản lý thiết bị trên SPA: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | phục hồi bundle/nginx image trước; cache-bust asset; API phải tương thích contract cũ |
| <a id="FRONTEND-025"></a>[FRONTEND-025](02-ky-thuat.md#FRONTEND-025) | GET /api/organizer/events/{id}/report: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | Giữ feature flag/route tắt; không tạo dữ liệu mới |
| <a id="FRONTEND-026"></a>[FRONTEND-026](02-ky-thuat.md#FRONTEND-026) | Trang theme mẫu và template nguồn: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | phục hồi bundle/nginx image trước; cache-bust asset; API phải tương thích contract cũ |

### Open gates FRONTEND-002/003/004

- Chưa có runtime/staging evidence: anonymous smoke qua reverse proxy, response/status thực tế, asset delivery, correlation ID và dữ liệu đối chiếu.
- FRONTEND-003 cần kiểm tra query plan/index và giới hạn hiệu năng trên dữ liệu staging; local InMemory tests không thay thế PostgreSQL integration.
- FRONTEND-004 cần API/integration test sanitizer qua HTTP và xử lý description cũ nếu database đã có dữ liệu trước sanitizer.
- Checkout/hold và mapping seat definition → inventory unit chưa có contract; CTA phải tiếp tục disabled.

## Rollback và go-live

1. Trước deploy: xác nhận backup/restore, migration forward/down, tương thích N-1, quota và dashboard/alert.
2. Canary một instance/nhóm actor; kiểm tra smoke và chỉ số trên.
3. Nếu vượt ngưỡng lỗi hoặc sai dữ liệu: ngừng traffic/worker tạo mới, thực hiện phục hồi bundle/nginx image trước; cache-bust asset; API phải tương thích contract cũ.
4. Sau rollback: giữ ledger/outbox/inbox/audit, đối soát tác dụng phụ ngoài hệ thống và viết incident record.
5. Chỉ đánh dấu chức năng “đầy đủ” khi bằng chứng runtime được liên kết vào đúng ID trong tài liệu.
