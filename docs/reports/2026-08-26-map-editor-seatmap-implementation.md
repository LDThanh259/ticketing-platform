# Báo cáo: Triển khai Map Editor & Seat Map Viewer + Seed dữ liệu demo

> Ngày: 2026-08-26
> Phạm vi: Sprint 07 (Map Editor production) — phần frontend view + API sơ đồ theo venue + dữ liệu seed.

## 1. Kết quả phần 1 — Cài đặt sơ đồ cho BTC & viewer cho khách hàng

### 1.1. Tham chiếu đã đọc

- Docs: `sprint-07-map-editor.md`, `ADR-007-map-rendering.md`, `api-contract.md`, `data-model.md`,
  `frontend-architecture.md`, `mvp-scope.md`, runbook `seed-map-data.md`.
- Backend: module `Ticketing.MapDefinition` (Section/Row/SeatDefinition/VenueMapImage, `ISeatMapReader`,
  `DbSeatMapReader`), Catalog controllers (pattern `[RequirePermission]`, envelope `ApiResponse<T>`).
- PoC: `poC/MapEditor/wwwroot/js/map-editor.js` (Konva zone editor: draw/select/pan, wheel-zoom,
  anchor drag, export/import JSON, customer preview).
- Frontend: `routes.ts`/`main.tsx`, `catalogApi.ts`/`apiClient.v2.ts`, wizard `CreateEventPage`,
  organizer `MyEventsPage`/`OrganizerLayout`, trang chi tiết `EventDetailPage`, trang benchmark `SeatingMapPage`.

### 1.2. Backend mới (module Ticketing.MapDefinition)

| File | Nội dung |
|---|---|
| `Api/MapApiModels.cs` | DTO save/load: section (polygon phẳng, màu, loại Ga/Seated, GaCapacity), rows (label + seatCount), response kèm seatCount |
| `Application/VenueMapService.cs` | Save replace-all kiểu PoC nhưng **giữ stable ID**: section match theo Id (hoặc tên khi client không gửi Id), row match theo RowLabel, seat tái sử dụng theo vị trí — vì Catalog TicketType và Inventory đã tham chiếu các ID này. Validate: tên trùng, polygon ≥ 3 đỉnh, GA bắt buộc capacity, giới hạn 100 section / 200 hàng / 200 ghế-hàng |
| `Api/Controllers/VenueMapsController.cs` | `GET /api/map/venues/{venueId}` — public (404 nếu venue chưa có sơ đồ); `PUT /api/map/venues/{venueId}` — quyền `catalog.events.update`, lỗi validate trả 422 |
| Tests `production/tests/Modules/Ticketing.MapDefinition.Tests` | 8 unit test trên EF InMemory: persist đầy đủ, stable-id khi save lại, replace-all xóa section thiếu, chặn tên trùng/GA thiếu capacity/type sai/polygon lỗi, GET venue trống = null |

Đăng ký DI (`VenueMapService`) + swagger tag "Map - Venue Maps"; thêm project reference
`Ticketing.MapDefinition → Ticketing.Identity`; cập nhật README của module.

Ngữ nghĩa capacity sau save khớp `DbSeatMapReader`: Ga → `GaCapacity`; Seated → số
`map_seat_definitions` có `is_active = true`. Nhờ vậy Catalog tạo TicketType Reserved Seating với
`seatMapSectionId` = section ID do editor lưu là hợp lệ mà không cần seed tay.

### 1.3. Frontend mới

| File | Vai trò |
|---|---|
| `src/shared/mapApi.ts` | Client `/api/map/venues/{venueId}` (GET trả null thay vì throw khi 404), resolve URL ảnh nền |
| `src/map/mapModel.ts` | Model zone phía editor, sinh nhãn hàng A..Z/AA..., bbox/polygon utils, convert DTO ↔ editor state, export/import JSON |
| `src/map/MapEditorPage.tsx` | **Map Editor cho BTC** tại `/my-events/:eventId/map` |
| `src/map/VenueSeatingMapView.tsx` | **Viewer đọc-only** cho khách hàng (tái sử dụng nhiều nơi) |

