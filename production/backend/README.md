# Ticketing Platform Backend (.NET 10 LTS Modular Monolith)

Hệ thống backend bán vé (Ticketing Platform) được xây dựng theo kiến trúc **Modular Monolith** với **.NET 10 LTS**, chia làm các project `.csproj` độc lập trong cùng một Solution (`Ticketing.sln`, 13 projects).

---

## 📋 Yêu cầu hệ thống (Prerequisites)

- **.NET SDK 10.0.402** (runtime patch hiện được hỗ trợ: .NET 10.0.13)
- **PostgreSQL 16+** — dùng để lưu trữ dữ liệu thật (Users, Roles, Permissions, User Roles/Permissions, Audit Logs, Cutover state).
- **Keycloak 24+** (Tùy chọn cho OIDC SSO login).
- **Docker & Docker Compose** (khuyên dùng để dựng Postgres + Keycloak local nhanh nhất).
- Tool `dotnet-ef` 10.0.13 được pin trong manifest local của `production/backend`:
  ```powershell
  cd production/backend
  dotnet tool restore
  ```

---

## 🏗 Cấu trúc Solution

```text
production/
├── backend/
│   ├── Ticketing.sln                    ← Solution chính (12 projects)
│   ├── README.md                        ← Hướng dẫn chạy & cấu hình dự án
│   ├── src/
│   │   ├── Ticketing.Core/              ← Primitives: Paging, ApiResponse<T>, BaseExceptions, BusinessErrorCodes, Resx
│   │   ├── Ticketing.Infrastructure/    ← Shared Primitives: Caching, KeyedLock, RateLimiting, Auditing, Outbox, Middleware
│   │   ├── Ticketing.Api/               ← Web Host (Composition Root) - Program.cs THẬT, appsettings.json
│   │   └── Modules/                     ← Các Domain Modules độc lập (.csproj)
│   │       ├── Ticketing.Identity/      ← Users, Session, OIDC, Auth, Org RBAC, Audit, EF Core IdentityDbContext
│   │       ├── Ticketing.Notification/  ← Email/SMS/Push Notification
│   │       ├── Ticketing.Catalog/       ← Sự kiện, danh mục
      ├── Ticketing.MapDefinition/ ← Sơ đồ ghế / khán đài
│   │       ├── Ticketing.Inventory/     ← Giữ ghế / kho vé
│   │       ├── Ticketing.Booking/       ← Đặt vé & Checkout
│   │       ├── Ticketing.Payment/       ← Cổng thanh toán
│   │       ├── Ticketing.Ticketing/     ← Sinh mã vé & vòng đời vé
│   │       └── Ticketing.Admission/     ← Soát vé / QR cổng vào
└── tests/
    └── Ticketing.Api.Tests.csproj       ← Một trong tám test suite (.NET 10)
```

> ⚠️ Entry point thật của Web API host là `src/Ticketing.Api/Program.cs`. Bỏ qua các file scaffold cũ ở `production/backend/Program.cs`.

---

## 🐘 Cấu hình Chạy Với Database Thật (PostgreSQL + Keycloak)

### 1. Khởi động toàn bộ stack bằng Docker

Dùng stack local duy nhất [`production/docker-compose.yml`](../../production/docker-compose.yml)
(postgres + rabbitmq + backend + frontend) — hướng dẫn chi tiết ở
[`docs/docker-local-development.md`](../../docs/docker-local-development.md):

```bash
# từ repository root
docker compose -f production/docker-compose.yml up -d --build
```

- API: <http://localhost:5000> (Swagger `/swagger`, health `/health/live`, `/health/ready`).
- Postgres bind ra host `localhost:5433` (db `ticketing_dev`, user/pass `postgres`/`postgres`).
- Keycloak **không nằm** trong stack mặc định (auth local chạy bằng OpenIddict nhúng).
  Khi cần Keycloak (OIDC ngoài / admin console), chạy riêng:
  `docker compose -f infra/docker/docker-compose.keycloak.yml up -d` — backend đã trỏ
  `Jwt__Authority` về `http://host.docker.internal:8080/realms/ticket-dev` (biến `JWT_AUTHORITY`).
- Muốn chạy backend bằng `dotnet run` trên host (không dùng container backend): xem
  §10 trong docs Docker — Postgres trên host ở port `5433`.

---

### 2. Cấu hình `appsettings.json` hoặc `appsettings.Development.json`

Mở file `src/Ticketing.Api/appsettings.json` và cấu hình chuỗi kết nối Database Postgres thật:

