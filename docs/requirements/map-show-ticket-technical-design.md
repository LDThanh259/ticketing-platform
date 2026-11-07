# Thiết kế kỹ thuật và hợp đồng API: Sơ đồ, Suất diễn và Hạng vé (Đợt 1)

- **Tài liệu:** `docs/requirements/map-show-ticket-technical-design.md`
- **Nhiệm vụ:** A1 (Khảo sát, chốt thiết kế và hợp đồng) theo `docs/requirements/map-show-ticket-agent-tasks.md`
- **Nguồn nghiệp vụ gốc:** `docs/requirements/map-show-ticket-business-ux-source-2026-11-07.txt`
- **Quy tắc tuân thủ:** `AGENTS.md` (CodeGraph, Ponytail tối giản, ranh giới module, không can thiệp code/migration ở pha A1)
- **Ngày lập:** 2026-11-07

---

## 1. Tóm tắt hiện trạng và phát hiện đối chiếu mã nguồn

Dưới đây là kết quả đối chiếu giữa báo cáo nghiệp vụ và mã nguồn thực tế tại repository:

| Thành phần | Hiện trạng trong code | Đánh giá & Rủi ro phát hiện |
|---|---|---|
| **Lưu bản nháp** | Chỉ lưu phía trình duyệt (`sessionStorage`/`localStorage` với prefix `ticketing.map-editor.draft:v2` trong `MapEditorPage.tsx:96-107`). Chưa có bảng lưu nháp phía server. | Mất bản nháp khi đổi trình duyệt/thiết bị; không kiểm tra schema version tập trung; không thể hỗ trợ cộng tác tuần tự an toàn. |
| **Transaction giữa Catalog và MapDefinition** | Cả hai module đều dùng chung cấu hình chuỗi kết nối `configuration.GetConnectionString("Postgres")` (`CatalogModuleExtensions.cs:41`, `MapDefinitionModuleExtensions.cs:27`). Đã có hạ tầng `ICrossModuleUnitOfWork` (`CrossModuleUnitOfWork.cs`) cho phép mở 1 connection + 1 transaction dùng chung và enlist nhiều `DbContext`. | Có thể thực hiện transaction thực thụ ở mức DB PostgreSQL. Tuy nhiên cần phương án dự phòng (snapshot mồ côi lành tính) khi chạy môi trường InMemory hoặc microservice tách DB trong tương lai. |
| **Ràng buộc duy nhất liên kết vé - khu** | Migration `20260925014046_AddUniqueTicketSectionLink.cs` tạo unique index `IX_ticket_types_ShowId_SeatMapSectionId` với filter `"SeatMapSectionId" IS NOT NULL`. Tuy nhiên, trong `CatalogDbContext.cs:137-138` và `CatalogDbContextModelSnapshot.cs:334-335`, index này bị khai báo thiếu `.IsUnique()`. | Nếu DB sinh lại từ DbContext ModelSnapshot, index sẽ mất tính unique. Ngoài ra filter cũ chưa loại trừ vé đã đóng (`Status != 'Closed'`), gây chặn vô lý nếu muốn tái sử dụng khu sau khi hủy/đóng vé. |
| **Ràng buộc snapshot với revision live của địa điểm** | `ReviewEventCommand.cs:146-150` và `VenueMapService.cs:813-828` so sánh `map.Version != liveRevision`. | Địa điểm sửa sơ đồ mẫu sẽ lập tức làm vô hiệu hóa các sự kiện nháp/chờ duyệt đã gắn snapshot trước đó, vi phạm tính độc lập của sự kiện. |
| **Cơ chế lưu liên kết trong Map Editor** | `MapEditorPage.tsx:1865-1950` thực hiện chuỗi lệnh tuần tự phía client: lưu map venue → tạo version → gọi gán từng suất → gọi `PUT /api/catalog/ticket-types/{id}` cho từng vé. | Dễ rơi vào trạng thái lưu dở dang (partial save), phụ thuộc thứ tự SQL, không hoán đổi khu giữa hai vé được nếu không unassign trước. |
| **Sức chứa GA và Ghế cố định** | `EventPublishedConsumer.cs:147-164` kiểm tra `tt.Capacity > layout.GaCapacity.Value` lấy từ snapshot map. Trong khi đó, `chk_section_type_capacity` trong `MapDefinitionDbContext.cs:24-26` bắt buộc GA section phải có `GaCapacity`. | GA đang bị ép nhập capacity ở 2 nơi (map section và ticket type); ghế cố định chưa có cơ chế server tự suy ra sức chứa từ số ghế hoạt động. |

> [!NOTE]
> **Phân định phạm vi kiểm chứng:**
> - **Đã xác minh từ mã nguồn (Repo code):** Entity, DbContext, Migration, Controller, Service, Handler và Frontend React component.
> - **Chưa kiểm chứng trên DB chạy thật:** Số lượng dòng vi phạm duplicate `(ShowId, SeatMapSectionId)` trên DB production, dữ liệu vé legacy đang bán có vi phạm sức chứa hay không. Cần script preflight ở A2 trước khi áp dụng migration.

---

## 2. Mười (10) Quyết định thiết kế đã chốt

### Quyết định 1: Dạng bản nháp theo sự kiện, quản lý theo suất và quy tắc đổi suất
1. **Phạm vi lưu nháp:** Bản nháp thuộc phạm vi sự kiện (`EventId`), được lưu tại bảng `event_drafts` (do Catalog sở hữu).
2. **Cấu trúc dữ liệu trong Draft:**
   - Quản lý trạng thái sơ đồ và liên kết theo từng suất diễn (`shows`).
   - Mỗi suất có snapshot sơ đồ đang chỉnh, danh sách liên kết vé–khu chưa cam kết (`stagedLinks`), và cờ đánh dấu sơ đồ suất đó kế thừa từ venue hay đã tách riêng (`isCustomized`).
