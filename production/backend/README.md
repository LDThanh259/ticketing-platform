# Ticketing Platform Backend (.NET 9 Modular Monolith)

Hệ thống backend bán vé (Ticketing Platform) được xây dựng theo kiến trúc **Modular Monolith** với **.NET 9**, chia làm các project `.csproj` độc lập trong cùng một Solution (`Ticketing.sln`).

---

## 📋 Yêu cầu hệ thống (Prerequisites)

- **.NET 9 SDK** (9.0.100 trở lên)
- **PostgreSQL 15+** — chỉ bắt buộc khi chạy nhánh Postgres (xem [Hai chế độ chạy](#hai-chế-độ-chạy)). Mặc định app chạy InMemory, **không cần cài Postgres**.
- **Tool `dotnet-ef`** — chỉ cần khi muốn áp migration bằng CLI:
  ```bash
  dotnet tool install --global dotnet-ef
  ```
- (Tùy chọn) **Docker** để chạy Postgres / Keycloak local cho nhanh.

> ⚠️ **Lưu ý phiên bản `dotnet-ef`**: CLI đang cài có thể lệch version với EF runtime của dự án (`Microsoft.EntityFrameworkCore.* 9.0.x`). Cách ổn định nhất cho local dev là **bật `Migrations:ApplyOnStartup=true`** để app tự migrate khi khởi động, không cần dùng CLI.

---

## 🏗 Cấu trúc Solution

```text
production/
├── backend/
│   ├── Ticketing.sln                    ← Solution (12 projects)
│   ├── README.md                        ← Hướng dẫn chạy & setup dự án
│   ├── src/
│   │   ├── Ticketing.Core/              ← Primitives: Paging, ApiResponse<T>, BaseExceptions, BusinessErrorCodes, Resx
│   │   ├── Ticketing.Infrastructure/    ← Cross-cutting: ICurrentUserContext, IDateTimeProvider, Outbox, Middlewares, Health
│   │   ├── Ticketing.Api/               ← Web Host (Composition Root) - Program.cs THẬT, appsettings.json
│   │   └── Modules/                     ← Các Domain Modules độc lập (.csproj)
│   │       ├── Ticketing.Identity/      ← Session, OIDC, Auth, Org Authorization, EF Core IdentityDbContext
│   │       ├── Ticketing.Notification/  ← Email/SMS/Push Notification
│   │       ├── Ticketing.Catalog/       ← Sự kiện, danh mục
│   │       ├── Ticketing.MapDefinition/ ← Sơ đồ ghế / khán đài
│   │       ├── Ticketing.Inventory/     ← Giữ ghế / kho vé
│   │       ├── Ticketing.Booking/       ← Đặt vé & Checkout
│   │       ├── Ticketing.Payment/       ← Cổng thanh toán
│   │       ├── Ticketing.Ticketing/     ← Sinh mã vé & vòng đời vé
│   │       └── Ticketing.Admission/     ← Soát vé / QR cổng vào
│   └── (Program.cs, appsettings.json ở root)  ← Scaffold CŨ, không dùng
└── tests/
    └── Ticketing.Api.Tests.csproj       ← Test project (nằm NGOÀI Ticketing.sln)
```

> ⚠️ `production/backend/Program.cs` và `production/backend/appsettings.json` (nằm ở root `backend/`) là **scaffold cũ**, không phải app chạy thật — bỏ qua. Entry point thật là `src/Ticketing.Api/Program.cs`.

---

## ⚙️ Cấu hình ứng dụng (`appsettings.json`)

Cấu hình chính nằm tại `src/Ticketing.Api/appsettings.json`:

```json
{
  "ConnectionStrings": { "Postgres": "" },
  "Jwt": {
    "Authority": "http://localhost:8080/realms/ticket-dev",
    "Audience": "ticketing-api",
    "RequireHttpsMetadata": false
  },
  "Cors": { "AllowedOrigins": ["http://localhost:5173"] },
  "Auth": {
    "AllowedReturnUrls": ["http://localhost:5173", "http://localhost:5173/", "/"],
    "CallbackPath": "/auth/callback"
  },
  "Outbox": { "Enabled": false, "BatchSize": 20, "PollSeconds": 2, "MaxAttempts": 8 },
  "Migrations": { "ApplyOnStartup": false },
  "Logging": { "LogLevel": { "Default": "Information", "Microsoft.AspNetCore": "Warning" } },
  "AllowedHosts": "*"
}
```

### Hai chế độ chạy

| Chế độ | Điều kiện | Mô tả |
|---|---|---|
| **InMemory (mặc định)** | `ConnectionStrings:Postgres` **rỗng** | Session / RBAC / Audit lưu trong bộ nhớ. Không cần DB, dữ liệu mất khi restart. Phù hợp dev frontend & chạy test. |
| **Postgres (đầy đủ)** | `ConnectionStrings:Postgres` có giá trị | Toàn bộ store dùng Postgres qua `IdentityDbContext`; bật `IdentityBootstrapWorker` (migrate + seed + bootstrap admin + cutover). |

### Section `Identity` (tùy chọn)

```json
"Identity": {
  "CacheTtlSeconds": 120,
  "GlobalPermissionOverrides": [],
  "RequireValidJwt": true,
  "InvalidateLegacySessionsOnStartup": false,
  "BootstrapAdminEmail": null,
  "RateLimit": {
    "LoginLimitPerMinute": 60,
    "CallbackLimitPerMinute": 30,
    "CallbackFailureThreshold": 5,
    "CallbackFailureBlock": "00:10:00",
    "RefreshLimitPerMinute": 120,
    "AdminLimitPerMinutePerIp": 300,
    "AdminLimitPerMinutePerUser": 120
  }
}
```

- `RequireValidJwt` — bắt buộc `true`; để `false` thì app **từ chối khởi động** (guard chống bypass auth).
- `InvalidateLegacySessionsOnStartup` — bật trong lần cutover đầu: revoke toàn bộ session không phải OIDC đúng 1 lần, được ghi nhớ qua bảng `cutover_state` (restart sau tự bỏ qua).
- `BootstrapAdminEmail` — tự tạo / bám (adopt) admin global theo email khi khởi động (nhánh Postgres).
- `RateLimit` — chính sách rate limit / brute-force cho login, callback, refresh và admin endpoints.

### Section `Migrations`

- `ApplyOnStartup: true` → `IdentityBootstrapWorker` gọi `db.Database.MigrateAsync()` mỗi lần khởi động (chỉ có tác dụng ở nhánh Postgres).

---

## 🚀 Các bước khởi chạy dự án (Setup & Run)

### Cách 1 — Chạy nhanh InMemory (không cần Postgres)

```bash
cd production/backend
dotnet restore Ticketing.sln
dotnet build Ticketing.sln
dotnet run --project src/Ticketing.Api
```

Sau khi chạy, app phục vụ tại `http://localhost:5000`.

### Cách 2 — Chạy đầy đủ với Postgres

```bash
# 1) Khởi động Postgres (Docker)
docker run --name ticketing-postgres -e POSTGRES_DB=ticketing_dev -e POSTGRES_PASSWORD=postgres -p 5432:5432 -d postgres:16-alpine

# 2) Sửa src/Ticketing.Api/appsettings.json:
#    "ConnectionStrings:Postgres" = "Host=localhost;Port=5432;Database=ticketing_dev;Username=postgres;Password=postgres"
#    "Migrations:ApplyOnStartup"  = true    → app tự migrate + seed khi khởi động

# 3) Chạy
cd production/backend
dotnet run --project src/Ticketing.Api
```

Khi khởi động, `IdentityBootstrapWorker` sẽ tự động: áp migration EF → seed 7 roles / 12 permissions → bootstrap admin (nếu có `BootstrapAdminEmail`) → cutover invalidate session legacy.

> Nếu **không** bật `Migrations:ApplyOnStartup`, có thể áp migration thủ công bằng CLI:
> ```bash
> dotnet ef database update --project src/Modules/Ticketing.Identity --startup-project src/Modules/Ticketing.Identity
> ```
> Module Identity có `IdentityDbContextFactory` (design-time) nên CLI chạy được; connection string đọc từ env `IDENTITY_DB` hoặc fallback `Host=localhost;Port=5432;Database=ticketing_dev;Username=postgres;Password=postgres`.

---

## 🔑 Endpoints chính

| Phương thức | Route | Mô tả |
|---|---|---|
| GET | `/health/live`, `/health/ready` | Health check (live / ready) |
| GET | `/api/v1/session` | Session hiện tại (cookie `ticketing_session`) |
| POST | `/api/v1/session/refresh` | Refresh session |
| GET / POST | `/auth/login`, `/auth/callback` | Login OIDC (redirect tới Keycloak) |
| POST | `/auth/logout` | Logout |
| GET | `/api/org/{orgId}/resource`, `/resource-hidden` | Org resource (test authorization) |
| GET / POST / PUT / DELETE | `/api/v1/identity/roles`, `/api/v1/identity/permissions` | Quản trị roles / permissions |
| GET / PATCH | `/api/v1/identity/users`, `/api/v1/identity/users/{id}` | Quản trị users |
| POST | `/api/v1/identity/users/{id}/lock` `unlock` `ban` `unban` `disable` `enable` `revoke-sessions` | User lifecycle |
| POST / DELETE | `/api/v1/orgs/{orgId}/members/{userId}/roles`, `/roles/{roleId}`, `/permissions`, `/permissions/{permissionId}` | Org member roles / permissions |
| POST / GET | `/api/v1/outbox/events`, `/api/v1/outbox/backlog` | Outbox (debug) |

> Keycloak local dev: realm `ticket-dev` tại `http://localhost:8080`, client audience `ticketing-api`. Frontend dev mặc định chạy tại `http://localhost:5173` (đã khai trong `Cors:AllowedOrigins`).

---

## 🛠 Hướng dẫn cho Lập trình viên (Developer Guide)

### 1. Quản lý Database Migrations với EF Core (module Identity)

Mỗi module quản lý database schema độc lập qua `DbContext` riêng (ví dụ `IdentityDbContext` trong `Ticketing.Identity`).

- **Áp migration lên database** (cách khuyến nghị): bật `Migrations:ApplyOnStartup=true` rồi khởi động app, hoặc:
  ```bash
  dotnet ef database update --project src/Modules/Ticketing.Identity --startup-project src/Modules/Ticketing.Identity
  ```
- **Thêm migration mới**: hiện tại các migration của Identity được **viết tay** (do CLI `dotnet-ef` lệch version với EF runtime 9.0.3). Nếu cần dùng CLI, hãy đảm bảo `dotnet-ef` khớp version EF của dự án và kiểm tra lại bằng build + test.

### 2. Sử dụng Mã Lỗi Nghiệp vụ (`BusinessErrorCodes`) & Resource File `.resx`

Tất cả mã lỗi nghiệp vụ được quản lý dạng **Mã số `int`** trong `Ticketing.Core.Resources.BusinessErrorCodes`:

| Dải mã số (int) | Phân vùng Module | Ví dụ mã lỗi |
|---|---|---|
| `1000 - 1999` | System / Common | `1001` (ValidationError), `1004` (NotFound), `1002` (Unauthorized) |
| `2000 - 2999` | Identity / Session | `2001` (InvalidToken), `2002` (SessionExpired), `2005` (CsrfInvalid) |
| `3000 - 3999` | Catalog | `3001` (EventNotFound), `3002` (EventCancelled) |
| `4000 - 4999` | Inventory / Seats | `4001` (SeatAlreadyLocked) |
| `5000 - 5999` | Booking | `5001` (TicketSoldOut), `5002` (HoldExpired) |
| `6000 - 6999` | Payment | `6001` (PaymentFailed) |
| `7000 - 7999` | Ticketing / Admission | `7001` (TicketAlreadyScanned) |
| `8000 - 8999` | Notification | `8001` (EmailSendFailed) |

- **Thông điệp hiển thị**: lưu tại `src/Ticketing.Core/Resources/BusinessErrorMessages.resx` với key dạng `ERR_<mã_số>` (ví dụ `ERR_1001`, `ERR_5001`).
- **Ném Exception trong code**:
  ```csharp
  // Tự động lấy message từ .resx theo mã 5001 (TicketSoldOut)
  throw new DomainException(BusinessErrorCodes.TicketSoldOut);

  // Hoặc ghi đè message tùy chỉnh
  throw new NotFoundException(BusinessErrorCodes.NotFound, "Không tìm thấy sự kiện yêu cầu.");
  ```

### 3. Lấy thông tin User hiện tại & Thời gian chuẩn

Trong bất kỳ Service/Controller nào của các Module, hãy inject `ICurrentUserContext` và `IDateTimeProvider` từ `Ticketing.Core.Abstractions`:

```csharp
public class BookingService
{
    private readonly ICurrentUserContext _currentUser;
    private readonly IDateTimeProvider _dateTime;

    public BookingService(ICurrentUserContext currentUser, IDateTimeProvider dateTime)
    {
        _currentUser = currentUser;
        _dateTime = dateTime;
    }

    public async Task CreateBookingAsync()
    {
        if (!_currentUser.IsAuthenticated)
        {
            throw new UnauthorizedException(BusinessErrorCodes.Unauthorized);
        }

        Guid userId = _currentUser.UserId!.Value;
        DateTime now = _dateTime.UtcNow;

        // Xử lý tạo đơn hàng...
    }
}
```

---

## 🧪 Kiểm thử (Testing)

Test project nằm **ngoài** `Ticketing.sln`, tại `production/tests/Ticketing.Api.Tests.csproj`.

```bash
# Từ production/backend — chạy toàn bộ test
dotnet test ../tests/Ticketing.Api.Tests.csproj

# Chạy một nhóm test theo filter
dotnet test ../tests/Ticketing.Api.Tests.csproj --filter "FullyQualifiedName~SessionServiceTests"
```

Test chạy trên nhánh InMemory (không cần Postgres). Hiện tại full suite: **151 tests pass**.