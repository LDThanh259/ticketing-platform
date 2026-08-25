# Báo cáo tổng hợp: Liên kết khu vực ↔ hạng vé + lưới ghế trong Map Editor

> Ngày: 26/08/2026 · Phạm vi: `production/backend` (MapDefinition, Catalog), `production/frontend`
> Tiền đề: các commit `b20a6c2` (Map Editor + viewer + DbSeeder), `6af7230` (xoay ảnh nền + sửa mất map), `bcf24e0` (dropdown gán khu vực ở wizard)

---

## 1. Bối cảnh & vấn đề

Sau khi thêm dropdown gán khu vực ở **Bước 2 (wizard)**, phát hiện luồng bị **ngược thực tế vận hành**:

| Vấn đề | Hệ quả |
|---|---|
| Khu vực ghế chỉ tạo được **sau khi** sự kiện tồn tại (cần venueId) → liên kết phải làm ở wizard, nơi organizer chưa vẽ xong sơ đồ | Organizer phải nhảy qua lại 2 màn hình; dễ gán sai khu vực vì chưa thấy trực quan |
| Khu vực seated chỉ render **polygon**, không thấy lưới ghế theo cấu hình hàng × số lượng | Không biết khu vực trông thế nào khi bán |
| Không có cách tạo layout ghế bất kỳ (hàng gấp khúc, bỏ ghế cầu thang...) | Chỉ được lưới chuẩn từ server sinh |
| Validate số vé ↔ sức chứa chỉ có ở **lần tạo hạng vé** (backend) | Sửa map sau đó (xóa ghế) không bị chặn → dữ liệu lệch |

## 2. Giải pháp đã triển khai

### 2.1. Backend — MapDefinition: layout ghế chi tiết

**File:** `Api/MapApiModels.cs`, `Application/VenueMapService.cs`

- `RowRequest.Seats` (tuỳ chọn): danh sách `{ seatNumber, positionX?, positionY?, isActive? }`.
- **2 chế độ sync ghế trong `ApplyRows`:**
  - Có `Seats` → `SyncSeatsDetailed`: match **theo SeatNumber** giữ nguyên id, cập nhật vị trí/active, thêm mới, **xóa phần thừa** — cho phép tắt ghế & thêm ghế ngoài lưới.
  - Không có `Seats` → lưới theo `SeatCount` như cũ (backward-compatible với payload cũ).
- `MapRowDto.Seats` trả kèm layout đầy đủ khi GET (id/number/vị trí/active) để editor khôi phục đúng trạng thái tay.
- Validation mới: trùng số ghế trong hàng, số ghế ≤ 200/hàng, tọa độ |v| ≤ 100000; `seatCount` response = **chỉ đếm ghế ACTIVE**.

### 2.2. Backend — Catalog: cập nhật liên kết hạng vé

**File:** `Domain/Entities/TicketType.cs`, `Application/Commands/UpdateTicketTypeCommandHandler.cs` (mới), `Api/Controllers/TicketTypesController.cs`

- Endpoint mới: **`PUT /api/catalog/ticket-types/{id}`** body `{ seatMapSectionId?, seatMapSectionSpecified, capacity? }`.
- Domain method mới (có guard):
  - `RelinkSeatMap(Guid?)` — gắn/bỏ khu vực, chặn trên loại vé đã Closed.
  - `SetCapacityBeforePublish(int)` — điều chỉnh capacity **chỉ trước publish** (giữ nguyên tôn giáo "capacity immutable sau publish").
- Handler kiểm tra: quyền organizer sở hữu event (`ForbiddenException`), trạng thái Draft/PendingReview (`ConflictException`), và validate chéo module qua `ISeatMapReader.GetSectionCapacityAsync`:
  - capacity vượt sức chứa khu vực → 400 `SeatMapSectionCapacityExceeded`;
  - **tính cả TỔNG capacity các hạng vé khác đang gắn cùng khu vực** (nhiều show dùng chung section).

### 2.3. Frontend — Map Editor (`src/map/`)

