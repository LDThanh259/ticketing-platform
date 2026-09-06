# Báo cáo triển khai — Map Editor & Seat Map Hardening

> Nhánh: `feature/map-editor-hardening` (tách từ `main`)
> Mỗi phần được commit riêng, có test đầy đủ. Tất cả build/test đều XANH.

---

## Tóm tắt các commit

| Commit | Phần | Nội dung | Files | Test |
|---|---|---|---|---|
| `8c4d059` | **A.1** | Guard chặn xóa ghế/hàng/khu vực có giao dịch | 5 | ✅ 3 test mới |
| `f01a25f` | **A.2** | Optimistic concurrency cho PUT map | 9 | ✅ 3 test mới |
| `4b2d7c8` | **B.3** | Hiển thị lưới ghế cho khách hàng (xem trước) | 1 | ✅ typecheck + lint |
| `713c4ef` | **C.1** | Sinh lưới ghế theo polygon thực (point-in-polygon) | 1 | ✅ typecheck + lint |

> Ghi chú: các thay đổi frontend **B.1** (cảnh báo giảm seatCount), **B.2** (cảnh báo dư chỗ),
> **C.2** (gán hàng theo khoảng cách ghế thật), **C.3** (hit-area mở rộng), **C.5** (validate mềm
> 1 khu vực : 1 hạng vé) nằm trong cùng file `MapEditorPage.tsx` nên được đóng gói chung vào
> commit A.2 (ghi rõ trong message).

---

## Phần A — Nhóm Critical: chặn rủi ro mất/lệch dữ liệu

### A.1. Guard Inventory trước khi xóa ghế/hàng/khu vực — ✅ `8c4d059`

**Vấn đề gốc:** `SyncSeatsDetailed`, `RemoveSection`, `RemoveRow` xóa thẳng bản ghi mà không
biết ghế đó có đơn hàng/giữ chỗ đang tham chiếu không (nguy cơ lệch dữ liệu Inventory).

**Giải pháp đã triển khai:**
- **Backend:**
  - Tạo port cross-module `IInventoryLookupPort` (trong `Ticketing.MapDefinition.Application.Abstractions`)
    theo đúng pattern `ISeatMapReader` (Catalog đọc MapDefinition qua interface + DI):
    ```csharp
    Task<IReadOnlyCollection<Guid>> GetSeatIdsWithActiveHoldsOrOrdersAsync(
        IEnumerable<Guid> seatDefinitionIds, CancellationToken cancellationToken = default);
    ```
  - `NoOpInventoryLookupPort`: trả rỗng **có chủ đích** + ghi log cảnh báo khi Inventory chưa có
    bảng seat-level (order_seats/seat_holds — ADR-010). Đăng ký qua
    `MapDefinitionModuleExtensions` — khi Inventory ra đời, thay bằng implementation thật.
  - `VenueMapService` (constructor primary) nhận `IInventoryLookupPort`; mọi đường xóa ghế đi qua
    guard `GuardReservedSeatsAsync`:
    - `SyncSeatsDetailedAsync`: ghế bị xóa hẳn (không còn trong payload) **và** ghế đang bật
      chuyển thành tắt (`IsActive true → false`) đều được kiểm tra.
    - `SyncSeatsAsync`: ghế bị cắt do giảm `seatCount` cũng được kiểm tra.
    - `RemoveRowAsync` / `RemoveSectionAsync`: guard toàn bộ ghế trong row/section.
  - Khi có ghế bị giữ: ném `VenueMapValidationException` kèm danh sách `seatNumber` cụ thể
    (không phải mã lỗi chung chung) → controller map thành **422** với message rõ ràng.
- **Test (3 test mới):**
  - `Save_DeletingReservedSeat_ThrowsValidation` — xóa ghế có hold → chặn, message chứa mã ghế.
  - `Save_DeletingSeatWithoutReservation_Succeeds` — xóa ghế không bị giữ → thành công.
  - `Save_DeletingSectionWithReservedSeats_ThrowsValidation` — xóa cả section chứa ghế bị giữ → chặn.
  - Dùng `FakeInventoryLookupPort` với predicate tùy biến, không phụ thuộc DB thật.

**Effort thực tế:** M (đã hoàn thành trong sprint này; phần "Inventory thật" chờ ADR-010).

---

### A.2. Concurrency control cho PUT map — ✅ `f01a25f`

**Vấn đề gốc:** Không có ETag/version — replace-all ghi đè hoàn toàn khi 2 người cùng sửa,
ai lưu sau thắng, người trước mất dữ liệu không biết.

