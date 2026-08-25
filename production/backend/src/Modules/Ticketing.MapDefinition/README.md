# Ticketing.MapDefinition

Module định nghĩa sơ đồ chỗ ngồi (seat map) cho venue: section, capacity theo section,
kèm ảnh mặt bằng (VenueMapImage) và polygon hiển thị trên bản đồ.

## Kiến trúc

```
Api/Controllers/            VenueMapsController — GET public + PUT organizer
Api/                        Request/response DTOs (MapApiModels)
Application/Abstractions/   ISeatMapReader, IMapDefinitionReader
Application/VenueMapService — save/load sơ đồ theo venue (Map Editor)
Domain/                     Section, Row, SeatDefinition, VenueMapImage
Infrastructure/Services/    DbSeatMapReader, MapDefinitionReader, InMemorySeatMapReader
MapDefinitionModuleExtensions.cs
```

## Vai trò & dependency

- Upstream: **Ticketing.Identity** (chỉ dùng `[RequirePermission]` cho API organizer),
  Ticketing.Core / Ticketing.Infrastructure.
- Là dependency của **Catalog**: khi tạo `TicketType` loại Reserved Seating
  (`SeatMapSectionId`), Catalog đọc capacity của section qua `ISeatMapReader`.

## Endpoints

| Method | Path | Auth | Mô tả |
|---|---|---|---|
| GET | `/api/map/venues/{venueId}` | Anonymous | Đọc sơ đồ venue (ảnh nền + sections + rows). 404 nếu chưa có. |
| PUT | `/api/map/venues/{venueId}` | `catalog.events.update` | Lưu toàn bộ sơ đồ (replace-all), giữ stable id cho section/row/seat. |

Frontend tương ứng: Organizer Map Editor (`/my-events/:eventId/map`) và customer
viewer (`VenueSeatingMapView` nhúng trong trang chi tiết sự kiện).

## Triển khai hiện tại

- Persistence: Postgres khi có connection string, InMemory fallback cho dev/test.
- Ngữ nghĩa capacity: Ga → `GaCapacity`; Seated → số `SeatDefinition` IsActive.
- Save là replace-all kiểu PoC MapEditor nhưng tái sử dụng id cũ (section match theo
  Id/tên, row theo RowLabel, seat theo vị trí) vì Catalog/Inventory đã tham chiếu.
