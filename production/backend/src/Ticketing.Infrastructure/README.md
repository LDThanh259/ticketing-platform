# Ticketing.Infrastructure

Hạ tầng dùng chung (cross-cutting) cho toàn bộ backend: caching, rate limiting, outbox/inbox, RabbitMQ, health check, middleware HTTP và auditing primitives.

## Vai trò

| Thư mục | Nội dung |
|---|---|
| `Auditing/` | `IAuditLogWriter`, `AuditLogEntry`, writer Postgres/InMemory |
| `Auth/` | `HttpCurrentUserContext` — triển khai `ICurrentUserContext` từ HttpContext |
| `Caching/` | `ICacheStore`, `IKeyedLockProvider`, triển khai InMemory |
| `Health/` | `PostgresReadinessCheck` — kiểm tra kết nối DB |
| `Inbox/` | `InboxRepository` (InMemory / Postgres) — chống xử lý trùng message |
| `Outbox/` | `OutboxRepository` + `IOutboxPublisher` (Fake) — transactional outbox |
| `RabbitMq/` | `IRabbitMqConnectionFactory`, `IRabbitMqMessagePublisher`, `NotificationQueues`, message contracts |
| `RateLimiting/` | `IFixedWindowRateLimiter`, `ITemporaryBlockStore`, triển khai InMemory |
| `Middleware/` | `CorrelationIdMiddleware`, `CsrfMiddleware`, `BaseExceptionFilter`, `ApiProblem` |

## Đăng ký (AddInfrastructure)

`Program.cs` gọi `builder.Services.AddInfrastructure(configuration)` — tự quyết định triển khai InMemory hay Postgres dựa vào `ConnectionStrings:Postgres`:

- Có connection string → `PostgresOutboxRepository`, `PostgresInboxRepository`, health check Postgres thật.
- Không có → InMemory (dev/test).

## Middleware pipeline (thứ tự quan trọng)

Trong `Program.cs`, thứ tự đăng ký middleware quyết định hành vi bảo mật:

```
UseCors("Frontend")                        ← PHẢI đầu tiên (preflight OPTIONS)
UseStatusCodePages                         ← trả problem+json cho status trống
UseMiddleware<CorrelationIdMiddleware>     ← gán X-Correlation-ID + log scope
UseMiddleware<CsrfMiddleware>              ← double-submit cookie XSRF-TOKEN
UseMiddleware<SessionAuthenticationMiddleware>  ← session cookie → principal (module Identity)
UseMiddleware<IdentityRateLimitMiddleware> ← rate limit theo IP/user (module Identity)
UseAuthentication / UseAuthorization
```

### CorrelationIdMiddleware

- Đọc `X-Correlation-ID` từ request; nếu không có thì sinh từ `Activity.TraceId` (hoặc GUID).
- Ghi vào `HttpContext.TraceIdentifier` + response header `X-Correlation-ID`.
- Mở log scope `CorrelationId` để mọi log trong request đều kèm correlation id (Serilog hiển thị qua `{CorrelationId}`).

### CsrfMiddleware

- Cookie `XSRF-TOKEN` (không HttpOnly, để JS đọc) + header `X-XSRF-TOKEN` bắt buộc khớp nhau (double-submit) với mọi request thay đổi trạng thái (POST/PUT/PATCH/DELETE).
- Miễn trừ: `GET/HEAD/OPTIONS/TRACE`, `/health`, `/auth`, `/api/v1/session`.
- Chặn cross-origin không tin cậy (theo `Cors:AllowedOrigins`).
- ⚠️ Khi gọi API bằng **curl/Postman/Swagger UI** cần gửi cả cookie và header `X-XSRF-TOKEN` giống nhau.

## Outbox / Inbox

- Bảng `outbox_messages` và `inbox_messages` được tạo tự động khi `Migrations:ApplyOnStartup=true` (xem `Program.EnsureInboxOutboxTablesAsync`).
- Hai `OutboxWorker` hosted service chạy hai lane: `payment.confirmed`/`payment.refunded` và các event phụ. Mỗi lane claim từng message, đặt timeout theo message và gia hạn lease trong lúc xử lý; publisher thật là `RoutingOutboxPublisher`, dispatch consumer qua inbox.
- Config:
```json
"Outbox": {
  "Enabled": true,
  "BatchSize": 20,
  "PollSeconds": 2,
  "MaxAttempts": 8,
  "MessageTimeoutSeconds": 60,
  "RabbitCopyEnabled": false
}
```

## Health Check

- Endpoint `GET /health/live` — luôn trả `{ status: "live" }` nếu process sống.
- Endpoint `GET /health/ready` — chỉ chạy `PostgresReadinessCheck`; trả 200 nếu DB kết nối được, 503 nếu không. Tình trạng outbox không ảnh hưởng readiness.
- Endpoint `GET /health/outbox` — chẩn đoán riêng cho worker/outbox; quarantine và tuổi backlog cũng được xuất qua metric/alert.

## RabbitMQ (tuỳ chọn)

- Đăng ký qua `RabbitMqOptions` (section `RabbitMq`). Nếu không cấu hình endpoint, publisher trả về no-op (an toàn khi chạy local không có broker).
- Các module publish message qua `IRabbitMqMessagePublisher` (vd: `GenericNotificationRequest` đến `NotificationQueues`).
- POC payment events chỉ đăng ký khi `Outbox:RabbitCopyEnabled=true`; các event `payment.confirmed`, `payment.refunded` và `payment.late_success_refund_pending` được sao chép vào queue durable `ticketing.payment.events` bằng message persistent và publisher confirm. Mặc định tắt để broker không chặn lane tiền/vé. Envelope có `messageId` chính là outbox ID, `eventType`, aggregate metadata, timestamp và payload trong `data`.
- Publish lỗi/false làm consumer ném lỗi để OutboxWorker retry. Các consumer local đã thành công được inbox bỏ qua ở lần retry. Giao nhận RabbitMQ là at-least-once; consumer tương lai cần deduplicate theo `messageId`. POC không đăng ký consumer RabbitMQ cho các payment event.