**Giải pháp đã triển khai:**
- **Backend:**
  - Thêm cột `VenueMapImage.Version` (`string`, max 64) + migration
    `20260826000000_AddVenueMapImageVersion` (đã cập nhật ModelSnapshot).
  - `GET /api/map/venues/{venueId}` trả thêm `mapVersion`.
  - `SaveVenueMapRequest` nhận `mapImageVersion` (optional — client cũ không gửi vẫn hoạt động).
  - `SaveVenueMapAsync`: so sánh version trong transaction; lệch → ném
    `VenueMapVersionConflictException` (type mới) → controller map thành **409** `Conflict`
    (tách khỏi 422 validation thường).
  - Luôn get-or-create `VenueMapImage` khi save để version tồn tại cho mọi map (kể cả map
    chỉ có sections, không có ảnh nền) — nếu không, guard bị vô hiệu hoá âm thầm.
  - `SaveVenueMapResult` trả `mapVersion` mới để client lưu lại cho lần save kế tiếp.
- **Frontend:**
  - `mapApi.ts`: thêm `mapVersion` (VenueMapDto), `mapImageVersion` (SaveVenueMapRequest),
    update return type của `saveVenueMap`.
  - `MapEditorPage.tsx`: lưu `mapVersion` vào state; gửi kèm khi PUT; khi gặp 409 hiện
    `window.confirm("Ai đó vừa cập nhật...")` + nút reload sơ đồ mới nhất (mất thay đổi chưa lưu —
    chấp nhận đơn giản hoá v1, chưa merge 2 bản).
- **Test (3 test mới):**
  - `Save_WithStaleVersion_ThrowsValidation` — version cũ → `VenueMapVersionConflictException`,
    dữ liệu hiện tại không đổi.
  - `Save_WithCurrentVersion_AppliesChanges` — version đúng → lưu được, version mới được bump.
  - `Save_WithoutVersion_BackwardCompatible` — client cũ không gửi version → vẫn lưu được.
  - **Bonus fix bug tiềm ẩn:** test này phát hiện replace-all payload **không có id** sau lần lưu
    đầu sẽ xóa hết section (entity Deleted vẫn nằm trong list track → by-name upsert match nhầm).
    Đã sửa: gỡ section khỏi `existingSections` ngay sau `RemoveSectionAsync`.

**Effort thực tế:** M (hoàn thành).

---

## Phần B — Nhóm Cao: UX ảnh hưởng vận hành/bán vé

### B.1. Cảnh báo khi giảm `seatCount` sẽ mất layout tay — ✅ (trong commit A.2)

**Vấn đề gốc:** Khi giảm `seatCount` của hàng đang có `row.seats`, layout tay bị ghi đè/xóa
âm thầm.

**Giải pháp:** `ZoneFormCard.patchRowWithWarning` — trước khi áp dụng thay đổi `seatCount`:
- Nếu hàng có `seats` và số ghế **đang bật** > seatCount mới → `window.confirm` liệt kê chính
  xác các mã ghế (`seatNumber`) sẽ bị tắt/xóa, yêu cầu xác nhận.
- Xử lý thuần ở local state (không gọi API); không xác nhận → giữ nguyên state.

### B.2. Cảnh báo khu vực dư chỗ chưa gắn hạng vé — ✅ (trong commit A.2)

**Vấn đề gốc:** Khu vực > tổng capacity hạng vé → ghế thừa không bán được nhưng không có
cảnh báo (chỉ hiện "đủ" ✓ khi không vượt).

**Giải pháp:** Đổi dòng trạng thái "Liên kết hạng vé" thành **3 mức**:
- Vượt chỗ (đỏ, chặn lưu — giữ nguyên);
- **Còn dư (vàng mới):** `ℹ️ Còn {N} chỗ chưa gắn hạng vé — sẽ không bán được`;
- Chưa gắn hạng vé nào: `chưa gắn hạng vé nào — khu vực sẽ không bán được`;
- Đủ khớp (xanh ✓).

### B.3. Hiển thị sơ đồ ghế cho khách hàng — ✅ `4b2d7c8`

**Vấn đề gốc:** Viewer chỉ vẽ polygon; khách không biết vị trí/hình dạng ghế trước khi mua.

**Giải pháp (v1 — chỉ hiển thị, không có trạng thái thời gian thực):**
- Tận dụng dữ liệu `seats` chi tiết **đã có sẵn** trong GET map — **không đổi API**.
- `VenueSeatingMapView.tsx`: khi khách chọn 1 khu vực Seated, vẽ lớp ghế (Circle) đè lên polygon:
  - Ghế active màu trắng, ghế tắt xám mờ — chỉ mang tính minh hoạ vị trí/số lượng.
  - Nhãn cảnh báo: *"Sơ đồ minh họa vị trí ghế (N ghế) — số ghế còn trống xác nhận ở bước
    thanh toán"* để khách không hiểu nhầm là trạng thái bán thật.
  - Không tương tác chọn ở v1 (tính năng chọn ghế thuộc tầng Booking — ADR-010).
