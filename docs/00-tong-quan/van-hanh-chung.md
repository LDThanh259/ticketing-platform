# Vận hành chung cho production

> Runbook này mô tả thao tác cần thực hiện; audit tài liệu không chạy lệnh, migration, seed hay deploy.

## Chuỗi phát hành

1. Chọn commit bất biến; kiểm tra diff, dependency lock và secret scan.
2. Build backend từ `production/backend/src/Ticketing.Api/Ticketing.Api.csproj`; build frontend từ `production/frontend`.
3. Chạy test unit/integration; integration cần PostgreSQL 16, RabbitMQ 3.13 và Keycloak tương thích. Lưu kết quả theo commit.
4. Sinh SQL cho từng DbContext từ module project với startup project Ticketing.Api; review khóa, index, duration, forward compatibility và backup/restore.
5. Triển khai staging, chạy smoke theo từng ID feature; rồi canary production.
6. Chỉ tăng traffic khi readiness, error rate, latency, queue/worker lag, DB lock và luồng mua vé đạt ngưỡng đã chốt.

## Thứ tự phụ thuộc

PostgreSQL/RabbitMQ/Keycloak → migration → API → workers → frontend/nginx. API phải còn tương thích một phiên bản frontend trước; worker consumer phải xử lý message lặp và message phiên bản cũ. Booking có initial migration nhưng composition root chưa đưa context này vào bootstrap; Payment, Ticketing và Admission chưa có persistence hoàn chỉnh nên phải giữ các route/worker tương ứng đóng.

## Health và smoke tối thiểu

- `/health/live`: process sống; `/health/ready`: các dependency bắt buộc sẵn sàng.
- Auth: login/callback/session/logout, cookie qua HTTPS/proxy, CSRF cho mutation.
- Catalog → publish → Inventory provision → availability → hold/expiry. Luồng checkout/payment/ticket/check-in hiện chưa đủ production nên go-live bán vé phải bị chặn.
- Upload/download/delete media phải kiểm chứng ownership, content, checksum và path containment.
- Notification phải kiểm chứng permission template, targetUserId, duplicate delivery và scheduled claim.

## Migration

Mỗi context dùng project module tương ứng và startup project `production/backend/src/Ticketing.Api/Ticketing.Api.csproj`. Trước production phải sinh/review script SQL, chạy trên bản sao dữ liệu gần thực tế, đo lock/time và thử restore. Không dùng `EnsureCreated` hoặc test seed làm bằng chứng migration. Không áp dụng tự động migration phá hủy khi khởi động nhiều instance.

## Rollback

Rollback mặc định là image N-1 và giữ schema forward-compatible. Trước deploy phải xác định migration có thể down hay chỉ roll-forward. Với booking/payment/ticket/admission, không xóa ledger, hold, order, payment, ticket hay check-in; dừng tạo mới, tiếp tục callback cần thiết và đối soát. Với media, giữ object và metadata. Với queue, giữ inbox/outbox/delivery log để replay có kiểm soát.

## CI/CD cần sửa

- Dùng project/solution thực tế trong `production/backend/src`; solution gốc hiện có tham chiếu cũ.
- Build test project trước khi gọi test với `--no-build`.
- Không dựa vào cờ `--migrate` của entry point legacy nếu composition root hiện tại không hỗ trợ.
- Gate bắt buộc: format/compile, unit, integration PostgreSQL, migration SQL review, frontend build, dependency/security scan, smoke staging và approval production.

## Go-live gate

Không mở bán thực cho tới khi mọi P0 trong [báo cáo tổng hợp](bao-cao-ra-soat-tong-hop.md) được đóng bằng bằng chứng hiện tại, đặc biệt ownership/authorization, stored XSS, atomic publish/provision, hold/order/payment, GA conversion, ticket issuance, check-in, media path containment và notification targeting.
