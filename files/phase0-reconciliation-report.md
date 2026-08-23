# Báo cáo Đối chiếu Phase 0 — Giả định vs. Code thật

**Ngày:** 2026-08-23  
**Mục đích:** Đối chiếu toàn bộ [GIẢ ĐỊNH] trong 4 tài liệu thiết kế với code thật trong repo, trước khi bắt đầu code nghiệp vụ.

---

## 1. Ticketing.Catalog — Cấu trúc & Convention

### ✅ Khớp giả định
- **Folder-based layering** trong 1 project: `Domain/`, `Application/`, `Infrastructure/`, `Api/` — đúng như spec.
- **Namespace root**: `Ticketing.Catalog.*` — đúng với `Ticketing.Catalog.Domain.Entities`, `Ticketing.Catalog.Infrastructure.Persistence`, v.v.
- **Bảng tên không prefix module**: `events`, `shows`, `ticket_types`, `venues` — không có prefix `catalog_`.

### ❌ Lệch — Cột DB dùng PascalCase mặc định EF Core, không phải snake_case
- **Giả định trong spec:** snake_case (`show_id`, `ticket_type_id`, `actor_id TEXT`).
- **Thực tế:** Migration code dùng **PascalCase** (`Id`, `Title`, `EventId`, `OrganizerId`, `StartAt`...). Identity dùng `.HasColumnName(...)` cho snake_case ở 1 số bảng, nhưng Catalog không làm vậy.
- **Đề xuất:** Entity + Migration mới cho Inventory/Booking/MapDefinition nên dùng **PascalCase** để nhất quán với Catalog. Nếu muốn snake_case trong DB, dùng `.HasColumnName()` explicit (như Identity), nhưng Catalog không theo cách đó — nên theo Catalog để nhất quán.

### ❌ Lệch — `TicketType.MinPerOrder`/`MaxPerOrder`, không phải `MinOrder`/`MaxOrder`
- **Giả định:** `MinOrder`/`MaxOrder`.
- **Thực tế:** `public int MinPerOrder { get; private set; }` / `public int MaxPerOrder { get; private set; }` (trong `TicketType.cs`).
- **Đề xuất:** Sửa toàn bộ spec và code dùng `MinPerOrder`/`MaxPerOrder`.

---

## 2. Ticketing.Catalog — Outbox Integration

### ✅ Catalog ĐÃ có outbox integration cho hành động submit
- **Thực tế:** `SubmitEventCommandHandler` (file `SubmitEventCommandHandler.cs`) gọi `_outbox.WriteAsync(...)` khi event được publish.
- **Event type:** `"catalog.event.published"` (const `CatalogEventTypes.EventPublished`).
- **Payload:** `EventPublishedIntegrationEvent` — chứa `EventId`, `OrganizerId`, `Title`, `StartAt`, `EndAt`, `Status`, và `IReadOnlyList<TicketTypePayload> TicketTypes`.
- `TicketTypePayload` gồm: `TicketTypeId`, `ShowId`, `Name`, `Price`, `Capacity`, `MinPerOrder`, `MaxPerOrder`, `SeatMapSectionId`, `SaleStartAt`, `SaleEndAt`.

### ❌ Lệch — Event là cấp Event, không phải cấp Show
- **Giả định:** `ShowPublishedEvent` (cấp Show, 1 event/show).
- **Thực tế:** `EventPublishedIntegrationEvent` (cấp Event, gộp toàn bộ TicketType của mọi Show trong Event).
- **Đề xuất:** Consumer trong Inventory phải handle `EventPublishedIntegrationEvent` chứ không phải `ShowPublishedEvent`. Cần map từng `TicketTypePayload.ShowId` để tạo Inventory cho mỗi Show. Tên interface consumer nên là `EventPublishedConsumer` thay vì `ShowPublishedConsumer`.

---

## 3. Ticketing.Infrastructure — Outbox, Inbox, Caching