3. **Nguồn khởi tạo (Initialization):**
   - Khi mở Map Editor cho Event:
     - Nếu có `event_drafts`: tải và hydrate bản nháp lên canvas.
     - Nếu chưa có: tải suất đầu tiên, kiểm tra `Show.MapVersionId`. Nếu đã có `MapVersionId`, tải snapshot của suất đó. Nếu chưa có, tải sơ đồ mẫu của Venue (`GET /api/map/venues/{venueId}`). Nếu Venue chưa có sơ đồ, hiển thị canvas trống.
4. **Quy tắc đổi suất trong Editor:**
   - Nếu suất hiện tại có thay đổi chưa lưu (canvas dirty hoặc liên kết dirty):
     - Hiển thị dialog gồm 3 lựa chọn: (1) *Lưu nháp rồi chuyển*, (2) *Hủy thay đổi chưa lưu và chuyển*, (3) *Ở lại tiếp tục chỉnh*.
   - Chuyển suất nạp đúng cấu trúc map và danh sách hạng vé của suất đích. Sửa map ở suất này không tự động lan sang suất khác.

### Quyết định 2: Nguồn dữ liệu chính thức vs. Thay đổi chờ trong DraftJson; Giới hạn & Schema
1. **Nguồn dữ liệu chính thức (Single Source of Truth):**
   - Thông tin sự kiện: bảng `events`.
   - Lịch diễn: bảng `shows` (`StartAt`, `EndAt`, `Status`, `MapVersionId`, `ConfigRevision`).
   - Hạng vé: bảng `ticket_types` (`Price`, `Capacity`, `SaleStartAt`, `SaleEndAt`, `Status`, `SeatMapSectionId`, `SalesMode`).
   - Phân bổ ghế: bảng `ticket_type_seat_allocations`.
2. **Dữ liệu chờ trong `DraftJson`:**
   - Chỉ lưu trạng thái đang thao tác dở: tọa độ các điểm polygon khu vực, danh sách ghế bật/tắt trên canvas chưa commit, liên kết tạm giữa vé và khu, hình ảnh nền và góc xoay.
   - Khi commit cấu hình suất ("Lưu cấu hình suất"), dữ liệu chính thức được ghi vào các bảng lõi và phần công việc tương ứng trong draft được đánh dấu hoàn tất.
3. **Kích thước, Revision và Schema Version:**
   - `SchemaVersion`: Khởi đầu là `1`. Bắt buộc kiểm tra khi deserialize; từ chối draft nếu schema version không tương thích.
   - `Revision`: Số nguyên tăng đơn điệu (monotonic integer) phục vụ optimistic concurrency.
   - `Giới hạn kích thước`: `DraftJson` tối đa 5 MB (UTF-8). Nếu vượt quá sẽ bị chặn với mã lỗi `DRAFT_SIZE_EXCEEDED` (HTTP 422).

### Quyết định 3: Snapshot riêng sự kiện, quyền đọc và hủy phụ thuộc revision live địa điểm
1. **Tách rời Venue Template và Event Snapshot:**
   - Bổ sung cột nullable `SourceEventId` (UUID) vào entity `MapVersion` (`map_versions`).
   - Khi lưu cấu hình suất có thay đổi map, hệ thống sinh một `MapVersion` mới ghi nhận `SourceEventId = eventId`.
2. **Quyền đọc snapshot (`MapVersion`):**
   - **Organizer/Admin cùng Organization:** Có quyền đọc mọi `MapVersion` thuộc Venue hoặc Event của mình (`RequirePermission("catalog.events.update")` hoặc read own).
   - **Public Buyer (người mua vé):** Chỉ được đọc `MapVersion` thông qua endpoint theo suất: `GET /api/catalog/shows/{showId}/map`. Backend kiểm tra Event phải ở trạng thái `Published`/`Completed` và Show đang mở bán. Không lộ endpoint đọc tự do snapshot qua UUID nếu chưa xuất bản.
3. **Bỏ hoàn toàn kiểm tra revision live của Venue:**
   - Trong `ReviewEventCommand.cs` và `SubmitEventCommand.cs`: Xóa bỏ điều kiện `map.Version != liveRevision`.
   - Sự kiện chỉ cần snapshot hợp lệ, toàn vẹn cấu trúc và khớp với các hạng vé đã cấu hình. Việc venue template thay đổi sau thời điểm tạo sự kiện không làm ảnh hưởng sự kiện đã gán snapshot.

### Quyết định 4: Cơ chế Transaction giữa Catalog và MapDefinition
1. **Phương án chính (Primary - Atomic via `ICrossModuleUnitOfWork`):**
   - Do cả `CatalogDbContext` và `MapDefinitionDbContext` cùng chia sẻ một PostgreSQL database và kết nối chuỗi `Postgres`, backend sử dụng `ICrossModuleUnitOfWork` để:
     1. Mở 1 `NpgsqlConnection` và 1 `NpgsqlTransaction`.
     2. `uow.Enlist(mapDefinitionDb)` và `uow.Enlist(catalogDb)`.
     3. Lưu `MapVersion` bất biến trong `MapDefinition`.
     4. Cập nhật `Show.MapVersionId`, `Show.ConfigRevision`, `TicketType` và `TicketTypeSeatAllocation` trong `Catalog`.
     5. `await uow.CommitAsync()`.