```json
{
  "ConnectionStrings": {
    "Postgres": "Host=localhost;Port=5432;Database=ticketing_dev;Username=postgres;Password=postgrespassword;Include Error Detail=true"
  },
  "Migrations": {
    "ApplyOnStartup": true
  },
  "Jwt": {
    "Authority": "http://localhost:8080/realms/ticket-dev",
    "Audience": "ticketing-api",
    "RequireHttpsMetadata": false
  },
  "Cors": {
    "AllowedOrigins": [
      "http://localhost:5173",
      "http://127.0.0.1:5173"
    ]
  },
  "Auth": {
    "AllowedReturnUrls": [
      "http://localhost:5173",
      "http://localhost:5173/",
      "/",
      "/admin/identity"
    ],
    "CallbackPath": "/auth/callback"
  },
  "Identity": {
    "CacheTtlSeconds": 120,
    "RequireValidJwt": true,
    "InvalidateLegacySessionsOnStartup": true,
    "BootstrapAdminEmail": "admin@ticketing.local",
    "RateLimit": {
      "LoginLimitPerMinute": 60,
      "CallbackLimitPerMinute": 30,
      "CallbackFailureThreshold": 5,
      "CallbackFailureBlock": "00:10:00",
      "RefreshLimitPerMinute": 120,
      "AdminLimitPerMinutePerIp": 300,
      "AdminLimitPerMinutePerUser": 120
    }
  },
  "Outbox": {
    "Enabled": true,
    "BatchSize": 20,
    "PollSeconds": 2,
    "MaxAttempts": 8
  },
  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "Microsoft.AspNetCore": "Warning"
    }
  },
  "AllowedHosts": "*"
}
```

#### Giải thích tham số cấu hình Postgres & Identity Bootstrap:

- `ConnectionStrings:Postgres`: Đường dẫn kết nối tới CSDL PostgreSQL thật. Khi cấu hình giá trị này, dự án sẽ tự động chuyển từ chế độ `InMemory` sang chế độ `Postgres DB` thật.
- `Migrations:ApplyOnStartup: true`: Khi khởi động, `IdentityBootstrapWorker` sẽ tự động:
  1. Chạy `Database.MigrateAsync()` để tự động tạo/nâng cấp schema bảng DB (`users`, `roles`, `permissions`, `user_roles`, `user_permissions`, `audit_logs`, `cutover_state`).
  2. Tự động seed **7 Roles** mặc định và **12 Permissions** chuẩn hệ thống.
  3. Gán (Bootstrap) tài khoản Admin theo `BootstrapAdminEmail`.
  4. Thực hiện cutover vô hiệu hóa toàn bộ session legacy không hợp lệ.
- `RequireValidJwt: true`: Bảo mật bắt buộc bảo vệ ứng dụng trước việc bypass Token JWT.

---

### 3. Áp dụng Database Migrations (Tùy Chọn Thủ Công)

Nếu bạn đặt `"Migrations:ApplyOnStartup": false` và muốn tự áp dụng DB Migration thủ công qua Command Line:

```bash
cd production/backend
dotnet tool restore

# Đặt biến môi trường connection string cho design-time factory
$env:IDENTITY_DB="Host=localhost;Port=5432;Database=ticketing_dev;Username=postgres;Password=postgrespassword"

# Áp dụng migration lên Postgres DB
dotnet ef database update --project src/Modules/Ticketing.Identity --startup-project src/Modules/Ticketing.Identity --context AuthDbContext
```

---

## 🚀 Khởi Chạy Ứng Dụng Backend

```bash
cd production/backend
dotnet restore Ticketing.sln
dotnet build Ticketing.sln
dotnet run --project src/Ticketing.Api
```

Sau khi khởi động thành công:
- Web API Endpoint: `http://localhost:5000`
- Health Check Live: `http://localhost:5000/health/live`
- Health Check Ready (DB connection): `http://localhost:5000/health/ready`
- **Swagger UI**: `http://localhost:5000/swagger` (bật khi `ASPNETCORE_ENVIRONMENT=Development` hoặc `Swagger:Enabled=true`)
- **OpenAPI JSON**: `http://localhost:5000/swagger/v1/swagger.json`
- **Log file (Serilog)**: `logs/ticketing-api-YYYYMMDD.log` (rolling theo ngày, giữ 31 file, thư mục tương đối với nơi chạy)

> ⚠️ Ghi chú build: máy có thể cần chạy MSBuild single-process nếu môi trường chặn named-pipe (sandbox/container):
> ```bash
> $env:DOTNET_CLI_USE_MSBUILD_SERVER="0"; $env:MSBUILDDISABLENODEREUSE="1"
> dotnet build Ticketing.sln -m:1
> ```

---

## 📖 Tài liệu theo module

Mỗi module có README riêng mô tả kiến trúc, endpoints, cấu hình và cách mở rộng:

