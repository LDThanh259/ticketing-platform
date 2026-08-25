# Thiết kế chi tiết — Ticketing.MapDefinition

**Ngày:** 2026-08-23
**Trạng thái:** Design baseline, chưa code
**Phạm vi:** `Ticketing.MapDefinition` (định nghĩa tĩnh) + phần consumer trong `Ticketing.Inventory` (nhận event, sinh inventory)
**Điểm nối tiếp:** ADR-003, ADR-006 trong `ADR-booking-inventory-consistency.md`; bổ sung **ADR-010** dưới đây

> ⚠️ Cách đọc: nhãn **[GIẢ ĐỊNH]** là suy luận chưa xác nhận với code thật, cần đối chiếu trước khi implement — theo đúng nguyên tắc đã áp dụng ở Implementation Spec Inventory/Booking.

---

## 0.1. Bảng contract "trường nào sinh ra gì" (F13 — chốt 2026-08-25)

> Bổ sung sau review: phát hiện mâu thuẫn giữa ngữ nghĩa Catalog và hành vi consumer
> khiến bucket GA không bao giờ được provision cho TicketType không gán section.
> Đã fix trong `EventPublishedConsumer` + test `Handle_TicketTypeWithoutSection_ProvisionsGaBucketFromPayloadCapacity`.

Nguồn sự thật: `EventPublishedIntegrationEvent.TicketTypes[]` (`Ticketing.Core/Contracts/IntegrationEvents/CatalogIntegrationEvents.cs`), mapper truyền thẳng field gốc từ Catalog (`SubmitEventCommandHandler.PublishIntegrationEventAsync`) — không có lớp mapping trung gian đổi dữ liệu.

| Trường trên TicketTypePayload | SeatMapSectionId != null, section Seated | SeatMapSectionId != null, section Ga | **SeatMapSectionId == null (GA/online)** |
|---|---|---|---|
| Ai sinh inventory? | `ProvisionSeatsAsync` — 1 InventoryUnit / seat active | `ProvisionGaBucketAsync` — bucket theo `layout.GaCapacity` | `ProvisionGaBucketAsync` — bucket theo **`tt.Capacity` của payload** (fix F13) |
| Cần MapDefinition? | Có (danh sách ghế) | Có (đọc GaCapacity) | **Không** |
| Capacity nào là chuẩn? | Số ghế active của section (Catalog đã validate TT.Capacity ≤ số ghế lúc tạo) | `Section.GaCapacity` | `TicketTypePayload.Capacity` |

**Quy ước bắt buộc ghi vào mọi tài liệu liên quan:**
1. TicketType GA/online **không bắt buộc** phải gán `SeatMapSectionId`; khi null, capacity nguồn sự thật là `Capacity` của chính TicketType tại thời điểm publish (snapshot trong event).
2. TicketType seated **phải** có `SeatMapSectionId` trỏ section `Seated` tồn tại; section missing → consumer skip + warning (không fail message).
3. `Capacity <= 0` mà không có section → skip provisioning + warning (dữ liệu bất thường).
4. Unique index phía Inventory: `(ShowId, SeatDefinitionId)` cho unit, `TicketTypeId` cho bucket — replay/consumer chạy lại không sinh trùng.

---

## ADR-010: Ranh giới MapDefinition/Inventory và cơ chế Instantiate

**Quyết định:** MapDefinition sở hữu toàn bộ dữ liệu định nghĩa tĩnh (Venue/Section/Row/SeatDefinition). Inventory **không gọi trực tiếp** MapDefinition tại thời điểm Catalog submit event. Thay vào đó:

1. Catalog phát outbox event `ShowPublished` (payload gồm `ShowId` + danh sách `(TicketTypeId, SectionId)` — dữ liệu này Catalog đã có sẵn qua field `TicketType.SeatMapSectionId`).
2. `Ticketing.Inventory` có 1 outbox **consumer** (inbox pattern) lắng nghe `ShowPublished`.
3. Khi nhận event, Inventory gọi **in-process** vào `IMapDefinitionReader` (interface do MapDefinition expose, không qua HTTP — cùng process trong modular monolith) để lấy layout của từng Section.
4. Inventory tự sinh `InventoryUnit` (nếu Section là `Seated`) hoặc `InventoryBucket` (nếu `GA`) cho show đó, trong 1 transaction, có inbox dedup theo `event_id` để tránh sinh trùng nếu event bị replay.