2. **Phương án dự phòng (Decoupled Two-Phase với Orphan Snapshot lành tính):**
   - Áp dụng khi môi trường test InMemory không hỗ trợ transaction dùng chung, hoặc khi có sự phân tách service vật lý:
     - **Bước 1:** `MapDefinition` tạo `MapVersion` với idempotency key `resourceId = Guid.NewGuid()` (hoặc hash cấu hình). Snapshot này hoàn toàn bất biến.
     - **Bước 2:** `Catalog` cập nhật `Show` và `TicketType` trong transaction riêng của `CatalogDbContext`.
     - **Tính an toàn:** Nếu Bước 2 thất bại (rollback), snapshot tạo ở Bước 1 là "snapshot mồ côi" (unreferenced). Vì snapshot bất biến và không có bất kỳ suất nào trỏ tới, nó hoàn toàn vô hại, không làm biến đổi trạng thái nghiệp vụ và không lộ ra ngoài cho người mua. Thao tác retry sẽ dùng lại snapshot này hoặc tạo bản mới.

### Quyết định 5: Chế độ bán vé (SalesMode) và Quản lý Số lượng dự kiến vs. Số chính thức
1. **Bổ sung thuộc tính `SalesMode` vào `TicketType`:**
   ```csharp
   public enum TicketSalesMode
   {
       Unconfigured = 0,     // Tạo từ wizard sự kiện, chưa gắn khu vực, chưa đủ điều kiện xuất bản
       GeneralAdmission = 1, // GA chung, bán tự do không gắn vào khu sơ đồ (SeatMapSectionId = null)
       Mapped = 2            // Gắn chặt 1-1 vào 1 khu vực trên sơ đồ (SeatMapSectionId != null)
   }
   ```
2. **Đồng bộ số lượng:**
   - **Khu GA (`Mapped` vào khu GA):** Số lượng bán = `TicketType.Capacity`. Backend đồng bộ sức chứa của khu vực theo vé. Map Editor không có ô nhập capacity riêng cho GA section.
   - **Khu Ghế cố định (`Mapped` vào khu Seated):** Số lượng bán = Tổng số ghế hoạt động (`IsActive == true`) của khu vực đó trên sơ đồ. Khi lưu cấu hình, backend tự động tính đếm và ghi đè `TicketType.Capacity = count(activeSeats)` đồng thời thay thế danh sách `ticket_type_seat_allocations`.
3. **Số dự kiến vs. Số chính thức:**
   - Bổ sung cột `PlannedCapacity` (int nullable) trên `ticket_types` để lưu con số ước lượng ban đầu do organizer nhập tại wizard.
   - Trong Map Editor: Giao diện hiển thị cả 2 số. Nếu `PlannedCapacity != Capacity`, hiển thị cảnh báo thông tin: *"Số lượng vé thực tế ({Capacity}) được chốt theo số ghế hoạt động của khu vực trên sơ đồ."*

### Quyết định 6: Unique index cho liên kết có hiệu lực và Xử lý dữ liệu legacy
1. **Thiết kế Unique Index có điều kiện:**
   - Trạng thái được tính là có hiệu lực: `SeatMapSectionId IS NOT NULL` VÀ `Status != 'Closed'`.
   - Cú pháp migration trên PostgreSQL:
     ```sql
     CREATE UNIQUE INDEX "IX_ticket_types_ShowId_SeatMapSectionId_Active"
     ON "ticket_types" ("ShowId", "SeatMapSectionId")
     WHERE "SeatMapSectionId" IS NOT NULL AND "Status" <> 'Closed';
     ```
   - Trong `CatalogDbContext.cs`: Khai báo tường minh `.IsUnique()` kèm filter trên.
2. **Xử lý đóng vé (`Status = Closed`):**
   - Khi organizer đóng vé sớm, vé chuyển sang `Closed`. Filter loại trừ `Closed` cho phép khu vực đó có thể được giải phóng nếu cần cấu hình lại trong các kịch bản tương lai (tuy nhiên với sự kiện đã xuất bản, việc đổi khu vẫn bị chặn bởi nghiệp vụ).
3. **Kế hoạch xử lý dữ liệu vi phạm cũ (Legacy Preflight):**
   - Migration **không được phép** tự động xóa hoặc merge dữ liệu đang chạy.
   - Trước khi tạo index, script migration chạy block kiểm tra:
     - Nếu phát hiện trùng lặp trên các sự kiện `Draft`: script cảnh báo hoặc unbind vé nháp về `Unconfigured`.
     - Nếu phát hiện trùng lặp trên sự kiện `Published`/`Completed`: Migration ghi log chi tiết, không chạy lệnh siết index toàn cục hoặc chỉ áp dụng index cho các sự kiện mới (`CreatedAt >= '2026-11-07'`).

### Quyết định 7: Nguồn giới hạn an toàn vật lý của địa điểm
1. **Không coi `GaCapacity` cũ là sức chứa cố định của suất:**
   - Trong mô hình mới, `GaCapacity` khai báo tại sơ đồ mẫu của Venue (`map_sections`) được định nghĩa là **Sức chứa an toàn vật lý tối đa (Venue Safety Limit)** của khu vực.
2. **Quy tắc kiểm tra giới hạn:**
   - Khi lưu cấu hình suất hoặc khi Submit/Publish sự kiện:
     - Nếu khu vực trên venue template có quy định `GaCapacity > 0`:
       - Kiểm tra: `TicketType.Capacity <= VenueSection.GaCapacity`.
       - Nếu vi phạm: Chặn và trả về lỗi `PHYSICAL_SAFETY_LIMIT_EXCEEDED` ("Số lượng vé GA ({Capacity}) vượt quá giới hạn an toàn vật lý của khu vực tại địa điểm ({GaCapacity})").
     - Nếu venue template không quy định `GaCapacity` (khu ngoài trời, bãi cỏ không giới hạn): Chấp nhận số lượng theo `TicketType.Capacity`.

### Quyết định 8: Ma trận trạng thái, quyền hạn và Điều kiện xóa suất/vé
1. **Ma trận trạng thái và thao tác:**