Tính năng editor (tham chiếu PoC, viết lại bằng React + react-konva):
- Nạp event của organizer để xác định venue; chặn thân thiện khi sự kiện Online/chưa có địa điểm.
- Upload ảnh mặt bằng qua Media module (`POST /api/media`), lưu đường dẫn tương đối `/api/media/{id}/download`.
- Tools S/D/P: chọn-sửa (kéo đỉnh anchor), vẽ polygon (click từng đỉnh, Enter hoàn tất, Esc hủy, preview nét đứt), pan; wheel-zoom giữ điểm dưới con trỏ; fit-to-screen.
- Thuộc tính khu vực: tên, loại Ghế cố định/Tự do (GA), danh sách hàng ghế (label + số ghế) hoặc capacity GA, màu preset + custom.
- Lưu → PUT replace-all → reload để đồng bộ ID server cấp; xuất/nhập JSON; cờ "Chưa lưu" + beforeunload guard; **Xem trước góc nhìn khách hàng** dựng từ state hiện tại bằng chính viewer thật.

Viewer: hover tooltip (tên, loại, sức chứa, giá từ theo ticket types), click chọn khu vực, legend chips
(accessible alternative cho canvas), zoom/pan; tự ẩn khi venue chưa công bố sơ đồ.

Tích hợp:
- `main.tsx`: route `/my-events/:eventId/map` (ProtectedRoute, lazy-load — bundle riêng ~9.6KB gzip).
- `MyEventsPage`: quick action **"Sơ đồ ghế"** trên thẻ sự kiện → mở editor.
- `EventDetailPage`: tải sơ đồ best-effort theo `event.venueId`, hiển thị trước khung "Thông tin vé";
  giá hiển thị trên sơ đồ lấy từ ticket types nhóm theo `seatMapSectionId`; chọn khu vực ↔ làm nổi
  hạng vé tương ứng (và click hạng vé cũng chọn ngược khu vực).

### 1.4. Kiểm chứng phần 1

- `dotnet build Ticketing.Api` OK (0 lỗi); module tests 8/8 pass.
- Frontend `tsc --noEmit` OK, eslint OK (max-warnings 0), `npm run build` OK.
- Smoke test API chạy InMemory: `GET /api/map/venues/{guid}` → 404 đúng envelope; `PUT` không session
  bị middleware CSRF/auth chặn đúng pipeline.

## 2. Phần 2 — Báo cáo này + Seed dữ liệu thật vào Postgres

### 2.1. Công cụ seed

- Tool console: `production/backend/tools/DbSeeder` (net9.0 + Npgsql).
  Chạy: `dotnet run --project production/backend/tools/DbSeeder`.
  - Connection string mặc định đọc từ env `TICKETING_SEED_CONN`, fallback về chuỗi dev chuẩn
    `Host=localhost;Port=5432;Database=ticketing_dev;Username=postgres;Password=postgres`.
  - `--check` để chỉ khảo sát/số đếm, không ghi.
  - File media SVG được ghi vào storage Local của API
    (`Ticketing.Api/bin/Debug/net9.0/App_Data/media/{owner}/{yyyy}/{MM}/...`) khớp
    `LocalStorageProvider` (root `App_Data/media` neo vào bin của API).
- Toàn bộ seed dùng GUID cố định ⇒ **chạy lại an toàn (idempotent)**: tool xóa đúng phạm vi seed cũ
  (theo venue/event ID cố định) rồi nạp mới, không đụng dữ liệu khác của bạn.

### 2.2. Dữ liệu seed (3 venue + 3 sự kiện Published + sơ đồ ghế đầy đủ)

| Venue | Sơ đồ | Sự kiện (Published) | Hạng vé |
|---|---|---|---|
| Nhà Văn Hóa Thanh Niên (Q.1, TP.HCM) | Khán đài A (5×10 ghế), Khán đài B (4×8 ghế), Fanpit GA 500 + ảnh nền | Đêm Nhạc Acoustic: Season Finale (+14 ngày) | VIP 1.200.000đ (section A), Standard 700.000đ (section B), Fanpit 450.000đ (GA section) |
| Cung Văn Hóa Hữu Nghị (Hà Nội) | Tầng 1 (6×12 ghế), Sân Khấu Đứng GA 800 + ảnh nền | Hội Nghị Lập Trình Viên 2026 (+30 ngày) | Early Bird 900.000đ (section Tầng 1), Regular 550.000đ (GA section) |
| Khu Đô Thị Phú Mỹ Hưng (TP.HCM) | Cánh Đồng GA 2000, VIP Stand GA 60 + ảnh nền | Lễ Hội Âm Nhạc Đường Phố (+45 ngày) | Phổ Thông 300.000đ (không section — GA thuần), VIP 1.500.000đ (section VIP Stand) |