### ✅ IOutboxRepository — tồn tại, chữ ký thật:
```csharp
public interface IOutboxRepository
{
    Task WriteAsync(string aggregateType, string aggregateId, string eventType, object payload, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<OutboxMessage>> ClaimPendingAsync(int limit, CancellationToken cancellationToken = default);
    Task MarkPublishedAsync(Guid id, CancellationToken cancellationToken = default);
    Task MarkFailedAsync(Guid id, string error, DateTimeOffset nextAttemptAt, CancellationToken cancellationToken = default);
    Task<long> GetBacklogCountAsync(CancellationToken cancellationToken = default);
}
```

### ✅ IInboxRepository — tồn tại, dùng chung được
```csharp
public interface IInboxRepository
{
    Task MarkProcessedAsync(string consumer, string messageId, string? resultHash = null, CancellationToken cancellationToken = default);
    Task<bool> IsProcessedAsync(string consumer, string messageId, CancellationToken cancellationToken = default);
}
```
- Bảng `inbox_messages` với PK `(consumer, message_id)` — **dùng chung cho toàn bộ module**.
- **Không cần tạo bảng `inventory_inbox` riêng.**
- **Không cần tạo interface mới** — dùng `IInboxRepository` có sẵn.

### ❌ Lệch — Tên interface khác giả định
- **Giả định:** `IOutboxWriter`, `IInboxStore`.
- **Thực tế:** `IOutboxRepository`, `IInboxRepository`.
- **Đề xuất:** Sửa spec dùng tên thật.

### ✅ MemoryKeyedLockProvider — Singleton, có thể tái dùng
- `IKeyedLockProvider` / `MemoryKeyedLockProvider` — đã đăng ký Singleton.
- **Không dùng cho Inventory/Booking** theo ADR-002 (ưu tiên DB lock). Có thể dùng cho non-critical locking (ví dụ rate-limit front-end) nếu cần sau này.

---

## 4. Ticketing.Core — Business Error Codes

### ✅ Cấu trúc:
- `BusinessErrorCodes` là **static class với int constants** (không phải enum).
- Mapping: `BaseException` → `BaseExceptionFilter` → `ApiProblem.Result()` → trả về `application/problem+json`.
- **Ví dụ:**
  - `NotFoundException(BusinessErrorCodes.EventNotFound)` → status 404, code 3001.
  - `ConflictException(BusinessErrorCodes.EventAlreadyPublished)` → status 409, code 3017.
  - `DomainException(BusinessErrorCodes.TicketTypeMinMaxOrderInvalid)` → status 400, code 3011.

### ✅ Error code range cho Inventory/Booking:
- 4000-4999: Inventory & MapDefinition — đã có `SeatAlreadyLocked (4001)`, `SeatNotAvailable (4002)`.
- 5000-5999: Booking — đã có `TicketSoldOut (5001)`, `InventoryHoldExpired (5002)`.

### ❌ Lệch — Spec dùng enum BookingErrorCode nhưng thực tế dùng int constants
- **Đề xuất:** Thêm error codes mới vào `BusinessErrorCodes` (int constants), không tạo enum riêng. Cụ thể:
  - `HoldExpired` → `5003` (hoặc dùng `InventoryHoldExpired = 5002`)
  - `HoldNotOwned` → `5004`
  - `OrderAlreadyCreated` → `5005`
  - `PriceChanged` → `5006`
  - `IdempotencyKeyReused` → `5007`
  - `HoldExpiringTooSoon` → `5008`
  - `ConcurrentModification` → `5009`
  - `DuplicateSeatInRequest` → `5010`
  - `OrderQuantityOutOfRange` → `5011`

---

## 5. Ticketing.Identity — UserId & Current User

### ✅ UserId là Guid
- `ICurrentUserContext.UserId` là `Guid?`.
- Toàn bộ Identity DB entities dùng `Guid UserId`.
- `ActorUserId` trong audit log là `Guid?`.
- **Khớp với giả định** `actor_id` nên là `Guid` (không phải string).

### ❌ Lệch — Spec dùng `string ActorId` trong entity Hold/Order
- **Đề xuất:** Đổi `ActorId` từ `string` sang `Guid` trong entity.