| Thực thể | Trạng thái | Tạo mới | Sửa thông tin/thời gian | Đổi liên kết Map | Đóng / Hủy | Xóa vĩnh viễn |
|---|---|---|---|---|---|---|
| **Event** | `Draft` | Cho phép | Cho phép | Cho phép | Cho phép Hủy | Cho phép |
| | `PendingReview` | Chặn | Chặn | Chặn | Cho phép Hủy | Chặn |
| | `Published` | Chặn | Chỉ sửa mô tả/SEO | Chặn | Cho phép Hủy | Chặn |
| | `Completed` / `Cancelled` | Chặn | Chặn | Chặn | Chặn | Chặn |
| **Show** | `Scheduled` (Event Draft) | Cho phép | Cho phép | Cho phép | Cho phép | Cho phép (nếu chưa có vé bán) |
| | `Scheduled` (Event Published) | Chặn | Chặn đổi giờ | Chặn | Cho phép Hủy | Chặn |
| | `Ongoing` / `Completed` / `Cancelled` | Chặn | Chặn | Chặn | Chặn | Chặn |
| **TicketType** | `Scheduled` (Event Draft) | Cho phép | Cho phép sửa giá/số lượng/chế độ | Cho phép | Cho phép | Cho phép (nếu chưa có order/hold) |
| | `OnSale` / `SoldOut` (Published) | Chặn | Chỉ sửa tên/mô tả/giờ bán | Chặn | Cho phép Đóng | Chặn |
| | `Closed` | Chặn | Chặn | Chặn | Chặn | Chặn |

2. **Kiểm tra downstream trước khi xóa:**
   - **Xóa Show:** Trước khi xóa trong `Draft`, backend kiểm tra bảng `orders`, `inventory_units`, `inventory_buckets`. Nếu đã có bản ghi phát sinh (do test hoặc hold), từ chối xóa, yêu cầu hủy.
   - **Xóa TicketType:** Kiểm tra không có đơn hàng đang chờ hoặc giữ chỗ active trong Booking module.

### Quyết định 9: Hợp đồng API hợp nhất cho Map Editor
Loại bỏ hoàn toàn cơ chế gọi API rời rạc phía client. Backend cung cấp các contract chuyên biệt:
1. `GET /api/catalog/events/{eventId}/editor`: Tải toàn bộ ngữ cảnh (Event, Venue Map, danh sách Show, TicketTypes theo Show, Bản nháp server `event_drafts`).
2. `PUT /api/catalog/events/{eventId}/editor/draft`: Lưu bản nháp đang chỉnh dở lên server.
3. `POST /api/catalog/shows/{showId}/configuration`: **Lưu cấu hình suất nhất quán (Atomic Save)**. Nhận toàn bộ liên kết vé-khu và snapshot map, kiểm tra tính hợp lệ 1-1 và ghi nhất quán.
4. CRUD Show: `POST /api/catalog/events/{eventId}/shows`, `PUT /api/catalog/shows/{showId}`, `DELETE /api/catalog/shows/{showId}`.
5. CRUD TicketType: `POST /api/catalog/shows/{showId}/ticket-types`, `PUT /api/catalog/ticket-types/{id}`, `DELETE /api/catalog/ticket-types/{id}`.
6. `GET /api/catalog/shows/{showId}/preview`: Xem trước cấu hình suất, kiểm tra sẵn sàng mở bán.

### Quyết định 10: Xử lý Retry mất mạng và Phát hiện xung đột đồng thời (Concurrency)
1. **Idempotency Key & Retry an toàn:**
   - Request `POST /api/catalog/shows/{showId}/configuration` yêu cầu header `X-Idempotency-Key` (UUID).
   - Nếu client gửi request, server commit thành công nhưng client rớt mạng không nhận được response:
     - Client retry với cùng `X-Idempotency-Key`.
     - Server kiểm tra: nếu key đã được thực thi thành công và trạng thái hiện tại của Show trùng khớp với mutation của request, server trả về kết quả thành công trước đó (HTTP 200 OK) thay vì báo lỗi xung đột hoặc ghi đúp.
2. **Phát hiện xung đột (Optimistic Concurrency Control):**
   - Entity `Show` có thuộc tính `ConfigRevision` (số nguyên tăng dần).
   - Entity `event_drafts` có thuộc tính `Revision`.
   - Khi lưu cấu hình hoặc lưu nháp, client phải gửi kèm `expectedShowRevision` (hoặc `expectedDraftRevision`).
   - Nếu revision trong DB > expected revision: Server từ chối ghi và trả về `HTTP 409 Conflict` kèm mã lỗi `SHOW_CONFIG_CONFLICT`. Payload trả về chứa revision mới nhất và người vừa cập nhật để client thông báo cho người dùng giữ lại bản sửa canvas.

---

## 3. Đặc tả Hợp đồng API chi tiết (API Contracts & Error Codes)

### 3.1. Tải dữ liệu Map Editor (`GET /api/catalog/events/{eventId}/editor`)
- **Mục đích:** Tải toàn bộ thông tin cần thiết để khởi chạy editor mà không cần gọi nhiều request rời rạc.
- **Quyền yêu cầu:** `catalog.events.update`
- **Request Headers:**
  - `Authorization: Bearer <token>`
  - `X-Organization-Id: <guid>`