| Module | README | Trạng thái |
|---|---|---|
| Ticketing.Api (host) | [`src/Ticketing.Api/README.md`](src/Ticketing.Api/README.md) | ✅ Swagger + Serilog + pipeline |
| Ticketing.Core | [`src/Ticketing.Core/README.md`](src/Ticketing.Core/README.md) | ✅ Primitives |
| Ticketing.Infrastructure | [`src/Ticketing.Infrastructure/README.md`](src/Ticketing.Infrastructure/README.md) | ✅ Caching/Outbox/Middleware |
| Ticketing.Identity | [`src/Modules/Ticketing.Identity/README.md`](src/Modules/Ticketing.Identity/README.md) | ✅ Session/OIDC/RBAC/Audit |
| Ticketing.Notification | [`src/Modules/Ticketing.Notification/README.md`](src/Modules/Ticketing.Notification/README.md) | ✅ Email/SMS/Push/SignalR |
| Ticketing.Catalog | [`src/Modules/Ticketing.Catalog/README.md`](src/Modules/Ticketing.Catalog/README.md) | ✅ Events/Shows/TicketTypes |
| Ticketing.Media | [`src/Modules/Ticketing.Media/README.md`](src/Modules/Ticketing.Media/README.md) | ✅ Upload/Storage |
| Ticketing.MapDefinition | [`src/Modules/Ticketing.MapDefinition/README.md`](src/Modules/Ticketing.MapDefinition/README.md) | ✅ Seat map (InMemory) |
| Ticketing.Inventory | [`src/Modules/Ticketing.Inventory/README.md`](src/Modules/Ticketing.Inventory/README.md) | ⏳ Placeholder |
| Ticketing.Booking | [`src/Modules/Ticketing.Booking/README.md`](src/Modules/Ticketing.Booking/README.md) | ⏳ Placeholder |
| Ticketing.Payment | [`src/Modules/Ticketing.Payment/README.md`](src/Modules/Ticketing.Payment/README.md) | ⏳ Placeholder |
| Ticketing.Ticketing | [`src/Modules/Ticketing.Ticketing/README.md`](src/Modules/Ticketing.Ticketing/README.md) | ⏳ Placeholder |
| Ticketing.Admission | [`src/Modules/Ticketing.Admission/README.md`](src/Modules/Ticketing.Admission/README.md) | ⏳ Placeholder |

---

## 🔑 Danh Sách Endpoints Identity & Audit REST APIs

| Method | Endpoint Route | Quyền Yêu Cầu (Permission) | Mô Tả |
|---|---|---|---|
| GET | `/api/v1/session` | Guest / Authorized | Lấy trạng thái Session hiện tại + Permissions |
| POST | `/api/v1/session/refresh` | Authorized | Refresh session cookie `ticketing_session` |
| GET | `/api/v1/identity/users` | `identity.users.read.global` | Danh sách Users |
| PATCH | `/api/v1/identity/users/{id}` | `identity.users.manage.global` | Cập nhật User (có Concurrency Check `expectedRowVersion`) |
| POST | `/api/v1/identity/users/{id}/lock` | `identity.users.manage.global` | Khóa User theo phút |
| POST | `/api/v1/identity/users/{id}/unlock` | `identity.users.manage.global` | Mở khóa User |
| POST | `/api/v1/identity/users/{id}/ban` | `identity.users.manage.global` | Cấm User vĩnh viễn |
| POST | `/api/v1/identity/users/{id}/disable` | `identity.users.manage.global` | Vô hiệu hóa tài khoản User |
| POST | `/api/v1/identity/users/{id}/revoke-sessions` | `identity.users.manage.global` | Thu hồi toàn bộ phiên đăng nhập User |
| GET | `/api/v1/identity/roles` | `identity.roles.manage.global` | Danh sách Roles |
| GET | `/api/v1/identity/roles/{id}/permissions` | `identity.roles.manage.global` | Lấy danh sách Permissions của Role |
| POST | `/api/v1/identity/roles/{id}/permissions` | `identity.roles.manage.global` | Gán Permission vào Role |
| DELETE | `/api/v1/identity/roles/{id}/permissions/{pId}` | `identity.roles.manage.global` | Gỡ Permission khỏi Role |
| GET | `/api/v1/identity/permissions` | `identity.permissions.manage.global` | Danh mục Permissions |
| POST | `/api/v1/identity/permissions` | `identity.permissions.manage.global` | Tạo mới Permission |
| GET | `/api/v1/identity/users/{id}/roles` | `identity.roles.manage.global` | Danh sách Role toàn cục gán cho User |
| POST | `/api/v1/identity/users/{id}/roles` | `identity.roles.manage.global` | Gán Role toàn cục cho User |
| GET | `/api/v1/orgs/{orgId}/members/{userId}/roles` | `identity.roles.manage.org` | Danh sách Role phạm vi Org của Member |
| POST | `/api/v1/orgs/{orgId}/members/{userId}/roles` | `identity.roles.manage.org` | Gán Role phạm vi Org cho Member |
| GET | `/api/v1/identity/audit` | `identity.audit.read.global` | Truy vấn nhật ký Audit Log phân trang |

---

## 🧪 Chạy Automated Test Suite

Tám backend test suite nằm ở `production/tests/`. Dùng script chung để chạy mỗi suite trong process riêng:

```powershell
./scripts/test.ps1
```