### ✅ Cách lấy current user: `ICurrentUserContext`
- Interface ở `Ticketing.Core.Abstractions`.
- Implementation `HttpCurrentUserContext` đăng ký Scoped qua `AddInfrastructure()`.
- Phương thức: `.UserId` (Guid?), `.UserEmail`, `.IsAuthenticated`, `.Roles`, `.Permissions`.

---

## 6. Ticketing.Api/Program.cs — Module Registration & Config

### ✅ Module registration pattern
```csharp
services.AddCatalogModule(builder.Configuration);
services.AddMapDefinitionModule(builder.Configuration);
services.AddInventoryModule(builder.Configuration);
services.AddBookingModule(builder.Configuration);
```
→ Extension method pattern, tên `Add{ModuleName}Module(configuration)`.

### ✅ Policy names (case-sensitive)
| Policy | Value |
|--------|-------|
| `"Customer"` | `RequireRole("customer")` |
| `"Organizer"` | `RequireRole("organizer")` |
| `"Admin"` | `RequireRole("admin")` |
| `"OrgMember"` | Custom `OrgMemberRequirement` |
| `"RequirePermission"` | Custom `PermissionRequirement` + `[RequirePermission("...")]` attribute |

### ✅ CORS policy name: `"Frontend"`

### ❌ Lệch — Connection string key là `"Postgres"`, không phải `"Default"`
- **Giả định trong spec SSE:** `configuration.GetConnectionString("Default")`.
- **Thực tế:** `"Postgres"` (trong `appsettings.json`: `"ConnectionStrings": { "Postgres": "..." }`).
- **Đề xuất:** Sửa SSE spec dùng `"Postgres"`.

---

## 7. Nginx Config

### ✅ Vị trí: `production/frontend/nginx.conf`

### Nội dung hiện tại:
```nginx
location /api/ {
    proxy_pass http://backend:8080;
    proxy_http_version 1.1;
    proxy_set_header Host $host;
    proxy_set_header X-Forwarded-Proto $scheme;
    proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
}
```

### ❌ Chưa có `proxy_buffering off` cho SSE route
- **Đề xuất:** Thêm block riêng cho `/api/inventory/shows/` với `proxy_buffering off; proxy_cache off; proxy_read_timeout 24h; chunked_transfer_encoding off;` — cần người vận hành hạ tầng thực hiện.

---

## 8. MapDefinition — Interface & Dependency

### ✅ Đã có `ISeatMapReader` (namespace `Ticketing.MapDefinition.Application.Abstractions`)
```csharp
public interface ISeatMapReader
{
    Task<int?> GetSectionCapacityAsync(Guid sectionId, CancellationToken cancellationToken = default);
}
```

### ✅ Implementation `InMemorySeatMapReader` — có comment "Khi MapDefinition có schema thật, thay bằng implementation đọc từ DbContext"

### ✅ Cần thêm interface mới `IMapDefinitionReader` (như spec đề xuất):
- `GetSectionLayoutAsync(Guid sectionId)` — chưa tồn tại, cần tạo mới.
- Giữ nguyên `ISeatMapReader` (Catalog đang dùng).

---

## 9. Shared Contracts Project

### ❌ Không có `Ticketing.Contracts` project
- **Giả định:** Có thể đặt shared event contract ở project dùng chung.
- **Thực tế:** `EventPublishedIntegrationEvent` được đặt trong `Ticketing.Catalog.Application.IntegrationEvents`.
- **Đề xuất:** Đặt `EventPublishedIntegrationEvent` và các event contracts dùng chung vào `Ticketing.Core` (đã có `Abstractions/`, `Resources/`, `Exceptions/`, `Models/` — có thể thêm `IntegrationEvents/`). Hoặc tạo `Ticketing.Core.IntegrationEvents` namespace. Không tạo project mới vì chưa có nhu cầu đủ lớn.

---

## 10. Module Dependencies (csproj)

### ✅ Inventory/Booking/MapDefinition csproj đã reference `Ticketing.Core` và `Ticketing.Infrastructure`