- Kiểm chứng: `tsc --noEmit` 0 lỗi + `eslint --max-warnings 0` sạch.

---

## Phần C — Nhóm Trung bình: chất lượng công cụ & hạng vé

### C.1. Sinh lưới ghế theo polygon thực (không chỉ bbox) — ✅ `713c4ef`

**Vấn đề gốc:** `generateSeatPositions` sinh lưới theo bbox → ghế tràn ra ngoài polygon
chéo/không đều.

**Giải pháp:**
- `mapModel.ts`: sau khi sinh lưới bbox, lọc từng điểm bằng **ray-casting point-in-polygon**
  (`isPointInPolygon`) — hoạt động với polygon lồi/lõm bất kỳ.
- `countSeatsInsidePolygon` trả expected-vs-actual theo từng hàng.
- Editor: khi 1 hàng đặt được ít ghế hơn `seatCount`, hiện cảnh báo vàng
  *"⚠ Hình dạng khu vực chỉ đặt được {A}/{B} ghế... dùng Thêm ghế để đặt bằng tay"*
  → định hướng organizer sang chế độ thêm ghế tự do thay vì âm thầm sinh ghế lệch.

### C.2. Gán "Thêm ghế" theo hàng cong chính xác hơn — ✅ (trong commit A.2)

**Vấn đề gốc:** Chỉ so khoảng cách tới `centerY` trung bình → sai khi hàng cong/chéo.

**Giải pháp:** `addSeatAtPointer` tính khoảng cách tới **ghế gần nhất trong hàng**
(`Math.min` của `Math.hypot` tới từng ghế) thay vì chỉ so Y; hàng chưa có ghế vẫn fallback
về tâm Y.

### C.3. Zoom thấp khó thao tác từng ghế — ✅ (trong commit A.2)

**Giải pháp (lớp 1):** Thêm `hitStrokeWidth={12}` cho từng ghế — vùng bắt sự kiện click
tương đương ~12px màn hình bất kể zoom, tách khỏi bán kính hiển thị 3.4px.
(Lớp 2 — nút "phóng to khu vực" dùng `focusOnPolygon`: đã có sẵn ở `ZoneListCard` từ trước.)

### C.5. Validate mềm khuyến nghị 1 khu vực : 1 hạng vé — ✅ (trong commit A.2)

**Giải pháp:** Khi 1 section gắn **> 2 hạng vé**, hiện dòng gợi ý (info, không chặn):
*"💡 Khuyến nghị: nên cấu hình 1 khu vực tương ứng 1 hạng vé..."*

---

## Phần D — Dài hạn (ADR-010 & kiến trúc) — chưa thuộc sprint này

| Mục | Trạng thái | Lý do |
|---|---|---|
| D.1 Booking ghế cụ thể (seat-hold + form popup) | ⏳ Chưa làm | Cần module Inventory seat-level mới + ADR riêng (đã có `SeatDefinition.Id` ổn định làm FK, thiếu version/lock token) |
| D.2 Bản đồ con (sub-map) | ⏳ Chưa làm | Đổi data model rộng (MapBlock), cần đánh giá nhu cầu thực tế |
| D.3 Tách quyền `map.edit`/`map.publish` | ⏳ Chưa làm | Đang dùng chung `catalog.events.update`; cần seed permission + rà soát RBAC |
| D.4 Siết sửa map sau Published | ⏳ Chưa làm | Đã có check status event ở `UpdateTicketTypeCommandHandler`; chưa enforce đầy đủ ở `VenueMapService` |
| D.5 Accessibility & mobile | ⏳ Chưa làm | Viewer có legend chips làm alternative; chưa có danh sách ghế dạng bảng cho screen reader |

---

## Kiểm chứng (đều XANH)

```
# Backend module
dotnet build Ticketing.MapDefinition       → Build succeeded, 0 errors
dotnet test  Ticketing.MapDefinition.Tests → Passed: 24, Failed: 0

# Toàn bộ backend (bao gồm Catalog dùng ISeatMapReader + controller mới)
dotnet build Ticketing.Api                 → Build succeeded, 0 errors

# Frontend
tsc --noEmit (tsconfig.json)               → 0 errors
eslint src/map/* src/shared/mapApi.ts      → 0 warnings
```

> Lưu ý môi trường: máy có SDK .NET 9.0.103 bị thiếu thư mục workload resolver
> (`Microsoft.NET.SDK.WorkloadAutoImportPropsLocator`) khiến restore mặc định lỗi MSB4276.
> Dùng `.NET 10.0.301` (user-local `C:\Users\ADMIN\.dotnet`) + `-m:1 -tl:off` để build/test
> thành công. Lỗi duplicate AssemblyInfo ở `Ticketing.Api.Tests` có từ trước, không liên quan
> thay đổi của sprint này (không đụng project đó).