**Lý do:** Giữ Catalog (đã hoàn thiện, đang chạy tốt) không cần biết đến sự tồn tại của Inventory/MapDefinition — giảm coupling, đúng pattern outbox/inbox đã dùng cho Notification. Đổi lại, có độ trễ nhỏ (vài trăm ms) giữa lúc submit và lúc inventory sẵn sàng — chấp nhận được vì đây không phải thao tác cần phản hồi tức thời cho Organizer.

**Hệ quả:** Cần thêm bảng `inbox_messages` (hoặc dùng chung cơ chế Inbox đã có ở `Ticketing.Infrastructure` — xem mục 5) trong `Ticketing.Inventory` để dedup theo `event_id`.

---

## 1. Phạm vi dữ liệu — nhắc lại ranh giới đã chốt

```
MapDefinition trả lời:  "Ghế này CÓ TỒN TẠI không, và nó tên gì?"
Inventory trả lời:      "Ghế này (đã tồn tại) CÒN TRỐNG không, cho SHOW nào?"
```

MapDefinition **không** biết ShowId, không biết trạng thái bán vé. Một `SeatDefinition` sống độc lập với vòng đời của bất kỳ show nào dùng Section chứa nó.

---

## 2. Domain entities

```csharp
namespace Ticketing.MapDefinition.Domain;

public class Venue
{
    public Guid Id { get; set; }
    public string Name { get; set; } = default!;
    public string? Address { get; set; }
    public string? MapImageUrl { get; set; }        // ảnh sơ đồ tổng thể — tái dùng ý tưởng upload ảnh từ PoC
    public ICollection<Section> Sections { get; set; } = new List<Section>();
}

public class Section
{
    public Guid Id { get; set; }
    public Guid VenueId { get; set; }
    public string Name { get; set; } = default!;        // "Khán đài A", "Fanpit"
    public SectionType Type { get; set; }
    public string? PolygonPointsJson { get; set; }       // tọa độ hiển thị trên bản đồ — CHỈ để vẽ UI, không phải nguồn sự thật về ghế
    public string? Color { get; set; }

    // Chỉ có ý nghĩa khi Type = Ga
    public int? GaCapacity { get; set; }

    public ICollection<Row> Rows { get; set; } = new List<Row>();   // chỉ có khi Type = Seated
}

public enum SectionType { Ga, Seated }

public class Row
{
    public Guid Id { get; set; }
    public Guid SectionId { get; set; }
    public string RowLabel { get; set; } = default!;   // "A", "B"
    public int DisplayOrder { get; set; }

    public ICollection<SeatDefinition> Seats { get; set; } = new List<SeatDefinition>();
}

public class SeatDefinition
{
    public Guid Id { get; set; }
    public Guid RowId { get; set; }
    public string SeatNumber { get; set; } = default!;  // "1", "2"... để dạng string vì có thể có "1A", "1B" (ghế đôi)
    public decimal? PositionX { get; set; }              // tùy chọn, dùng nếu hiển thị sơ đồ trực quan
    public decimal? PositionY { get; set; }
    public bool IsActive { get; set; } = true;           // false = ghế đã bị loại bỏ vĩnh viễn (hỏng, cột che khuất...)
}
```

> ⚠️ **[GIẢ ĐỊNH]** `PolygonPointsJson` lưu dạng JSON string thay vì bảng con `SectionVertex` — vì đây thuần là dữ liệu hiển thị, không cần query theo từng điểm. Nếu Postgres của hệ thống dùng `jsonb` cho các trường tương tự ở module khác (ví dụ Catalog lưu rich-text mô tả event dạng gì?), nên đối chiếu và đổi kiểu cột cho nhất quán.

---

## 3. Migration SQL