### ❌ Thiếu EF Core packages
- Inventory/Booking/MapDefinition chưa có `Npgsql.EntityFrameworkCore.PostgreSQL` và `Microsoft.EntityFrameworkCore.Design`.
- Cần thêm (giống Catalog):
  ```xml
  <PackageReference Include="Npgsql.EntityFrameworkCore.PostgreSQL" Version="9.0.3" />
  <PackageReference Include="Microsoft.EntityFrameworkCore.InMemory" Version="9.0.3" />
  <PackageReference Include="Microsoft.EntityFrameworkCore.Design" Version="9.0.3">
    <PrivateAssets>all</PrivateAssets>
    <IncludeAssets>runtime; build; native; contentfiles; analyzers; buildtransitive</IncludeAssets>
  </PackageReference>
  ```

---

## 11. Database Schema Convention

### ✅ Dùng chung 1 database, schema `public` (không Postgres schema riêng)
- Catalog: `events`, `shows`, `ticket_types`, `venues` (không prefix).
- Identity: `users`, `sessions`, `roles`, `permissions`, `user_roles`, `user_permissions`, `organization_members`, `audit_logs` (không prefix).
- **Đề xuất:** Inventory dùng `inventory_units`, `inventory_buckets`. Booking dùng `holds`, `hold_items`, `orders`, `order_items`, `idempotency_records`. MapDefinition dùng prefix `map_` (như spec) — hoặc không prefix nếu muốn nhất quán với Catalog.

---

## 12. Các interface chưa tồn tại — cần tạo mới

| Interface | Spec | Thực tế | Action |
|-----------|------|---------|--------|
| `ICrossModuleUnitOfWork` | Có trong spec | Chưa có | Cần tạo mới |
| `ICatalogTicketTypeReader` | Có trong spec (min/max order) | Chưa có | Cần tạo mới, Catalog expose |
| `IMapDefinitionReader` | Có trong spec (GetSectionLayoutAsync) | Chưa có | Cần tạo mới |
| `IInventoryReservationService` | Có trong spec | Chưa có | Cần tạo mới |
| `IInventoryProvisioningService` | Có trong spec | Chưa có | Cần tạo mới |
| `IAvailabilityNotifier` | Có trong spec SSE | Chưa có | Cần tạo mới |
| `IAvailabilityBroadcaster` | Có trong spec SSE | Chưa có | Cần tạo mới |

---

## Tổng hợp: Mục nào khớp, mục nào lệch

### ✅ Khớp giả định (có thể dùng lại spec nguyên bản)
1. Folder-based layering (Domain/Application/Infrastructure)
2. Namespace convention
3. Catalog đã có outbox event cho submit
4. `MemoryKeyedLockProvider` có sẵn (dùng cho non-critical locking)
5. Policy names (`Customer`, `Organizer`, `Admin`, `OrgMember`)
6. CORS policy name (`Frontend`)
7. `ISeatMapReader` interface có sẵn
8. Nginx config tồn tại ở `production/frontend/nginx.conf`
9. `ICurrentUserContext` + `UserId` là Guid

### ❌ Lệch — cần sửa spec trước khi code
1. **DB column convention:** PascalCase (không snake_case) → sửa migration SQL trong spec.
2. **`MinPerOrder`/`MaxPerOrder`** → sửa spec.
3. **Event type:** `EventPublishedIntegrationEvent` (cấp Event) → sửa spec.
4. **`IOutboxRepository`** → sửa spec.
5. **`IInboxRepository`** → sửa spec (không tạo bảng `inventory_inbox`).
6. **`ActorId` kiểu Guid** → sửa entity `Hold`/`Order` trong spec.
7. **Connection string key `"Postgres"`** → sửa spec.
8. **Error codes dùng int constants** → sửa spec (không tạo enum `BookingErrorCode` riêng).
9. **Thiếu EF Core packages** trong csproj Inventory/Booking/MapDefinition.
10. **Không có `Ticketing.Contracts`** → đặt event contracts trong `Ticketing.Core`.

---

## 13. Vấn đề bổ sung #1 — Xung đột Venue giữa Catalog và MapDefinition (do người phụ trách phát hiện)