- **Response 200 OK:**
```json
{
  "success": true,
  "data": {
    "eventId": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
    "eventTitle": "Đêm nhạc Trịnh Công Sơn",
    "eventStatus": "Draft",
    "venueId": "7ca85f64-5717-4562-b3fc-2c963f66afa1",
    "venueName": "Nhà hát Hòa Bình",
    "venueTemplateMap": {
      "version": 3,
      "mapImageUrl": "/media/venues/bg-hoabinh.png",
      "mapImageRotation": 0,
      "sections": [
        {
          "id": "11111111-1111-1111-1111-111111111111",
          "name": "Khu VIP Khán phòng",
          "type": "Seated",
          "points": [0, 0, 100, 0, 100, 100, 0, 100],
          "color": "#eab308",
          "rows": [
            {
              "id": "22222222-2222-2222-2222-222222222222",
              "rowLabel": "A",
              "displayOrder": 1,
              "seatCount": 10,
              "seats": [
                {
                  "seatDefinitionId": "33333333-3333-3333-3333-333333333331",
                  "seatNumber": "A-01",
                  "positionX": 10.5,
                  "positionY": 20.0,
                  "isActive": true
                }
              ]
            }
          ]
        },
        {
          "id": "44444444-4444-4444-4444-444444444444",
          "name": "Khu Đứng GA",
          "type": "Ga",
          "points": [120, 0, 220, 0, 220, 100, 120, 100],
          "color": "#3b82f6",
          "gaCapacity": 500
        }
      ]
    },
    "shows": [
      {
        "showId": "9fa85f64-5717-4562-b3fc-2c963f66afa9",
        "startAt": "2026-11-20T19:00:00Z",
        "endAt": "2026-11-20T22:00:00Z",
        "status": "Scheduled",
        "mapVersionId": "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
        "configRevision": 2,
        "ticketTypes": [
          {
            "id": "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb",
            "name": "Vé VIP 1",
            "price": 1500000.0,
            "currency": "VND",
            "capacity": 10,
            "plannedCapacity": 12,
            "salesMode": "Mapped",
            "seatMapSectionId": "11111111-1111-1111-1111-111111111111",
            "status": "Scheduled",
            "revision": 3
          },
          {
            "id": "cccccccc-cccc-cccc-cccc-cccccccccccc",
            "name": "Vé Phổ Thông GA",
            "price": 500000.0,
            "currency": "VND",
            "capacity": 200,
            "plannedCapacity": 200,
            "salesMode": "Mapped",
            "seatMapSectionId": "44444444-4444-4444-4444-444444444444",
            "status": "Scheduled",
            "revision": 1
          }
        ]
      }
    ],
    "serverDraft": {
      "revision": 5,
      "updatedAt": "2026-11-07T10:30:00Z",
      "updatedBy": "8fa85f64-5717-4562-b3fc-2c963f66afa8",
      "draftJson": "{\"selectedShowId\":\"9fa85f64-5717-4562-b3fc-2c963f66afa9\",\"shows\":{...}}"
    }
  }
}
```

### 3.2. Lưu bản nháp sự kiện (`PUT /api/catalog/events/{eventId}/editor/draft`)
- **Mục đích:** Lưu công việc đang làm dở lên server (autosave hoặc nút Lưu nháp).
- **Request Body:**
```json
{
  "expectedRevision": 5,
  "schemaVersion": 1,
  "draftJson": "{\"selectedShowId\":\"9fa85f64-5717-4562-b3fc-2c963f66afa9\",\"shows\":{\"9fa85f64-5717-4562-b3fc-2c963f66afa9\":{\"canvasState\":{...},\"stagedLinks\":[...]}}}"
}
```
- **Response 200 OK:**
```json
{
  "success": true,
  "data": {
    "revision": 6,
    "updatedAt": "2026-11-07T10:35:00Z"
  },
  "message": "Đã lưu bản nháp lên máy chủ."
}
```
- **Mã lỗi đặc thù:**
  - `409 Conflict`: `DRAFT_CONCURRENT_MODIFICATION` (Bản nháp đã bị cập nhật bởi người khác).
  - `422 Unprocessable Entity`: `DRAFT_SIZE_EXCEEDED` (Kích thước draftJson vượt quá 5 MB).
  - `422 Unprocessable Entity`: `INVALID_SCHEMA_VERSION` (Schema version không hợp lệ).

### 3.3. Lưu cấu hình suất diễn (`POST /api/catalog/shows/{showId}/configuration`)
- **Mục đích:** Ghi nhận cấu hình hoàn chỉnh của suất trong một giao dịch nhất quán.
- **Request Headers:**
  - `If-Match: "2"` (hoặc truyền trong body `expectedShowRevision`)
  - `X-Idempotency-Key: <guid>`