```sql
CREATE TABLE map_venues (
    id UUID PRIMARY KEY,
    name TEXT NOT NULL,
    address TEXT NULL,
    map_image_url TEXT NULL
);

CREATE TABLE map_sections (
    id UUID PRIMARY KEY,
    venue_id UUID NOT NULL REFERENCES map_venues(id),
    name TEXT NOT NULL,
    type TEXT NOT NULL,                 -- 'Ga' | 'Seated'
    polygon_points_json JSONB NULL,
    color TEXT NULL,
    ga_capacity INT NULL,
    CONSTRAINT chk_section_type_capacity CHECK (
        (type = 'Ga' AND ga_capacity IS NOT NULL) OR
        (type = 'Seated' AND ga_capacity IS NULL)
    )
);

CREATE TABLE map_rows (
    id UUID PRIMARY KEY,
    section_id UUID NOT NULL REFERENCES map_sections(id),
    row_label TEXT NOT NULL,
    display_order INT NOT NULL DEFAULT 0,
    CONSTRAINT uq_row_per_section UNIQUE (section_id, row_label)
);

CREATE TABLE map_seat_definitions (
    id UUID PRIMARY KEY,
    row_id UUID NOT NULL REFERENCES map_rows(id),
    seat_number TEXT NOT NULL,
    position_x NUMERIC NULL,
    position_y NUMERIC NULL,
    is_active BOOLEAN NOT NULL DEFAULT true,
    CONSTRAINT uq_seat_per_row UNIQUE (row_id, seat_number)
);
CREATE INDEX ix_seat_definitions_row_active ON map_seat_definitions (row_id) WHERE is_active = true;
```

> ⚠️ **[GIẢ ĐỊNH]** prefix bảng `map_` để tránh đụng tên với bảng khác trong cùng database (modular monolith dùng chung 1 Postgres instance, nhiều module). Cần xác nhận có convention prefix theo module đang áp dụng ở Catalog/Identity không (ví dụ Catalog có prefix `catalog_` không, hay để tên thuần và dựa vào schema riêng theo module?). Nếu hệ thống dùng **Postgres schema riêng cho mỗi module** (`CREATE SCHEMA mapdefinition;`) thay vì prefix tên bảng, phải đổi toàn bộ theo hướng đó.

---

## 4. API — CRUD cho Organizer/Admin (tách biệt hoàn toàn luồng mua vé)

> ⚠️ **[GIẢ ĐỊNH]** route prefix `/api/map-definition`, theo pattern các module khác (`/api/catalog`, `/api/notifications`).

| Method | Route | Policy [GIẢ ĐỊNH] | Mô tả |
|---|---|---|---|
| `POST` | `/api/map-definition/venues` | `Organizer` | Tạo venue |
| `POST` | `/api/map-definition/venues/{id}/sections` | `Organizer` | Tạo section (Ga hoặc Seated) |
| `POST` | `/api/map-definition/sections/{id}/rows` | `Organizer` | Tạo row (chỉ khi section Seated) |
| `POST` | `/api/map-definition/rows/{id}/seats` | `Organizer` | Tạo seat, hoặc bulk-create (xem mục 4.1) |
| `PATCH` | `/api/map-definition/seats/{id}` | `Organizer` | Cập nhật `IsActive` (đánh dấu ghế hỏng) |
| `GET` | `/api/map-definition/sections/{id}/layout` | public/internal | Trả toàn bộ Row+Seat đang active — dùng cho FE hiển thị sơ đồ chọn ghế |

### 4.1 Bulk-create ghế — tránh gọi API N lần cho 1 hàng 20 ghế

```csharp
public record BulkCreateSeatsRequest(
    string RowLabel,
    int FromSeatNumber,
    int ToSeatNumber
);
```
Sinh tự động `SeatNumber` từ `FromSeatNumber` đến `ToSeatNumber` — đủ cho phần lớn trường hợp thực tế (hàng ghế đánh số liên tục). Trường hợp đánh số không liên tục (bỏ số 13, ghế đôi "1A/1B") dùng API tạo từng ghế riêng.

---

## 5. Interface expose cho Inventory — `IMapDefinitionReader`

Mở rộng từ `ISeatMapReader` hiện có, **giữ nguyên method cũ** để không phá Catalog đang dùng:

