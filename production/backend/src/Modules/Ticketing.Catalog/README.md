# Ticketing.Catalog

Module danh mục sự kiện: Event, Show, TicketType, Venue. Organizer quản lý nội dung, khách hàng xem public.

## Kiến trúc

```
Api/Controllers/    Events, Shows, TicketTypes, Venues
Api/DTOs/           CatalogRequests (CreateEventRequest, UpdateEventRequest, ...)
Application/Commands/  Create/Update/Submit/Cancel Event, Create/Cancel Show, Create/Close TicketType, CreateVenue
Application/Queries/   PublicEventQueries, OrganizerEventQueries, VenueQueries
Application/Dtos/      EventDto, ShowDto, TicketTypeDto, VenueDto + CatalogDtoMapper
Domain/Entities/       Event, Show, TicketType, Venue (+ enums: EventMode, EventStatus...)
Infrastructure/        CatalogDbContext (EF Core), CatalogRepository, Workers/ShowStatusWorker
Options/               CatalogOptions
```

Cross-module dependencies use `Ticketing.Core.Contracts`: Catalog reads immutable map snapshots through `IMapVersionReader` and provides `IMapDefinitionVenueScope` for MapDefinition lifecycle checks. Catalog does not reference the MapDefinition project. Media remains a direct dependency for banner reads (`IMediaReader`).

## Domain model (tóm tắt)

- **Event**: tiêu đề, mô tả, category, mode (Offline/Online), venue, banner media, thời gian. Vòng đời: `Draft → PendingReview → Published/Rejected → Cancelled`; gửi duyệt mặc định chờ admin phê duyệt.
- **Show**: một suất diễn của Event (start/end). Trạng thái tự chuyển theo thời gian qua `ShowStatusWorker` (poll `Catalog:StatusPollSeconds`).
- **TicketType**: loại vé của Show — GA hoặc Reserved Seating (có `SeatMapSectionId`), price, capacity, min/max per order, sale window. Có thể đóng bán sớm (close).
- **Venue**: địa điểm offline (province/district/ward/address).

## Endpoints

### Public (AllowAnonymous)
| Method | Route | Mô tả |
|---|---|---|
| GET | `/api/catalog/events` | Danh sách event Published/Completed; hỗ trợ `featured`, `uncategorized`, `sort=trending`, `q`, category và khoảng thời gian |
| GET | `/api/catalog/events/{id}` | Chi tiết event public |

`featured=true` chỉ trả event có `IsFeatured=true`; field này mặc định `false` và được lưu trong database.

### Organizer (`catalog.events.*`)
| Method | Route | Permission | Mô tả |
|---|---|---|---|
| GET | `/api/catalog/events/mine` | `catalog.events.read.own` | Event của user |
| GET | `/api/catalog/events/mine/{id}` | `catalog.events.read.own` | Chi tiết (mọi trạng thái) |
| POST | `/api/catalog/events` | `catalog.events.create` | Tạo Event (Draft), bắt buộc `bannerMediaId` |
| PUT | `/api/catalog/events/{id}` | `catalog.events.update` | Sửa (chỉ khi Draft) |
| POST | `/api/catalog/events/{id}/submit` | `catalog.events.publish` | Submit → PendingReview, admin duyệt để publish |
| POST | `/api/catalog/events/{id}/cancel` | `catalog.events.cancel` | Hủy event (kèm reason) |

**Shared duplication API:** `POST /api/objects/{objectType}/{id}/duplicate`. Each module registers an `IObjectDuplicator` with its object type, permission, and copy rules; Catalog registers `events`.

### Shows (`catalog.shows.manage`)
| Method | Route | Mô tả |
|---|---|---|
| POST | `/api/catalog/events/{eventId}/shows` | Tạo Show (Event còn Draft) |
| POST | `/api/catalog/shows/{showId}/cancel` | Hủy Show |

### TicketTypes (`catalog.tickettypes.manage`)
| Method | Route | Mô tả |
|---|---|---|
| POST | `/api/catalog/shows/{showId}/ticket-types` | Tạo TicketType (GA hoặc Reserved) |
| POST | `/api/catalog/ticket-types/{id}/close` | Đóng bán sớm |

### Venues
| Method | Route | Permission | Mô tả |
|---|---|---|---|
| POST | `/api/catalog/venues` | `catalog.events.create` | Tạo Venue |
| GET | `/api/catalog/venues/{id}` | `catalog.events.read.own` | Chi tiết Venue |

## Request mẫu

```json
POST /api/catalog/events
{
  "title": "Concert Anh Trai Say Hi",
  "description": "...",
  "category": "Music",
  "mode": "Offline",
  "venueId": "00000000-0000-0000-0000-000000000001",
  "bannerMediaId": "00000000-0000-0000-0000-000000000002",
  "startAt": "2026-12-01T19:00:00Z",
  "endAt": "2026-12-01T22:00:00Z"
}
```

## Lưu trữ & cấu hình

- `CatalogDbContext` (Postgres nếu có connection string, ngược lại InMemory).
- `CatalogOptions`:
```json
"Catalog": {
  "AutoApproveEvents": false,
  "StatusPollSeconds": 60
}
```