- **Request Body:**
```json
{
  "expectedShowRevision": 2,
  "idempotencyKey": "e0a77be6-1107-4e0c-99c0-99c011072026",
  "mapSnapshot": {
    "mapImageUrl": "/media/venues/bg-hoabinh.png",
    "mapImageRotation": 0,
    "sections": [
      {
        "id": "11111111-1111-1111-1111-111111111111",
        "name": "Khu VIP Khán phòng",
        "type": "Seated",
        "points": [0, 0, 100, 0, 100, 100, 0, 100],
        "color": "#eab308",
        "rows": [
          {
            "id": "22222222-2222-2222-2222-222222222222",
            "rowLabel": "A",
            "displayOrder": 1,
            "seats": [
              {
                "seatDefinitionId": "33333333-3333-3333-3333-333333333331",
                "seatNumber": "A-01",
                "positionX": 10.5,
                "positionY": 20.0,
                "isActive": true
              },
              {
                "seatDefinitionId": "33333333-3333-3333-3333-333333333332",
                "seatNumber": "A-02",
                "positionX": 15.5,
                "positionY": 20.0,
                "isActive": false
              }
            ]
          }
        ]
      },
      {
        "id": "44444444-4444-4444-4444-444444444444",
        "name": "Khu Đứng GA",
        "type": "Ga",
        "points": [120, 0, 220, 0, 220, 100, 120, 100],
        "color": "#3b82f6"
      }
    ]
  },
  "ticketAssignments": [
    {
      "ticketTypeId": "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb",
      "salesMode": "Mapped",
      "sectionId": "11111111-1111-1111-1111-111111111111"
    },
    {
      "ticketTypeId": "cccccccc-cccc-cccc-cccc-cccccccccccc",
      "salesMode": "Mapped",
      "sectionId": "44444444-4444-4444-4444-444444444444",
      "overrideCapacity": 250
    },
    {
      "ticketTypeId": "dddddddd-dddd-dddd-dddd-dddddddddddd",
      "salesMode": "GeneralAdmission"
    }
  ]
}
```
- **Response 200 OK:**
```json
{
  "success": true,
  "data": {
    "showId": "9fa85f64-5717-4562-b3fc-2c963f66afa9",
    "mapVersionId": "ffffffff-ffff-ffff-ffff-ffffffffffff",
    "configRevision": 3,
    "updatedAt": "2026-11-07T10:40:00Z",
    "tickets": [
      {
        "ticketTypeId": "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb",
        "salesMode": "Mapped",
        "seatMapSectionId": "11111111-1111-1111-1111-111111111111",
        "capacity": 1,
        "allocatedSeatsCount": 1,
        "revision": 4
      },
      {
        "ticketTypeId": "cccccccc-cccc-cccc-cccc-cccccccccccc",
        "salesMode": "Mapped",
        "seatMapSectionId": "44444444-4444-4444-4444-444444444444",
        "capacity": 250,
        "allocatedSeatsCount": 0,
        "revision": 2
      },
      {
        "ticketTypeId": "dddddddd-dddd-dddd-dddd-dddddddddddd",
        "salesMode": "GeneralAdmission",
        "seatMapSectionId": null,
        "capacity": 100,
        "allocatedSeatsCount": 0,
        "revision": 1
      }
    ]
  },
  "message": "Đã lưu cấu hình suất diễn thành công."
}
```

### 3.4. Bảng mã lỗi API (Business Error Codes)

| Mã lỗi chuỗi (`code`) | HTTP Status | Ý nghĩa & Hành vi xử lý |
|---|---|---|
| `SHOW_CONFIG_CONFLICT` | 409 Conflict | `expectedShowRevision` không khớp revision trên DB. Giữ bản sửa canvas của người dùng, yêu cầu nạp revision mới. |
| `DUPLICATE_SECTION_ASSIGNMENT` | 422 Unprocessable | Hai hạng vé cùng trỏ vào 1 khu vực trong payload. Chỉ định rõ `sectionId` và 2 `ticketTypeId` vi phạm. |
| `TICKET_ASSIGNED_MULTIPLE_SECTIONS` | 422 Unprocessable | Một hạng vé xuất hiện nhiều lần với các khu vực khác nhau. |
| `INVALID_TICKET_SHOW_MISMATCH` | 400 Bad Request | Hạng vé trong danh sách liên kết không thuộc suất diễn đang cấu hình. |
| `SEATED_CAPACITY_MISMATCH` | 422 Unprocessable | Số lượng ghế hoạt động của khu vực ghế cố định không hợp lệ (ví dụ: 0 ghế hoạt động). |
| `PHYSICAL_SAFETY_LIMIT_EXCEEDED` | 422 Unprocessable | Số lượng vé GA vượt quá sức chứa an toàn vật lý của địa điểm mẫu (`VenueSection.GaCapacity`). |
| `SHOW_LOCKED_PUBLISHED` | 403 Forbidden | Sự kiện đã xuất bản hoặc suất diễn đã phát sinh giao dịch, khóa thay đổi cấu trúc map. |
| `DRAFT_SIZE_EXCEEDED` | 422 Unprocessable | Dữ liệu `draftJson` vượt quá giới hạn 5 MB. |
| `INVALID_SHOW_TIME_WINDOW` | 400 Bad Request | Thời gian suất diễn (`StartAt`, `EndAt`) nằm ngoài khung thời gian sự kiện (`Event.StartAt`, `Event.EndAt`). |
| `CANNOT_DELETE_ACTIVE_SHOW` | 409 Conflict | Suất diễn đã phát sinh giữ chỗ hoặc vé đã phát hành, không được phép xóa. |
| `UNCONFIGURED_TICKETS_REMAIN` | 422 Unprocessable | Bị chặn khi gửi duyệt/xuất bản do còn vé ở trạng thái `Unconfigured`. |

---

## 4. Thiết kế Thực thể, Bảng và Ràng buộc DB (Schema & Index)

### 4.1. Bảng mới: `event_drafts` (do `CatalogDbContext` quản lý)
- **Mục tiêu:** Lưu trạng thái dở dang của Map Editor trên server.
- **Cấu trúc cột:**
  - `EventId` (UUID, PK, FK `events.Id`, OnDelete Cascade).
  - `VenueId` (UUID, NOT NULL).
  - `Revision` (int, NOT NULL, Concurrency Token).
  - `SchemaVersion` (int, NOT NULL, default 1).
  - `DraftJson` (jsonb/text, NOT NULL).
  - `CreatedAt` (timestamptz, NOT NULL).
  - `UpdatedAt` (timestamptz, NOT NULL).
  - `UpdatedBy` (UUID, NOT NULL).

### 4.2. Cập nhật Entity `Show` (bảng `shows`)
- **Bổ sung cột:**
  - `ConfigRevision` (int, NOT NULL, default 1): Concurrency token cho cấu hình suất và liên kết vé.
- **Phương thức nghiệp vụ bổ sung trên `Show.cs`:**
  - `UpdateSchedule(DateTime startAt, DateTime endAt, DateTime eventStartAt, DateTime eventEndAt, DateTime? now = null)`: Cho phép cập nhật thời gian khi Event còn ở trạng thái `Draft`.
  - `IncrementConfigRevision(DateTime? now = null)`: Tăng revision khi commit cấu hình suất.