```csharp
namespace Ticketing.MapDefinition.Application;

public interface ISeatMapReader   // giữ nguyên, Catalog đang dùng để validate capacity
{
    Task<int?> GetSectionCapacityAsync(Guid sectionId, CancellationToken ct = default);
}

// MỚI — dùng bởi Inventory consumer khi Instantiate
public interface IMapDefinitionReader
{
    Task<SectionLayout?> GetSectionLayoutAsync(Guid sectionId, CancellationToken ct = default);
}

public record SectionLayout(
    Guid SectionId,
    SectionType Type,
    int? GaCapacity,                          // có giá trị nếu Type = Ga
    IReadOnlyList<SeatLayoutItem> Seats        // rỗng nếu Type = Ga
);

public record SeatLayoutItem(Guid SeatDefinitionId, string RowLabel, string SeatNumber);
```

`InMemorySeatMapReader` hiện tại sẽ được thay bằng implementation đọc `MapDefinitionDbContext` — đúng như comment sẵn có trong code (*"Khi MapDefinition có schema thật, thay bằng implementation đọc từ DbContext"*). `IMapDefinitionReader` là interface mới hoàn toàn, không thay thế cái cũ.

---

## 6. Event contract & consumer — cơ chế Instantiate (Phương án B)

### 6.1 Event do Catalog phát ra

> ⚠️ **[GIẢ ĐỊNH — QUAN TRỌNG]** Catalog hiện **chưa được xác nhận** là đã phát outbox event nào cho hành động "submit event" (`POST /events/{id}/submit`). Cần kiểm tra `Ticketing.Catalog` xem đã có outbox integration chưa. Nếu chưa, **đây là việc phải thêm vào Catalog** (thay đổi module đã hoàn thiện) — cần báo trước cho team phụ trách Catalog, không tự ý sửa.

```csharp
// Payload — namespace [GIẢ ĐỊNH], cần đặt ở project dùng chung (Ticketing.Core hoặc Ticketing.Infrastructure.Contracts)
// để cả Catalog (publisher) và Inventory (consumer) reference được mà không phải reference chéo module
public record ShowPublishedEvent(
    Guid ShowId,
    IReadOnlyList<ShowTicketTypeSection> TicketTypeSections
);

public record ShowTicketTypeSection(Guid TicketTypeId, Guid SectionId);
```

> ⚠️ **[GIẢ ĐỊNH]** Đặt contract event dùng chung ở đâu là vấn đề kiến trúc cần chốt — nếu để trong `Ticketing.Catalog`, Inventory phải reference ngược lại Catalog (vi phạm hướng phụ thuộc mong muốn). Đề xuất tạo 1 project nhỏ `Ticketing.Contracts` (chỉ chứa record/interface event dùng chung, không có logic) — cần xác nhận solution có sẵn project dạng "shared contracts" nào chưa (có thể `Ticketing.Core` đã đóng vai trò này).

### 6.2 Consumer trong Inventory

```csharp
namespace Ticketing.Inventory.Application;

public class ShowPublishedConsumer(
    IMapDefinitionReader mapReader,
    IInventoryProvisioningService provisioningService,
    IInboxStore inboxStore)          // ⚠️ [GIẢ ĐỊNH] interface Inbox thật — xem mục 6.3
{
    public async Task HandleAsync(ShowPublishedEvent evt, string eventId, CancellationToken ct)
    {
        if (await inboxStore.IsProcessedAsync(eventId, ct))
            return;   // dedup — event đã xử lý, no-op

        foreach (var mapping in evt.TicketTypeSections)
        {
            var layout = await mapReader.GetSectionLayoutAsync(mapping.SectionId, ct);
            if (layout is null) continue;   // ⚠️ nên log warning — section không tồn tại là bất thường

            if (layout.Type == SectionType.Seated)
                await provisioningService.ProvisionSeatsAsync(evt.ShowId, mapping.TicketTypeId, layout.Seats, ct);
            else
                await provisioningService.ProvisionGaBucketAsync(evt.ShowId, mapping.TicketTypeId, layout.GaCapacity!.Value, ct);
        }

        await inboxStore.MarkProcessedAsync(eventId, ct);
    }
}
```

