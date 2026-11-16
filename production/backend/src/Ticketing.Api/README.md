# Ticketing.Api

Web host (Composition Root) của toàn bộ backend — **entry point thật** của ứng dụng. Đây là nơi:

- Đăng ký tất cả module qua `Add{Module}Module(...)`.
- Cấu hình middleware pipeline (CORS, CorrelationId, CSRF, Session auth, RateLimit).
- Cấu hình **Swagger / OpenAPI** và **Serilog** (log ra file + console).

Object duplication uses `POST /api/objects/{objectType}/{id}/duplicate`. Modules add an `IObjectDuplicator` implementation to register a type and its permission/copy rules; the API does not switch on object names.

## Chạy

```bash
cd production/backend
dotnet run --project src/Ticketing.Api
```

Mặc định (theo `Properties/launchSettings.json`): `http://localhost:5000`.

## Swagger / OpenAPI

Sau khi khởi động:

| URL | Nội dung |
|---|---|
| `http://localhost:5000/swagger` | Swagger UI (HTML) |
| `http://localhost:5000/swagger/v1/swagger.json` | OpenAPI document (JSON) |

- **Bật khi**: `ASPNETCORE_ENVIRONMENT=Development` **hoặc** `Swagger:Enabled=true` trong config.
- **Nhóm tag theo module**: Identity, Catalog, Notification, Media, Infrastructure — dễ tra cứu.
- **Endpoint internal** (chứa `/internal` trong path) bị ẩn khỏi Swagger (`DocInclusionPredicate`).
- **Bearer JWT**: nút "Authorize" trong Swagger UI nhận token `Authorization: Bearer <token>` (Keycloak). Lưu ý: các endpoint session dùng cookie `ticketing_session`; các endpoint admin yêu cầu header `X-XSRF-TOKEN` khớp cookie `XSRF-TOKEN` (double-submit CSRF) — Swagger UI không tự gửi cookie, nên test qua trình duyệt hoặc curl:

```bash
# 1) Lấy cookie XSRF-TOKEN
curl -c cookies.txt http://localhost:5000/api/v1/session
# 2) Gửi request kèm cookie + header CSRF
curl -b cookies.txt -X POST http://localhost:5000/api/v1/session/refresh \
  -H "X-XSRF-TOKEN: $(grep XSRF-TOKEN cookies.txt | awk '{print $7}')"
```

## Serilog — log ra file

- Bootstrap trong `Program.Main` (`builder.Host.UseSerilog(...)`): đọc `Serilog` section từ `appsettings.json`, enrich `FromLogContext` + `MachineName` + `ThreadId`.
- **File sink**: `logs/ticketing-api-.log` (rolling theo ngày, giữ 31 file) — tương đối với thư mục làm việc khi chạy (thường `production/backend`).
- **Console sink**: output template ngắn gọn cho terminal.
- Mọi log trong request kèm `{CorrelationId}` (do `CorrelationIdMiddleware` mở scope).

Cấu hình trong `appsettings.json`:

```json
"Serilog": {
  "MinimumLevel": {
    "Default": "Information",
    "Override": {
      "Microsoft.AspNetCore": "Warning",
      "System": "Warning",
      "Microsoft.EntityFrameworkCore": "Warning"
    }
  },
  "WriteTo": [
    { "Name": "Console", "Args": { "outputTemplate": "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}" } },
    {
      "Name": "File",
      "Args": {
        "path": "logs/ticketing-api-.log",
        "rollingInterval": "Day",
        "retainedFileCountLimit": 31,
        "outputTemplate": "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {CorrelationId} {MachineName} {ThreadId} {Message:lj}{NewLine}{Exception}",
        "shared": true
      }
    }
  ],
  "Enrich": [ "FromLogContext", "WithMachineName", "WithThreadId" ],
  "Properties": { "Application": "Ticketing.Api" }
}
```

> `{CorrelationId}` rỗng với log không nằm trong request (vd log startup); trong request nó sẽ có giá trị từ middleware.

## Middleware pipeline (thứ tự bất biến)

```
UseCors("Frontend")                        ← preflight OPTIONS phải được xử lý đầu tiên
UseStatusCodePages                         ← problem+json cho status trống
UseMiddleware<CorrelationIdMiddleware>
UseMiddleware<CsrfMiddleware>              ← double-submit XSRF-TOKEN
UseMiddleware<SessionAuthenticationMiddleware>
UseMiddleware<IdentityRateLimitMiddleware>
UseAuthentication / UseAuthorization
MapControllers() + MapHub<NotificationHub>("/hubs/notifications")
```

## Các module đăng ký (theo thứ tự trong Program.cs)

1. `Ticketing.Infrastructure` — AddInfrastructure (caching, outbox/inbox, health, RabbitMQ)
2. `Ticketing.Identity` — session, OIDC, RBAC, audit
3. `Ticketing.Notification` — email/SMS/push/SignalR
4. `Ticketing.Catalog` — events/shows/ticket-types/venues
5. `Ticketing.MapDefinition` — seat map reader
6. `Ticketing.Inventory` — (placeholder)
7. `Ticketing.Booking` — (placeholder)
8. `Ticketing.Payment` — (placeholder)
9. `Ticketing.Ticketing` — (placeholder)
10. `Ticketing.Admission` — (placeholder)
11. `Ticketing.Media` — upload/storage
12. Hai `OutboxWorker` hosted service — lane payment/ticketing và lane phụ

## Bootstrap persistence

- `BootstrapPersistenceAsync` (chạy khi `Migrations:ApplyOnStartup=true`): migrate `IdentityDbContext`, `NotificationDbContext`, `MediaDbContext`, `CatalogDbContext`; tạo bảng outbox/inbox nếu chưa có.
- Nếu không có `ConnectionStrings:Postgres`, bỏ qua migrate (các DbContext chạy InMemory cho dev/test).

## Cấu hình chính (appsettings.json)

| Section | Ý nghĩa |
|---|---|
| `ConnectionStrings:Postgres` | Connection string; rỗng → InMemory mode |
| `Migrations:ApplyOnStartup` | Tự migrate + tạo bảng outbox/inbox khi start |
| `Jwt` / `Auth` | Keycloak OIDC (authority, audience, client, callback) |
| `Cors:AllowedOrigins` | Origin được phép (mặc định localhost:5173/5174) |
| `Identity` | Cache TTL, rate limits, bootstrap admin |
| `Outbox` | Batch size, poll interval, max attempts |
| `Media` | Storage provider, giới hạn upload |
| `Catalog` | AutoApproveEvents (mặc định `false`), status poll |
| `Serilog` | Logging (file + console) |
| `Swagger:Enabled` | Ép bật Swagger ngoài Development |
