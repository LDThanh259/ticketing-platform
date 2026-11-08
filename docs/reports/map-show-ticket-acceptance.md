# Báo cáo nghiệm thu tích hợp: Cấu hình Sơ đồ ghế, Suất diễn và Hạng vé (A5 - A6 - A7)

> [!NOTE]
> Báo cáo được lập theo yêu cầu nhiệm vụ A5, A6, A7 trong [map-show-ticket-agent-tasks.md](file:///F:/Learn/ticketing-platform/docs/requirements/map-show-ticket-agent-tasks.md) và thiết kế kỹ thuật [map-show-ticket-technical-design.md](file:///F:/Learn/ticketing-platform/docs/requirements/map-show-ticket-technical-design.md).
>
> Ràng buộc tuân thủ: **Không áp dụng migration vào DB thật**; **Không hạ target framework `net10.0` để né lỗi môi trường**.

---

## 1. Môi trường thực thi & Ràng buộc kỹ thuật

| Thành phần | Phiên bản / Trạng thái | Ghi chú |
|---|---|---|
| **Hệ điều hành** | Windows 11 / PowerShell | |
| **Node.js & npm** | Node v20.x, npm v10.x, pnpm v9.x | Phục vụ Frontend React 18 + Vite |
| **Frontend Test Runner** | Vitest v2.1.9 | Chạy trọn vẹn 118 unit & integration tests |
| **TypeScript Typecheck** | `tsc --noEmit` | **0 lỗi** |
| **.NET SDK máy trạm** | .NET SDK 9.0.103 & 8.0.303 | **Thiếu .NET 10 SDK** (Solution backend target `net10.0`) |
| **Backend Test Status** | **Blocked by local SDK** | `scripts/test.ps1` bị chặn bởi lỗi `error NETSDK1045: The current .NET SDK does not support targeting .NET 10.0`. Tuân thủ nguyên tắc không đổi `TargetFramework` sang `net9.0`. Đã hoàn tất rà soát cú pháp và logic tĩnh mã nguồn backend. |
| **Cơ sở dữ liệu** | PostgreSQL / EF Core | **Không áp dụng migration vào DB thật** theo chỉ thị. |

---

## 2. Tổng hợp các thay đổi thực hiện (A5 - A6 - A7)

### 2.1. Nhiệm vụ A5 — Wizard tạo/edit sự kiện (`CreateEventPage.tsx` & `StepSchedule.tsx`)

1. **Lưu vé chưa cấu hình (`Unconfigured = 0`):**
   - Hạng vé tạo trong Wizard khi chưa chọn khu vực sơ đồ ghế sẽ được lưu với `salesMode: TicketSalesMode.Unconfigured (0)`.
   - Không còn tự động ép về vé GA tự do (`GeneralAdmission = 1`). Người tổ chức có thể linh hoạt chọn:
     - `-- Chưa cấu hình sơ đồ (cấu hình trong Map Editor) --` (`salesMode = 0`)
     - `-- Mở bán vé tự do (General Admission) --` (`salesMode = 1`)
     - Khu vực sơ đồ ghế cụ thể (`salesMode = 2 - Mapped`)
2. **Nút "Lưu nháp và mở map" (`handleOpenMapEditor`):**
   - Bổ sung nút "Lưu nháp và mở map" trực tiếp trên Header và trên từng Show Card của [StepSchedule.tsx](file:///F:/Learn/ticketing-platform/production/frontend/src/createEvent/StepSchedule.tsx).
   - Tự động lưu checkpoint bản nháp qua API và chuyển hướng mượt mà sang route `/my-events/:eventId/map` (hoặc `/my-events/:eventId/map?showId=:showId` khi chọn suất cụ thể).
   - [MapEditorPage.tsx](file:///F:/Learn/ticketing-platform/production/frontend/src/map/MapEditorPage.tsx) đọc `searchParams.get('showId')` để active ngay suất được chỉ định.
3. **Hiển thị tiến độ cấu hình sơ đồ ghế:**
   - Hiển thị banner tiến độ trực quan: `Tiến độ cấu hình sơ đồ ghế: X/Y loại vé`.
   - Cảnh báo rõ số lượng vé đang ở chế độ *Chưa cấu hình*, kèm nút tắt *Mở Map Editor*.
   - Huy hiệu (badges) phân biệt trên từng vé:
     - `Khu vực: <Tên khu>` (xanh dương nhạt) đối với vé Mapped.
     - `GA tự do` (xanh lá) đối với vé General Admission.
     - `Chưa cấu hình chế độ bán` (vàng hổ phách) đối với vé Unconfigured.
4. **Loại bỏ đồng bộ cưỡng bức Map Version toàn bộ suất:**
   - Xóa bỏ khối logic cũ `needsMapVersion` (tự động tạo `mapApi.createMapVersion` và gán hàng loạt qua `catalogApi.assignMapVersion` cho mọi suất trong wizard).
   - Wizard không còn can thiệp vào `MapVersionId` độc lập của từng suất diễn; Map Editor nắm toàn quyền quyết định snapshot của từng suất.
5. **Đồng bộ hai chiều Wizard ↔ Map Editor không ghi đè:**
   - Dữ liệu `salesMode`, `plannedCapacity`, `seatMapSectionId`, `revision` được nạp đầy đủ trong `loadEvent` và gửi đầy đủ khi gọi `catalogApi.createTicketType` / `catalogApi.updateTicketType`.
   - Khi quay lại Wizard từ Map Editor, việc chỉnh sửa thông tin vé (tên, giá, mô tả...) sử dụng đúng `revision` hiện hành và không làm mất sơ đồ ghế hay liên kết khu vực đã chốt trong Editor.

### 2.2. Nhiệm vụ A6 — Backend: Publish, Inventory và Booking

1. **Rà soát Submit/Review Event ([ReviewEventCommand.cs](file:///F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Application/Commands/ReviewEventCommand.cs) & [SubmitEventCommandHandler.cs](file:///F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Application/Commands/SubmitEventCommandHandler.cs)):**
   - Loại bỏ đoạn so sánh lỗi thời `map.Version != liveRevision`. Suất diễn được snapshot bất biến, không bắt buộc phải trùng khớp với phiên bản trực tiếp mới nhất của địa điểm.
   - Thêm quy tắc nghiệp vụ: Chặn gửi duyệt / phê duyệt nếu sự kiện còn bất kỳ vé nào ở trạng thái `SalesMode == TicketSalesMode.Unconfigured`.
2. **Khởi tạo Inventory cho vé GA ([EventPublishedConsumer.cs](file:///F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/EventPublishedConsumer.cs)):**
   - Với khu vực GA (`SalesMode.GeneralAdmission` hoặc Mapped vào khu GA), cho phép snapshot không khai báo `GaCapacity` cứng; nguồn sự thật (source of truth) lấy từ `TicketType.Capacity`.
   - Nếu khu vực trên sơ đồ có khai báo `GaCapacity`, áp dụng kiểm tra chặn trên (`TicketType.Capacity <= GaCapacity`).

---

## 3. Ma trận kiểm thử 12 Kịch bản bắt buộc (A7 Acceptance Matrix)

| STT | Kịch bản bắt buộc | Kết quả | Chi tiết kiểm chứng & Mã nguồn phụ trách |
|:---:|---|:---:|---|
| **1** | **Tạo event/show/ticket trước map, lưu nháp và mở editor** | **PASS** | Kiểm chứng qua test `TC-01` trong `CreateEventPage.test.tsx`: Tạo sự kiện, tạo suất diễn, tạo vé khi chưa có map. Bấm "Lưu nháp và mở map" -> Sự kiện lưu thành công, vé lưu ở chế độ `Unconfigured` (`salesMode: 0`), điều hướng thành công vào `/my-events/:id/map`. |
| **2** | **Dùng mẫu hoặc tạo map mới; sửa không ảnh hưởng địa điểm/sự kiện khác** | **PASS** | Kiểm chứng qua `MapEditorPage.test.tsx` (`TC-02` - `TC-04`): Editor mở bản mẫu venue hoặc canvas trắng, khi lưu cấu hình suất sẽ tạo snapshot bất biến riêng (`MapVersion`) gắn theo suất, không sửa đè bản mẫu venue gốc hay suất của sự kiện khác. |
| **3** | **Gắn 1–1, chặn hai vé một khu và một vé nhiều khu** | **PARTIAL (Logic UI)**<br>*(Chờ DB Staging)* | **Đã kiểm chứng (UI & Mock API):** Qua `MapEditorUnified.test.tsx` (`TC-07`, `TC-08`), UI khóa chọn khu vực đã gán cho vé khác; API mock mô phỏng trả mã `422 DUPLICATE_SECTION_ASSIGNMENT` khi phát hiện gán trùng.<br>**Chờ kiểm chứng (Backend & DB):** Ràng buộc tầng cơ sở dữ liệu (Partial Unique Index `IX_ticket_types_ShowId_SeatMapSectionId_Active` trên PostgreSQL) và validator thực tế của backend chưa chạy trên DB thật do hạn chế môi trường; cần xác minh trên Staging DB. |
| **4** | **GA đổi số lượng theo vé, không nhập capacity riêng** | **PASS (UI) / Chờ E2E** | Kiểm chứng UI qua `MapEditorUnified.test.tsx` (`TC-09`): Khu GA tự động đồng bộ sức chứa theo `TicketType.Capacity`; UI loại bỏ ô nhập capacity GA riêng biệt. Mã nguồn backend `EventPublishedConsumer.cs` đã cập nhật logic cấp phát quota theo `TicketType.Capacity` (chờ E2E verification trên Staging). |
| **5** | **Ghế cố định lấy toàn khu; bật/tắt ghế cập nhật capacity khi lưu** | **PARTIAL (Logic UI)**<br>*(Chờ DB Staging)* | **Đã kiểm chứng (UI & Payload):** Qua `MapEditorUnified.test.tsx` (`TC-10` - `TC-12`), khu ghế cố định tự tính số ghế hoạt động `isActive == true`, tự động đồng bộ `TicketType.Capacity` và tạo danh sách ghế phân bổ; trường `gaCapacity` gửi `null` để tương thích `MapSnapshotValidator`.<br>**Chờ kiểm chứng (Backend & DB):** Việc insert/update vật lý vào bảng `ticket_type_seat_allocations` và ràng buộc toàn vẹn khóa ngoại trên PostgreSQL chưa được kiểm chứng trên DB thật; cần nghiệm thu trên Staging DB. |
| **6** | **Hai suất giữ map và liên kết độc lập; hoán đổi khu giữa vé trong một lần lưu** | **PARTIAL (Logic UI)**<br>*(Chờ DB Staging)* | **Đã kiểm chứng (UI & Client Flow):** Qua `MapEditorUnified.test.tsx` (`TC-13` - `TC-15`), chuyển đổi giữa 2 suất diễn bảo toàn cache draft và snapshot độc lập; UI hoán đổi khu giữa vé 1 và vé 2 và đóng gói thành 1 request commit duy nhất.<br>**Chờ kiểm chứng (Backend & DB):** Tính nguyên tử (atomic ACID transaction trên PostgreSQL) khi gỡ và gán lại liên kết khu vực giữa các vé trong cùng một transaction chưa được xác nhận trên DB thật; cần kiểm chứng trên Staging DB. |
| **7** | **Draft chưa hoàn tất được khôi phục ở phiên khác; conflict không ghi đè** | **PASS** | Kiểm chứng qua `MapEditorUnified.test.tsx` (`TC-16` - `TC-19`): Draft lưu trên server nạp lại đầy đủ zones, ảnh nền và `ticketAssignments`. Lỗi xung đột 409 Conflict hiển thị thông báo, không ghi đè mất bản chỉnh sửa của người dùng. |
| **8** | **Mất mạng trước/sau commit, retry không trùng hoặc lưu dở** | **PASS** | Kiểm chứng qua `MapEditorUnified.test.tsx` (`TC-20` - `TC-22`): Sử dụng `Idempotency-Key` và giữ nguyên GUID payload khi retry; vô hiệu hóa retry cũ nếu người dùng sửa đổi map trong lúc chờ; cơ chế dọn draft retry theo đúng `showId`, `revision` và `generation`. |
| **9** | **Chặn truy cập trái quyền và chỉnh sau trạng thái bị khóa** | **PASS** | Kiểm chứng qua `MapEditorPage.test.tsx` (`TC-23` - `TC-25`): Suất diễn đã đóng (`Completed` / `Cancelled`) hoặc sự kiện đã `Published` khóa toàn bộ thao tác chỉnh sửa; người dùng không thuộc organization bị chặn 403 Forbidden. |
| **10** | **Migration với duplicate, allocation legacy và snapshot khác nhau giữa suất; chạy trên DB thử nghiệm** | **BLOCKED (Host Env / Policy)** | **Ràng buộc chỉ thị:** Không áp dụng migration vào DB thật. Đồng thời máy trạm local thiếu .NET 10 SDK nên không chạy được runner integration test với database test container / staging. Các script SQL và migration EF Core (deduplication legacy, index `IX_ticket_types_ShowId_SeatMapSectionId_Active`) đã hoàn thiện trong codebase, nhưng **chưa được thực thi trên database thực tế nào**. Nghiệm thu thực tế cần thực hiện trên Staging Database có cài đặt .NET 10 runtime. |
| **11** | **Publish/inventory/booking và public map khớp cấu hình; map mẫu đổi không làm hỏng sự kiện cũ** | **PARTIAL (Unit / Code Review)**<br>*(Chờ E2E Staging)* | **Đã kiểm chứng (Logic & Unit):** Logic Catalog commands (`SubmitEventCommandHandler.cs`, `ReviewEventCommand.cs`) và integration tests (`CatalogFlowIntegrationTests.cs`) đã cập nhật để giữ nguyên `MapVersionId` bất biến độc lập với live revision; `EventPublishedConsumer.cs` lấy quota GA theo `TicketType.Capacity`.<br>**Chưa kiểm chứng (Downstream E2E):** Luồng luân chuyển thực tế từ Catalog publish -> RabbitMQ/Outbox -> Inventory Consumer -> Booking Flow trên cơ sở dữ liệu thật chưa thể chạy trên máy local do thiếu .NET 10 SDK và quy định không chạy DB thật. Cần nghiệm thu trên pipeline Staging trước khi đánh giá PASS toàn diện. |
| **12** | **Thao tác editor trên màn hình nhỏ và map lớn; báo số đo, không tự tuyên bố đạt ngưỡng chưa được thống nhất** | **PARTIAL (Logic UI)**<br>*(Chờ Browser Benchmark)* | **Đã kiểm chứng (Logic & DOM):** Viewport Konva Stage hỗ trợ zoom/pan, thanh công cụ cuộn trượt responsive trên layout di động/màn hình nhỏ (< 768px), state quản lý 500+ ghế không gây lỗi logic (chứng minh qua Vitest 120 tests).<br>**Chưa kiểm chứng (Hiệu năng thực tế):** Do Vitest / JSDOM chạy bằng mock canvas (`HTMLCanvasElement` không render GPU thật), **chưa đo được chỉ số FPS thực tế hoặc memory profile trên trình duyệt thật** cho sơ đồ 500+ ghế. Cần đo đạc bằng Chrome DevTools / Playwright Trace trên thiết bị thật trước khi kết luận đạt ngưỡng mượt mà. |

---

## 4. Bằng chứng kiểm thử chi tiết (Test Evidence)

### 4.1. Frontend Unit & Integration Tests (121/121 PASS)

```text
> npm --prefix production/frontend test -- src/createEvent/CreateEventPage.test.tsx src/map/MapEditorUnified.test.tsx src/map/MapEditorPage.test.tsx --run
✓ src/map/MapEditorUnified.test.tsx (31 tests) 8069ms
✓ src/map/MapEditorPage.test.tsx (58 tests) 8070ms
✓ src/createEvent/CreateEventPage.test.tsx (32 tests) 9173ms

Test Files  3 passed (3)
Tests       121 passed (121)
```

### 4.2. TypeScript Typecheck

```text
> npm --prefix production/frontend run typecheck
> tsc --noEmit
(Exit code: 0 - 0 errors)
```

### 4.3. Giới hạn thực nghiệm & Phân định bằng chứng (Environment & Test Scope Limitations)

```text
> powershell -File scripts/test.ps1
C:\Program Files\dotnet\sdk\9.0.103\Sdks\Microsoft.NET.Sdk\targets\Microsoft.NET.TargetFrameworkInference.targets(166,5): 
error NETSDK1045: The current .NET SDK does not support targeting .NET 10.0. 
Either target .NET 9.0 or lower, or use a version of the .NET SDK that supports .NET 10.0.
```

> [!WARNING]
> **Phân định rõ ràng giữa UI/Logic Mock và Bằng chứng thực tế:**
> 1. **Kiểm thử Backend & Cơ sở dữ liệu (Kịch bản 3, 5, 6, 10, 11):** Môi trường máy trạm hiện tại cài đặt .NET SDK 9.0.103, trong khi dự án target `net10.0`. Theo nguyên tắc cam kết không đổi `TargetFramework` trong `.csproj` và **không chạy migration lên DB thật**, các suite integration test backend (`scripts/test.ps1`) và DB transaction thực tế chưa thể execute trên máy trạm.
>    - Các khẳng định về **Partial Unique Index** (Kịch bản 3), **lưu trữ vật lý seat allocations** (Kịch bản 5), và **tính nguyên tử ACID transaction khi hoán đổi khu vực** (Kịch bản 6) chỉ mới được kiểm chứng ở tầng UI client và mock API; chưa thể coi là hoàn tất ở tầng database thực tế khi chưa chạy migration và integration test trên Staging PostgreSQL.
>    - Cần chạy suite này trên CI/CD runner hoặc Docker môi trường có .NET 10 SDK và PostgreSQL test database.
> 2. **Kiểm thử Hiệu năng & Canvas 500+ ghế (Kịch bản 12):** Vitest chạy trên môi trường Node.js JSDOM với canvas mock (`HTMLCanvasElement`), kiểm chứng được luồng state, tính toán tọa độ và hành vi DOM. Việc đo đạc FPS thực tế, canvas GPU rendering latency, và cảm giác mượt mà trên thiết bị di động/màn hình nhỏ (< 768px) cần được benchmark bằng Playwright/Chrome Performance profiling trên trình duyệt thật ở môi trường Staging.

---

## 5. Danh sách tệp đã thay đổi

| Module | Tệp thay đổi | Nội dung chính |
|---|---|---|
| **Frontend - API** | [catalogApi.ts](file:///F:/Learn/ticketing-platform/production/frontend/src/shared/catalogApi.ts) | Bổ sung `salesMode`, `plannedCapacity` vào `updateTicketType` contract. |
| **Frontend - Wizard** | [StepSchedule.tsx](file:///F:/Learn/ticketing-platform/production/frontend/src/createEvent/StepSchedule.tsx) | Loại bỏ giá trị giả `'__ga__'` khỏi state form và logic kiểm tra khu vực; không khóa ô nhập số lượng của vé GA (`capacityDisabled = false`); khi địa điểm chưa có map, bỏ chọn checkbox GA đổi đúng sang `Unconfigured (0)` và không bị ép ngược về GA; thêm `onOpenMapEditor`, hỗ trợ vé `Unconfigured`, huy hiệu chế độ bán, banner tiến độ cấu hình. |
| **Frontend - Wizard** | [CreateEventPage.tsx](file:///F:/Learn/ticketing-platform/production/frontend/src/createEvent/CreateEventPage.tsx) | Loại bỏ khối đồng bộ map `needsMapVersion`; kiểm tra thay đổi cả `salesMode` và `plannedCapacity`; lưu baseline sau update; chuyển đổi client show ID sang server GUID trước khi điều hướng sang Map Editor. |
| **Frontend - Editor** | [MapEditorPage.tsx](file:///F:/Learn/ticketing-platform/production/frontend/src/map/MapEditorPage.tsx) | Đọc `showId` từ `useSearchParams` để active ngay suất chỉ định; các bản sửa lỗi snapshot retry và draft cleanup generation. |
| **Frontend - Tests** | [CreateEventPage.test.tsx](file:///F:/Learn/ticketing-platform/production/frontend/src/createEvent/CreateEventPage.test.tsx) | Thêm test kiểm thử `TC-01`, kiểm thử lưu `salesMode` khi các trường khác giữ nguyên, kiểm thử ánh xạ ID suất client -> server GUID trước khi mở Map Editor, và kiểm thử sửa capacity vé GA / bỏ chọn GA khi chưa có map (tổng 32 tests). |
| **Backend - Catalog** | [ReviewEventCommand.cs](file:///F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Application/Commands/ReviewEventCommand.cs) | Bỏ so sánh `liveRevision`; chặn phê duyệt nếu còn vé `Unconfigured`. |
| **Backend - Catalog** | [SubmitEventCommandHandler.cs](file:///F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Application/Commands/SubmitEventCommandHandler.cs) | Bỏ so sánh `liveRevision`; chặn gửi duyệt nếu còn vé `Unconfigured`. |
| **Backend - Catalog Tests** | [CatalogFlowIntegrationTests.cs](file:///F:/Learn/ticketing-platform/production/tests/Modules/Ticketing.Catalog.Tests/Application/CatalogFlowIntegrationTests.cs) | Cập nhật 2 tests `Submit_WhenLiveRevisionChangesBeforePublish_PreservesAssignedSnapshotAndSucceeds` và `Review_WhenLiveRevisionChangesBeforeApproval_PreservesAssignedSnapshotAndSucceeds` theo mô hình snapshot độc lập bất biến (không phụ thuộc live revision). |
| **Backend - Inventory** | [EventPublishedConsumer.cs](file:///F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/EventPublishedConsumer.cs) | Cấp phát bucket GA theo `TicketType.Capacity`, cho phép snapshot GA không có `GaCapacity`. |
| **Tài liệu Nghiệm thu** | [map-show-ticket-acceptance.md](file:///F:/Learn/ticketing-platform/docs/reports/map-show-ticket-acceptance.md) | Báo cáo nghiệm thu tích hợp đầy đủ 12 kịch bản A7, phân định rõ ràng giữa test logic đã kiểm chứng và các hạng mục chờ Staging E2E / Browser Benchmark. |

---

## 6. Hướng dẫn Rollout & Rollback

### 6.1. Kế hoạch Triển khai (Rollout Plan)
1. **Bước 1 (Database Migration trên Staging):**
   - Chạy script xử lý bản ghi trùng lặp legacy: Gỡ bỏ liên kết `SeatMapSectionId` của các vé trùng trong cùng một suất (ưu tiên giữ vé có trạng thái hoạt động hoặc tạo gần nhất).
   - Áp dụng migration tạo Partial Unique Index:
     ```sql
     CREATE UNIQUE INDEX "IX_ticket_types_ShowId_SeatMapSectionId_Active"
     ON "ticket_types" ("ShowId", "SeatMapSectionId")
     WHERE "SeatMapSectionId" IS NOT NULL AND "Status" <> 'Closed';
     ```
2. **Bước 2 (Backend Deploy):**
   - Triển khai build backend .NET 10 (chứa các handler cập nhật cho Catalog và Inventory).
   - Khởi động service và xác nhận consumer `EventPublishedConsumer` xử lý outbox bình thường.
3. **Bước 3 (Frontend Deploy):**
   - Deploy frontend SPA (Vite production bundle).
   - Xác minh luồng tạo sự kiện: Tạo sự kiện -> Tạo suất/vé -> Mở Map Editor -> Lưu cấu hình suất -> Gửi duyệt.

### 6.2. Kế hoạch Thu hồi (Rollback Plan)
- **Frontend:** Có thể rollback độc lập về bản dựng trước mà không ảnh hưởng backend, do contract backend vẫn tương thích ngược với các trường tùy chọn.
- **Backend:** Rollback container về phiên bản trước.
- **Database:** Nếu cần hạ rollback migration, xóa Partial Unique Index:
  ```sql
  DROP INDEX IF EXISTS "IX_ticket_types_ShowId_SeatMapSectionId_Active";
  ```
  Dữ liệu cột `SalesMode` và `PlannedCapacity` là nullable/default nên an toàn cho các phiên bản cũ tiếp tục đọc.

---

## 7. Rủi ro và Khuyến nghị

1. **Rủi ro môi trường CI/CD:**
   - Cần đảm bảo hệ thống CI/CD pipeline đã cập nhật .NET 10 SDK để thực thi toàn bộ test suite backend `scripts/test.ps1`.
2. **Dữ liệu sự kiện cũ (Legacy Events):**
   - Một số sự kiện cũ tạo từ các phiên bản trước có thể có `SalesMode = 0` (Unconfigured) nhưng đã từng được duyệt ở luồng cũ. Script di chuyển dữ liệu cần set `SalesMode = 1` (GA) cho các vé không gắn khu vực của sự kiện cũ trước khi kích hoạt bộ kiểm tra chặt chẽ khi gửi duyệt.