`IInventoryProvisioningService` là tầng mới trong Inventory, tách biệt với `IInventoryReservationService` (đọc/ghi lúc khách mua vé) — vì đây là ghi 1 lần lúc publish, không nằm trong transaction chia sẻ với Booking (ADR-006 chỉ áp dụng cho luồng Hold, không áp dụng ở bước Instantiate này).

### 6.3 Inbox — dùng chung hạ tầng có sẵn hay tự viết riêng?

> ⚠️ **[GIẢ ĐỊNH — CẦN XÁC NHẬN TRƯỚC TIÊN]** Mô tả hệ thống có nhắc "Outbox/Inbox pattern (Postgres/InMemory) + OutboxWorker background service" ở `Ticketing.Infrastructure`. Cần xem interface `IInboxStore`/tương đương thật ở đây — **không tự viết bảng inbox riêng cho Inventory nếu hạ tầng chung đã có sẵn**, tránh trùng lặp.

---

## 7. Vòng đời dữ liệu — điều cần làm rõ để tránh incident

**Câu hỏi cần trả lời trước khi code:** nếu Organizer sửa `SeatDefinition` (đổi `IsActive = false` cho 1 ghế) **sau khi** show đã publish và đã có `InventoryUnit` sinh ra từ ghế đó, chuyện gì xảy ra?

**Quyết định đề xuất:** `InventoryUnit` đã sinh ra là **snapshot đóng băng** — không tự động đồng bộ ngược khi MapDefinition thay đổi. Muốn chặn bán 1 ghế cụ thể sau khi show đã publish, Organizer phải thao tác trực tiếp trên `InventoryUnit` (đổi status sang `Blocked`) qua 1 API riêng của Inventory/Admin, không sửa qua MapDefinition. Điều này cần ghi rõ trong tài liệu vận hành cho đội Organizer, tránh nhầm lẫn "sửa map thì tự động cập nhật vé đang bán."

---

## 8. Checklist đối chiếu trước khi implement

- [ ] Xác nhận Catalog đã có outbox integration cho hành động submit event chưa — nếu chưa, cần lên kế hoạch sửa Catalog riêng
- [ ] Xác nhận vị trí đặt shared event contract (`ShowPublishedEvent`) — có `Ticketing.Contracts` sẵn không
- [ ] Xác nhận interface `IInboxStore`/tương đương thật ở `Ticketing.Infrastructure`, dùng lại thay vì viết mới
- [ ] Xác nhận convention prefix bảng hay Postgres schema riêng theo module
- [ ] Xác nhận kiểu lưu `PolygonPointsJson` (jsonb hay text) theo convention cột JSON đã dùng ở module khác
- [ ] Xác nhận policy `Organizer` chính xác tên, có áp dụng đúng cho route MapDefinition không (khác Catalog vì đây không thuộc field của 1 Event cụ thể mà thuộc Venue độc lập)
- [ ] Chốt với team sản phẩm: editor vẽ polygon (kế thừa ý tưởng PoC MapEditor) có nằm trong scope lần này không, hay chỉ cần API CRUD thuần (nhập tay qua form/JSON) cho MVP — ảnh hưởng lớn đến effort FE

---

## 9. Ngoài phạm vi tài liệu này (out of scope)

- Frontend editor (vẽ polygon, upload ảnh, kéo-thả) — nếu cần, đây là 1 spec FE riêng, có thể tái sử dụng UX pattern từ `PoC/MapEditor` (Konva.js) nhưng phải viết lại bằng React để khớp `production/frontend`, không port thẳng code Razor/JS thuần.
- Pricing theo section (section VIP giá khác section thường) — thuộc Catalog (`TicketType` đã có field giá), MapDefinition không quản lý giá.
- Auto-assign ghế liền kề khi khách chọn "2 ghế cạnh nhau" không quan tâm ghế nào — là logic nghiệp vụ thuộc `Ticketing.Booking`, dùng dữ liệu `RowLabel`/`SeatNumber` từ Inventory (denormalized) để tính "liền kề", không thuộc MapDefinition.