### ⚠️ Xung đột khái niệm thật
- **Spec hiện tại:** `mapdefinition-design-spec.md` tạo entity `Venue` riêng trong `Ticketing.MapDefinition`.
- **Thực tế:** `Ticketing.Catalog` **đã có** entity `Venue` + API `POST /api/catalog/venues` (permission `catalog.events.create`) + `GET /api/catalog/venues/{id}` (public).

### Entity Venue thật trong Catalog
```csharp
public class Venue
{
    public Guid Id { get; private set; }
    public string Name { get; private set; } = null!;
    public string? Province { get; private set; }
    public string? District { get; private set; }
    public string? Ward { get; private set; }
    public string? AddressDetail { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }
}
```

### FE phụ thuộc luồng Venue hiện tại (kiểm tra `production/frontend`)
- `CreateEventPage.tsx` (line 254): `catalogApi.createVenue({...})` → `POST /api/catalog/venues`.
- `EventDetailPage.tsx` (line 64): `catalogApi.getVenue(ev.venueId)` → `GET /api/catalog/venues/{id}`.
- `useOrganizerEvents.ts`: cache `VenueDto` từ Catalog.

### Kết luận
- **MapDefinition KHÔNG được tạo Venue riêng.** `Section` phải tham chiếu `CatalogVenueId` (Guid, không có FK constraint xuyên module — giống cách `InventoryUnit.SeatDefinitionId` tham chiếu MapDefinition).
- MapDefinition chỉ sở hữu `Section`/`Row`/`SeatDefinition`.
- **Thiếu field:** Catalog `Venue` **không có `MapImageUrl`**. Nếu MapDefinition cần ảnh sơ đồ tổng thể, phải quyết định: (a) thêm field `MapImageUrl` vào Catalog Venue (sửa module đã hoàn thiện — cần phê duyệt), hoặc (b) MapDefinition tạo bảng phụ lưu ảnh theo `CatalogVenueId`. **Cần người phụ trách chốt.**

### ✅ ĐÃ CHỐT (xác nhận người phụ trách)
- MapDefinition **không tạo Venue riêng** — `Section` tham chiếu `CatalogVenueId` (Guid, không FK xuyên module).
- Ảnh sơ đồ tổng thể: **MapDefinition tạo bảng phụ** lưu theo `CatalogVenueId` (không sửa Catalog).

---

## 14. Vấn đề bổ sung #2 — Nguồn messageId cho Inbox dedup (do người phụ trách phát hiện)

### Đã xác minh từ code thật
- `FakeOutboxPublisher.PublishAsync` (OutboxRepository.cs line 240-260):
```csharp
var alreadyProcessed = await inbox.IsProcessedAsync("fake-publisher", message.Id.ToString("n"), cancellationToken);
...
await inbox.MarkProcessedAsync("fake-publisher", message.Id.ToString("n"), message.PayloadJson, cancellationToken);
```
- **messageId = `OutboxMessage.Id`** (khóa chính của bảng outbox_messages, sinh `Guid.NewGuid()` mỗi lần WriteAsync).
- **KHÔNG phải** `EventPublishedIntegrationEvent.EventId` (là ID của Catalog Event).

### Hệ quả cho consumer Inventory
- Consumer nhận `OutboxMessage` (có `Id`, `EventType`, `PayloadJson`) từ `IOutboxPublisher.PublishAsync` — **chính là message.Id** dùng làm messageId cho `IInboxRepository.IsProcessedAsync`/`MarkProcessedAsync`.
- Dedup an toàn vì mỗi outbox message có Id duy nhất; replay cùng 1 message (cùng Id) sẽ bị chặn.
- **Lưu ý:** vì messageId là outbox Id, không phải EventId, nên **không cần** phải lo chuyện "2 event publish cùng EventId" — mỗi lần publish là 1 outbox row mới, consumer xử lý riêng.

---

**Kết luận Phase 0 (cập nhật):** Đã hoàn tất đối chiếu. Có 10 điểm lệch + 2 vấn đề bổ sung cần xác nhận và sửa spec trước khi code Phase 1. Vui lòng xác nhận các đề xuất ở trên để tiếp tục.