### 4.3. Cập nhật Entity `TicketType` (bảng `ticket_types`)
- **Bổ sung cột:**
  - `SalesMode` (string/int, NOT NULL, default `'Unconfigured'` / `0`).
  - `PlannedCapacity` (int, NULL): Số lượng dự kiến nhập ban đầu tại wizard.
- **Cập nhật Index:**
  - Thay thế index không unique hiện thời bằng Partial Unique Index:
    ```csharp
    modelBuilder.Entity<TicketType>(e =>
    {
        e.HasIndex(x => new { x.ShowId, x.SeatMapSectionId })
            .HasFilter("\"SeatMapSectionId\" IS NOT NULL AND \"Status\" <> 'Closed'")
            .IsUnique();
    });
    ```

### 4.4. Cập nhật Entity `MapVersion` (bảng `map_versions`)
- **Bổ sung cột:**
  - `SourceEventId` (UUID, NULL, Index): Lưu dấu vết suất/sự kiện đã sinh ra snapshot này.

---

## 5. Rà soát các Caller bị ảnh hưởng (Impacted Callers)

```mermaid
flowchart TD
    subgraph UI ["Giao diện"]
        MapEditor["MapEditorPage.tsx"]
        CreateWizard["CreateEventPage.tsx / StepSchedule.tsx"]
    end

    subgraph CatalogMod ["Catalog Module"]
        EditorCtrl["EditorController (Mới)"]
        ShowsCtrl["ShowsController"]
        TicketCtrl["TicketTypesController"]
        SubmitHandler["SubmitEvent / ReviewEventCommandHandler"]
    end

    subgraph MapDefMod ["MapDefinition Module"]
        VenueMapSvc["VenueMapService"]
        MapVerDb["MapVersionDbContext"]
    end

    subgraph Downstream ["Downstream Modules"]
        InvConsumer["EventPublishedConsumer (Inventory)"]
        BookingHdl["CreateHoldHandler (Booking)"]
        PublicReader["PublicEventQueries / ShowMapReader"]
    end

    MapEditor -->|1. Lưu cấu hình suất| EditorCtrl
    CreateWizard -->|2. Lưu nháp suất/vé Unconfigured| ShowsCtrl
    CreateWizard -->|2. Không sync map sang show khác| TicketCtrl
    EditorCtrl -->|3. Atomic enlist| CatalogMod
    EditorCtrl -->|3. Tạo MapVersion| VenueMapSvc
    SubmitHandler -.->|4. Bỏ check map.Version != liveRevision| MapVerDb
    InvConsumer -.->|5. GA lấy TicketType.Capacity| MapDefMod
    PublicReader -.->|6. Đọc show-scoped map| MapVerDb
```

1. **`Ticketing.Catalog`:**
   - `ReviewEventCommandHandler.cs`: Xóa đoạn so sánh `map.Version != liveRevision`. Bổ sung kiểm tra không còn vé nào có `SalesMode == Unconfigured`.
   - `CreateTicketTypeCommandHandler.cs`: Khởi tạo mặc định `SalesMode = Unconfigured` khi không có section.
   - `UpdateTicketTypeCommandHandler.cs`: Hỗ trợ cập nhật `SalesMode`, `PlannedCapacity`.
   - `ShowsController.cs`: Bổ sung endpoint `PUT /api/catalog/shows/{id}` cập nhật giờ và `DELETE /api/catalog/shows/{id}` xóa suất nháp.
2. **`Ticketing.MapDefinition`:**
   - `VenueMapService.cs`: Chỉnh sửa `CreateMapVersionAsync`: cho phép tạo snapshot gắn `SourceEventId`, không kiểm tra `expectedVersion` bắt buộc phải bằng live revision của venue nếu là snapshot của event.
3. **`Ticketing.Inventory`:**
   - `EventPublishedConsumer.cs`:
     - Giữ nguyên cơ chế đọc `layout.Type == MapSectionType.Seated` sinh `InventoryUnit`.
     - Với GA (`layout.Type == MapSectionType.Ga`): Dung lượng cấp phát lấy chính xác từ `TicketType.Capacity` (thay vì cố định `layout.GaCapacity`). Giới hạn của `layout.GaCapacity` (nếu có) đóng vai trò chốt chặn an toàn (upper bound check).
4. **`production/frontend`:**
   - `MapEditorPage.tsx`:
     - Bỏ toàn bộ chuỗi gọi `saveVenueMap` → `syncAssignedMapVersion` → `runPendingRelinks`.
     - Tích hợp gọi `GET /api/catalog/events/{eventId}/editor` và `POST /api/catalog/shows/{showId}/configuration`.
     - Xóa bỏ ô nhập `gaCapacity` tại panel GA khu vực.
     - Bổ sung UI bộ chọn suất rõ ràng và panel chi tiết khu vực hiển thị số dự kiến / số chính thức.
   - `StepSchedule.tsx`:
     - Khi thêm hạng vé mới trong wizard, đánh dấu là `Unconfigured`, không mặc định ép về GA chung.

---

## 6. Ma trận kiểm thử (Test Matrix)