Chi tiết kỹ thuật:
- `events.status='Published'`, `approved_at=now()` → hiện ngay trên trang chủ/chi tiết; thời gian diễn ra
  tính theo `now() + interval` nên luôn trong tương lai.
- Ticket types trạng thái `OnSale`, cửa sổ bán `now()-1d → giờ diễn`; giá khớp capacity section
  (Catalog sẽ validate được nếu tạo lại qua API).
- Polygon các khu vực được đặt khớp bố cục ảnh nền SVG (sân khấu phía trên) để viewer nhìn "thật".
- Ảnh banner sự kiện + ảnh nền sơ đồ là asset thật trong bảng `media_assets` (kind Image, status Ready,
  storage Local) ⇒ tải qua `GET /api/media/{id}/download` như ảnh upload bình thường.

### 2.3. Kết quả đã thực thi (đã chạy trên DB thật `ticketing_dev` @ localhost:5432)

Tool seed đã chạy thành công, transaction committed:

```
media_assets : +6 SVG (3 banner sự kiện Ready, 3 ảnh nền sơ đồ)
venues       : +3
map_venue_images : +3   sections: +7 (2 seated + 5 GA)   rows: +15   seats active: +154
events       : +3 Published    shows: +3 Scheduled    ticket_types: +7 OnSale
```

Số liệu verify trong DB: Khán đài A = 5 hàng/50 ghế, Khán đài B = 4/32, Tầng 1 = 6/72,
Fanpit GA 500, Sân Khấu Đứng GA 800, Cánh Đồng GA 2000, VIP Stand GA 60.

Verify qua API public (API chạy với Postgres thật):

```
GET /api/catalog/events/c1000000-...-01 → Đêm Nhạc Acoustic | status=Published(2) | shows=1 | tickets=3
    └─ "VIP - Khán đài A" price=1.200.000 seatMapSectionId=b1000000-...-01 ✓
GET /api/map/venues/a1000000-...-01     → 3 zones (points=8, màu đúng):
    Fanpit(GA,500,#10b981) · Khán đài A(Seated,50,#3b82f6) · Khán đài B(Seated,32,#f59e0b)
    bg=/api/media/f2000000-...-01/download ✓
GET /api/media/f1000000-...-01/download → HTTP 200 image/svg+xml (825 B) ✓
```

### 2.4. Cách tự kiểm chứng

```powershell
# Xem lại số liệu bất kỳ lúc nào (không ghi DB)
dotnet run --project production/backend/tools/DbSeeder -- --check
```

Xem trên SPA (`npm run dev` ở `production/frontend`):
- Trang chủ `http://localhost:5173/` → thấy 3 sự kiện mới (banner SVG hiển thị).
- Chi tiết `http://localhost:5173/event/c1000000-0000-0000-0000-000000000001` → mục
  **Sơ đồ chỗ ngồi** với 3 khu vực + giá vé theo khu.
- Editor `http://localhost:5173/my-events/c1000000-0000-0000-0000-000000000001/map`
  → mở sơ đồ đã lưu để chỉnh sửa tiếp (đăng nhập organizer).

## 3. Hạn chế & đề xuất tiếp theo

1. PUT sơ đồ hiện dùng permission `catalog.events.update` (chưa tách `map.edit`/`map.publish`
   theo `authentication-authorization.md`) — cần seed permission riêng khi làm sprint hardening.
2. Chưa có versioning/publish immutable cho map (Sprint 07 full scope) — hiện save-in-place.
3. Editor chưa có undo/redo và autosave draft ETag (nằm trong phạm vi Sprint 07 dự kiến).
4. Seat positions do editor sinh là lưới tuyến tính trong bbox polygon — đủ cho MVP, chưa tối ưu
   map dạng cong.
