# Ticketing Platform Backend (.NET 9 Modular Monolith)

Hệ thống backend bán vé (Ticketing Platform) được xây dựng theo kiến trúc **Modular Monolith** với **.NET 9**, chia làm các project `.csproj` độc lập trong cùng một Solution (`Ticketing.sln`).

---

## 📋 Yêu cầu hệ thống (Prerequisites)

- **.NET 9 SDK** (phiên bản 9.0 trở lên)
- **PostgreSQL 15+** (chạy trực tiếp hoặc qua Docker)
- **Tool `dotnet-ef`** (Entity Framework Core CLI):
  ```bash
  dotnet tool install --global dotnet-ef
  ```

---

## 🏗 Cấu trúc Solution (`Ticketing.sln`)

```text
production/backend/
├── Ticketing.sln                       ← Solution chứa tất cả 10 projects
├── README.md                           ← Hướng dẫn chạy & setup dự án
├── src/
│   ├── Ticketing.Core/                 ← Zero-dependency primitives: Paging, ApiResponse<T>, BaseExceptions, BusinessErrorCodes (int), Resx resources
│   ├── Ticketing.Infrastructure/       ← Cross-cutting concerns: ICurrentUserContext, IDateTimeProvider, Outbox, Inbox, Middlewares, Health Check
│   ├── Ticketing.Api/                  ← Web Host (Composition Root) - Chứa Program.cs, OutboxWorker, HealthController
│   └── Modules/                        ← Các Domain Modules độc lập (.csproj)
│       ├── Ticketing.Identity/         ← Session, OIDC, Auth, Org Authorization, EF Core IdentityDbContext
│       ├── Ticketing.Notification/     ← Gửi Email/SMS/Push Notification
│       ├── Ticketing.Catalog/          ← Quản lý sự kiện, danh mục
│       ├── Ticketing.MapDefinition/    ← Định nghĩa sơ đồ ghế / sơ đồ khán đài
│       ├── Ticketing.Inventory/        ← Giữ ghế / kho vé thời gian thực
│       ├── Ticketing.Booking/          ← Luồng đặt vé & Checkout
│       ├── Ticketing.Payment/          ← Tích hợp cổng thanh toán
│       ├── Ticketing.Ticketing/        ← Sinh mã vé & quản lý vòng đời vé
│       └── Ticketing.Admission/        ← Soát vé / quét mã QR cổng vào
```

---

## ⚙️ Cấu hình ứng dụng (`appsettings.json`)

Mặc định cấu hình nằm tại `src/Ticketing.Api/appsettings.json` (hoặc `appsettings.Development.json`):

```json
{
  "ConnectionStrings": {
    "Postgres": "Host=localhost;Port=5432;Database=ticketing_dev;Username=postgres;Password=postgres"
  },
  "Jwt": {
    "Authority": "http://localhost:8080/realms/ticket-dev",
    "Audience": "ticketing-api",
    "RequireHttpsMetadata": false
  },
  "Outbox": {
    "Enabled": true,
    "BatchSize": 20,
    "PollSeconds": 2
  }
}
```

> 💡 **Mẹo (Chạy Postgres qua Docker)**:
> ```bash
> docker run --name ticketing-postgres -e POSTGRES_DB=ticketing_dev -e POSTGRES_PASSWORD=postgres -p 5432:5432 -d postgres:16-alpine
> ```

---

## 🚀 Các bước khởi chạy dự án (Setup & Run)

### Bước 1: Clone & Mở thư mục backend
```bash
cd production/backend
```

### Bước 2: Restore & Build Solution
```bash
dotnet restore Ticketing.sln
dotnet build Ticketing.sln
```

### Bước 3: Cập nhật Database Schema (EF Core Migrations)
Cập nhật cơ sở dữ liệu PostgreSQL từ migration của module `Identity`:

```bash
dotnet ef database update --project src/Modules/Ticketing.Identity --startup-project src/Modules/Ticketing.Identity
```

### Bước 4: Chạy Web Host (`Ticketing.Api`)
```bash
dotnet run --project src/Ticketing.Api
```

Sau khi chạy thành công, ứng dụng sẽ phục vụ tại:
- **Health Live check**: `GET http://localhost:5000/health/live`
- **Health Ready check**: `GET http://localhost:5000/health/ready`
- **Session API**: `GET http://localhost:5000/api/v1/session`

---

## 🛠 Hướng dẫn cho Lập trình viên (Developer Guide)

### 1. Quản lý Database Migrations với EF Core

Mỗi module quản lý database schema độc lập qua `DbContext` riêng của module đó (ví dụ `IdentityDbContext` trong `Ticketing.Identity`).

- **Thêm Migration mới cho module `Identity`**:
  ```bash
  dotnet ef migrations add <TenMigration> --project src/Modules/Ticketing.Identity --startup-project src/Modules/Ticketing.Identity --output-dir Infrastructure/Persistence/Migrations
  ```

- **Apply Migration lên Database**:
  ```bash
  dotnet ef database update --project src/Modules/Ticketing.Identity --startup-project src/Modules/Ticketing.Identity
  ```

---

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

- **Thông điệp hiển thị**: Được lưu tại file `src/Ticketing.Core/Resources/BusinessErrorMessages.resx` với key dạng `ERR_<mã_số>` (ví dụ `ERR_1001`, `ERR_5001`).
- **Ném Exception trong code**:
  ```csharp
  // Tự động lấy message từ .resx theo mã 5001 (TicketSoldOut)
  throw new DomainException(BusinessErrorCodes.TicketSoldOut);
  
  // Hoặc ghi đè message tùy chỉnh
  throw new NotFoundException(BusinessErrorCodes.NotFound, "Không tìm thấy sự kiện yêu cầu.");
  ```

---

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

## 🧪 Đơn vị Kiểm thử (Testing)

Biên dịch và chạy thử toàn bộ test trong Solution:
```bash
dotnet test Ticketing.sln
```