**mapModel.ts**
- Model `EditorSeat { n, x, y, active }`; `EditorZoneRow.seats?`; parse từ GET (`sectionToEditorZone`) và import JSON.
- `displaySeatRows(zone)`: hàng có layout tay dùng layout, hàng thiếu tự sinh lưới chuẩn từ bbox (dùng lại `generateSeatPositions`).
- `materializeSeatLayout`, `nextSeatNumber` (max số nguyên + 1), `rotateSeatsOnce` (xoay ghế cùng ảnh nền), `zoneSeatCapacity` đếm ghế active.
- `editorZoneToRequest`: hàng có layout gửi mảng `seats` đầy đủ (kể cả ghế tắt); ngược lại gửi `seatCount` legacy.

**MapEditorPage.tsx**
- **Lưới ghế render cho mọi zone seated** (Circle nhỏ: trắng = đang bán, xám #374151 = tắt, viền màu zone khi zone được chọn).
- **Tắt/bật ghế**: chọn zone → click trực tiếp lên ghế trên canvas.
- **Thêm ghế ngoài grid**: nút "＋ Thêm ghế" trong card thuộc tính (hoặc Esc thoát) → click canvas đặt ghế mới vào **hàng gần điểm click nhất**, số ghế tự tăng.
- Xoay ảnh nền 90° xoay **cả polygon lẫn toạ độ ghế layout tay**.
- **Panel "Liên kết hạng vé"** trong card thuộc tính zone:
  - Chip các hạng vé đã gắn (tên + capacity) kèm nút bỏ liên kết;
  - Dropdown "＋ Gắn hạng vé…" liệt kê hạng vé còn lại;
  - Dòng auto-validate trực tiếp: `Sức chứa N · hạng vé cần M ✓` hoặc đỏ `⚠ Vượt X chỗ`.
- **Chặn LƯU khi vượt chỗ**: duyệt mọi zone so tổng capacity hạng vé (đã tính pending relink) vs sức chứa → toast lỗi chi tiết từng khu vực, không gọi API.
- Sau khi lưu map thành công → tự động `PUT ticket-types/{id}` cho từng thay đổi liên kết (báo riêng nếu lỗi từng vé).

### 2.4. Đã cân nhắc nhưng cố tình làm ở mức hiện tại

- Viewer khách hàng vẫn render polygon + giá (không vẽ từng ghế) — tránh phình payload; có thể bật sau bằng chính dữ liệu `seats` đã có sẵn trong GET.
- Gán **từng ghế** cho *khác nhau* nhiều hạng vé (seat-level allocation) thuộc tầng Inventory (ADR-010), ngoài phạm vi lần này.

## 3. Kiểm chứng

| Hạng mục | Kết quả |
|---|---|
| `dotnet test Ticketing.MapDefinition.Tests` | **18/18 pass** (thêm 3 test: layout chi tiết lưu/tắt/thêm, re-save giữ id + áp thay đổi, trùng số ghế → 422) |
| Build API (single-node flags) | 0 error |
| Frontend `tsc -b` / `eslint` / `vite build` | sạch |
| Smoke API thật (port 5599, Postgres): swagger có `PUT /api/catalog/ticket-types/{id}`; GET map trả Row A `seats=10, seatCount=10, pos=(110,262)` | ✓ |
| Luồng validate | Tạo vé vượt chỗ đã chặn từ trước (CreateTicketType); giờ sửa map/xóa ghế cũng bị chặn ở editor trước khi gọi API |

## 4. Cách sử dụng (organizer)

1. `/my-events/{eventId}/map` → chọn zone seated → chỉnh hàng/số lượng như cũ; lưới ghế hiện ngay.
2. Click ghế để tắt/bật; nút "＋ Thêm ghế" rồi click canvas để đặt ghế tự do.
3. Panel **Liên kết hạng vé**: gắn/bỏ hạng vé với khu vực — dòng trạng thái báo thiếu/đủ/vượt chỗ ngay lập tức.
4. Bấm **Lưu**: hệ thống chặn nếu vượt chỗ; lưu xong tự đồng bộ `seatMapSectionId` của các hạng vé vừa đổi.

## 5. Commit

- `bcf24e0` feat(wizard): dropdown gán khu vực bước 2 (tiền đề)
- *(commit lần này)* feat(map): liên kết zone↔hạng vé trong editor + lưới ghế chi tiết