| ID | Nhóm kiểm thử | Kịch bản kiểm thử | Kết quả kỳ vọng |
|---|---|---|---|
| **TC-01** | Tạo sự kiện & nháp | Tạo sự kiện, tạo 2 suất, 3 hạng vé chưa có map. Bấm "Lưu nháp và mở map". | Sự kiện lưu thành công, các vé ở chế độ `Unconfigured`, mở Map Editor nạp đúng dữ liệu. |
| **TC-02** | Ràng buộc 1-1 | Trong Editor, cố tình gán 2 hạng vé vào cùng 1 khu Seated của Suất 1. | Frontend chặn không cho chọn vé thứ hai; nếu bypass API trả về `422 DUPLICATE_SECTION_ASSIGNMENT`. |
| **TC-03** | Ghế cố định tự tính số lượng | Vẽ khu A có 20 ghế hoạt động, 2 ghế tắt. Gán vé VIP (dự kiến 30) vào khu A và lưu cấu hình. | `TicketType.Capacity` tự động cập nhật về 20; sinh 20 bản ghi `ticket_type_seat_allocations`. |
| **TC-04** | GA lấy số lượng từ vé | Tạo vé GA số lượng 150 vé. Gán vào khu B. Sửa số lượng vé thành 180. Lưu cấu hình. | Sức chứa bán của khu B trong suất là 180. Không yêu cầu nhập capacity trên canvas. |
| **TC-05** | Giới hạn an toàn vật lý | Venue template quy định khu GA tối đa 500 người. Organizer gán vé GA 600 người. | Backend từ chối với lỗi `422 PHYSICAL_SAFETY_LIMIT_EXCEEDED`. |
| **TC-06** | Tính độc lập giữa các suất | Suất 19:00 gán Khu A cho vé VIP. Suất 21:00 gán Khu A cho vé Tiêu chuẩn. Sửa sơ đồ Suất 19:00. | Cả hai suất lưu thành công; sơ đồ và liên kết của Suất 21:00 giữ nguyên bất biến. |
| **TC-07** | Hoán đổi khu giữa 2 vé | Suất đang có Vé 1 ↔ Khu A, Vé 2 ↔ Khu B. Gửi payload đổi thành Vé 1 ↔ Khu B, Vé 2 ↔ Khu A trong 1 request. | Backend hoán đổi thành công trong 1 giao dịch, không bị lỗi unique constraint trung gian. |
| **TC-08** | Khôi phục bản nháp | Organizer chỉnh sửa canvas nhưng chưa lưu cấu hình suất, bấm "Lưu nháp". Đóng trình duyệt, mở lại trên tab ẩn danh. | Map Editor nạp lại đúng trạng thái dở dang từ server `event_drafts`. |
| **TC-09** | Xung đột đồng thời (Concurrency) | Hai người cùng mở Editor. Người A lưu cấu hình suất (rev 1 → 2). Người B bấm lưu cấu hình với expected rev 1. | Request của Người B bị trả về `409 SHOW_CONFIG_CONFLICT`. Canvas của Người B không bị xóa trắng. |
| **TC-10** | Mất mạng & Retry (Idempotency) | Gửi request lưu cấu hình có `X-Idempotency-Key`. Ngắt mạng sau khi DB commit. Client retry cùng key. | Server trả về 200 OK với dữ liệu đã commit, không sinh bản ghi thừa hay báo conflict. |
| **TC-11** | Độc lập Venue live revision | Đổi sơ đồ mẫu của Venue (tăng live revision từ 1 lên 2). Sự kiện đã gán snapshot ở rev 1 gửi review. | `SubmitEvent` / `ReviewEvent` thành công, không bị lỗi đòi snapshot phải khớp live revision. |
| **TC-12** | Chặn xuất bản vé chưa cấu hình | Sự kiện còn 1 vé ở trạng thái `Unconfigured` (chưa chọn GA chung hay Mapped). Organizer bấm gửi duyệt. | Bị chặn kèm lỗi `422 UNCONFIGURED_TICKETS_REMAIN`. |

---

## 7. Kế hoạch triển khai & Đầu vào cho A2 (Handover to A2)

### 7.1. Các việc A2 cần triển khai
1. **Entity & DbContext Mapping:**
   - Tạo entity `EventDraft` và cấu hình mapping trong `CatalogDbContext`.
   - Bổ sung `ConfigRevision` vào `Show`.
   - Bổ sung `SalesMode` (enum) và `PlannedCapacity` (int?) vào `TicketType`.
   - Bổ sung `SourceEventId` (Guid?) vào `MapVersion` trong `MapDefinitionDbContext`.
2. **Domain Methods:**
   - Cập nhật `Show.cs`: method sửa lịch diễn `UpdateSchedule(...)`.
   - Cập nhật `TicketType.cs`: method cập nhật chế độ bán và capacity đồng bộ từ ghế.
3. **Migration & Preflight Script:**
   - Viết migration trong `Ticketing.Catalog`:
     - Tạo bảng `event_drafts`.
     - Thêm cột `ConfigRevision` trên `shows`.
     - Thêm cột `SalesMode`, `PlannedCapacity` trên `ticket_types`.
     - Tạo index unique có điều kiện `IX_ticket_types_ShowId_SeatMapSectionId_Active`.
   - Viết script kiểm tra tiền trạm (preflight query) phát hiện duplicate trên dữ liệu thực tế trước khi áp migration.
4. **Unit / Persistence Tests:**
   - Viết test kiểm tra unique constraint với status `Closed` và `Scheduled`.
   - Viết test kiểm tra immutability của snapshot.

### 7.2. Điểm cần lưu ý đặc biệt cho A2
- **Không tự ý chạy migration vào DB production.**
- Đảm bảo migration có phương án rollback an toàn (`Down()` method).
- Khai báo index trong `CatalogDbContext.cs` phải có `.IsUnique()` để `CatalogDbContextModelSnapshot` luôn đồng bộ với file migration.
- Khi tạo migration cho `TicketType.SalesMode`, giá trị mặc định cho dữ liệu cũ: nếu `SeatMapSectionId IS NOT NULL` gán `Mapped`, nếu `NULL` gán `GeneralAdmission`.

---
*Tài liệu A1 hoàn tất và sẵn sàng làm căn cứ triển khai cho Agent A2 và Agent A3.*
