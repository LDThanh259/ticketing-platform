# Ticketing.MapDefinition

Module định nghĩa sơ đồ chỗ ngồi (seat map) cho venue: section, capacity theo section,
kèm ảnh mặt bằng (VenueMapImage) và polygon hiển thị trên bản đồ.

## Kiến trúc

```
Api/Controllers/            VenueMapsController — organizer live/snapshot reads + writes
Api/                        Request DTOs (MapApiModels)
Application/VenueMapService — save/load sơ đồ theo venue (Map Editor)
Domain/                     Section, Row, SeatDefinition, VenueMapImage
Infrastructure/Services/    DbMapVersionReader, MapImageReferenceReader
MapDefinitionModuleExtensions.cs
```

Map snapshot response DTOs and cross-module interfaces live in
`Ticketing.Core.Contracts.MapDefinition`.

## Vai trò & dependency

- Hợp đồng authorization: **Ticketing.Core.Contracts**; Identity cung cấp policy handler và
  implementation. Các dependency khác: Ticketing.Core / Ticketing.Infrastructure và
  **Ticketing.Media** (`IMediaReader` để kiểm tra/attach ảnh nền Ready đúng owner/venue).
- **Catalog** and **Inventory** consume immutable snapshot contracts from
  `Ticketing.Core.Contracts.MapDefinition`; MapDefinition owns snapshot storage
  and `DbMapVersionReader`. Catalog supplies `IMapDefinitionVenueScope` through
  the same contract layer.

## Endpoints

| Method | Path | Auth | Mô tả |
|---|---|---|---|
| GET | `/api/map/venues/{venueId}` | Organizer + `catalog.events.update` | Đọc live sơ đồ venue (ảnh nền + sections + rows). 404 nếu chưa có. |
| GET | `/api/map/versions/{versionId}` | Organizer + `catalog.events.update` | Đọc snapshot bất biến đã gán; public viewer dùng route show-scoped của Catalog. |
| PUT | `/api/map/venues/{venueId}` | Organizer + `catalog.events.update` | Lưu toàn bộ sơ đồ (replace-all), giữ stable id cho section/row/seat. |
| POST | `/api/map/venues/{venueId}/versions` | Organizer + `catalog.events.update` | Đóng băng live map thành MapVersion idempotent theo `resourceId`. |

Frontend tương ứng: Organizer Map Editor (`/my-events/:eventId/map`) và customer
viewer (`VenueSeatingMapView` nhúng trong trang chi tiết sự kiện).

## Triển khai hiện tại

- Persistence: Postgres khi có connection string, InMemory fallback cho dev/test.
- Ngữ nghĩa capacity: Ga → `GaCapacity`; Seated → số `SeatDefinition` IsActive.
- Save là replace-all kiểu PoC MapEditor nhưng tái sử dụng id cũ (section match theo
  Id/tên, row theo RowLabel, seat theo vị trí) vì Catalog/Inventory đã tham chiếu.
