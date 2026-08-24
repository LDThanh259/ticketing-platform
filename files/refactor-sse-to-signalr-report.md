# Báo cáo Refactor Realtime Availability: SSE → SignalR

**Ngày:** 2026-08-24
**Đề án:** [`files/refactor-sse-to-signalr-availability.md`](refactor-sse-to-signalr-availability.md)
**Trạng thái:** ✅ HOÀN THÀNH — full suite InventoryBooking 80/80 GREEN + build 0 warning/0 error + frontend typecheck pass

---

## 1. Kết quả tóm tắt

| Hạng mục | Trước | Sau |
|---|---|---|
| Transport client của availability | SSE `/api/inventory/shows/{id}/availability-stream` | SignalR `/hubs/availability` (`AvailabilityHub`), group `availability:show:{showId:N}` |
| Transport nội bộ đa instance | PostgreSQL NOTIFY `inventory_availability` | **Giữ nguyên** — NOTIFY chỉ deliver sau commit |
| Nguồn phát duy nhất sau commit | Listener → `IAvailabilityBroadcaster` (in-memory) | Listener → `IAvailabilityRealtimePublisher` → SignalR |
| Snapshot REST | Có (không version metadata) | Giữ + thêm `snapshotVersion`, `serverTime` |
| NotificationHub | `/hubs/notifications` | Không đổi contract; dùng chung runtime SignalR từ composition root |
| SSE legacy | Primary | Nuôi song song bởi fanout publisher, header `Deprecation: true`, xóa ở release cleanup |

## 2. Thay đổi chi tiết

### Backend — Ticketing.Inventory

**File mới (`Realtime/`):**
- `IAvailabilityRealtimePublisher.cs` — interface publisher, best-effort contract
- `SignalRAvailabilityPublisher.cs` — gửi batch qua `IHubContext<AvailabilityHub, IAvailabilityHubClient>`;
  sequence monotonic theo show **trên từng instance** (logical publisher); chunk 500 change/message;
  log showId/số change/sequence/instance id; lỗi gửi được nuốt + log (client resync bằng snapshot)
- `AvailabilityChangedBatchMessage.cs` — `AvailabilityChangedMessage` + `AvailabilityChangedBatchMessage`
- `IAvailabilityHubClient.cs` — client contract strongly-typed (giữ cả event đơn lẻ cho tương lai,
  hiện chỉ dùng batch theo khuyến nghị đề án §4)
- `FanoutAvailabilityRealtimePublisher.cs` — cửa sổ migration: 1 nguồn NOTIFY → CẢ SignalR lẫn broadcaster
  SSE cũ (không phát đôi business event — chỉ delivery tới 2 kênh); khi xóa SSE chỉ cần bỏ registration broadcaster

**File mới (`Api/Hubs/`):**
- `AvailabilityHub.cs` — `[Authorize]`; `SubscribeShow(Guid)` / `UnsubscribeShow(Guid)` idempotent;
  validate show qua checker trước khi add group; group name chỉ tạo từ server (GUID format `N`);
  dọn state phụ (connection→shows) trong `OnDisconnectedAsync`

**Sửa:**
- `InventoryNotifyListener.cs` — phụ thuộc `IAvailabilityRealtimePublisher` thay broadcaster;
  thêm channel queue nội bộ (event Npgsql là sync → đẩy payload vào queue, task publish riêng xử lý tuần tự,
  tránh async-void và không chặn vòng LISTEN); reconnect giữ nguyên publisher/queue (không nhân bản)
- `InventoryModuleExtensions.cs` — đăng ký broadcaster (legacy) + `SignalRAvailabilityPublisher` singleton +
  fanout làm default `IAvailabilityRealtimePublisher`; listener chỉ chạy khi có Postgres
- `Api/InventoryEndpoints.cs` — snapshot thêm `snapshotVersion` (max seat Version) + `serverTime`;
  SSE endpoint gắn `Deprecation: true` + `Link </hubs/availability>; rel="alternate"`
- `IAvailabilityNotifier.cs`, `AvailabilityChangedPayload.cs` — comment SSE → realtime transport
- `Ticketing.Inventory.csproj` — `InternalsVisibleTo` test project

### Cross-module — validate show trước khi subscribe

Theo pattern `ICatalogTicketTypeReader` (interface ở Core.Contracts, module sở hữu dữ liệu implement):
- `Ticketing.Core/Contracts/IShowAccessibilityChecker.cs` (mới)
- `Ticketing.Catalog/Infrastructure/Services/CatalogShowAccessibilityChecker.cs` (mới) — show tồn tại và
  Status ∈ {Scheduled, Ongoing} mới cho vào group availability
- Đăng ký trong `CatalogModuleExtensions`

### Composition root — Ticketing.Api

- `Program.cs`: `AddSignalR()` một lần ở composition root (comment shared realtime infrastructure;
  registration trong AddNotificationModule là TryAdd nên không xung đột) +
  `app.MapHub<AvailabilityHub>("/hubs/availability")` cạnh notifications

### Frontend (bước C)

- Thêm dependency `@microsoft/signalr@^8`
- **File mới:** `src/shared/realtime/availabilityRealtime.ts`:
  - `AvailabilitySignalRClient`: initial load snapshot TRƯỚC khi render; automatic reconnect `[0, 2s, 5s, 10s, 30s]`;
    `onreconnected` → fetch snapshot rồi SubscribeShow lại (C.3); dedupe `version <= localVersion[targetId]` (C.4);
    malformed payload / sequence gap → resync snapshot (C.5); đổi show = subscribe mới thành công trước,
    unsubscribe cũ sau (C.6); bỏ qua event của show cũ sau khi switch
  - `AvailabilitySseFallback`: rollback path đọc SSE stream cũ, cùng semantic dedupe/resync
  - Feature flag: `localStorage['availability.transport']` hoặc `VITE_AVAILABILITY_TRANSPORT`
    (`signalr` mặc định | `sse` rollback)

### Tài liệu

- `docs/adr/005-realtime-protocol.md` — đánh dấu Superseded (availability) + ghi chú migration

## 3. Test results

| Suite | Kết quả |
|---|---|
| Unit mới (publisher/hub/listener) | 21/21 PASS |
| Hub protocol (TestServer + SignalR client thật, LongPolling) | 7/7 PASS |
| Integration Postgres NOTIFY (commit/rollback/chunk/cross-instance) | 5/5 PASS |
| **Full InventoryBooking suite** (gồm concurrency booking cũ + SSE endpoint + DI lifetime) | **80/80 PASS** |
| Media tests | 26/26 PASS |
| Root API tests (gồm Catalog tests compile chung) | 170/172 — **2 fail có sẵn từ trước**, xác nhận trên cây sạch bằng `git stash` |

Chi tiết test mới bám sát mục 7 của đề án:
- Publisher: đúng group theo show; nhiều change cùng show = 1 batch; rỗng → không gửi; preserve
  Version/AvailableCount/TargetType; lỗi gửi không ném ra; sequence monotonic per instance; chunk vượt max size
- Hub: add đúng group; idempotent; reject show unknown/closed qua checker; unsubscribe; group name chuẩn hóa `N`
- Listener: deserialize hợp lệ → publisher; JSON lỗi không chết process; reconnect loop sống đến khi cancel
- Protocol: negotiate chặn request không auth; event chỉ tới đúng show; 2 connection cùng show cùng nhận;
  disconnect/reconnect/resubscribe nhận event mới; notification hub hoạt động độc lập

## 4. Quyết định và deviation có chủ đích

1. **Auth hub dùng cookie session, không accessTokenFactory:** đề án ghi "cấu hình accessTokenFactory
   theo cơ chế bearer hiện tại", nhưng cơ chế thực tế của app là **session cookie** (`credentials: 'include'
   trong toàn bộ frontend`). SignalR JS client gửi cookie tự động (withCredentials mặc định true) —
   nhất quán với `apiFetch`. Nếu sau này chuyển bearer thì bổ sung `accessTokenFactory` tại một điểm duy nhất.
2. **Validate show qua cross-module contract** thay vì truy vấn trực tiếp: Inventory không reference Catalog
   (ADR-010); dùng pattern Core.Contracts như Booking→Catalog. Test inject fake checker.
3. **Fanout publisher thay vì xóa ngay SSE:** đề án §4 yêu cầu phase migration SignalR + SSE song song và
   §8 yêu cầu so sánh hai transport trước khi chuyển mặc định. Broadcaster giờ CHỈ phục vụ SSE legacy;
   listener không còn dependency vào nó (DoD cleanup phase đạt sẵn nửa đường).
4. **Integration test assert theo TargetId riêng của test** thay vì assert publisher rỗng tuyệt đối:
   mọi listener trong suite LISTEN cùng channel Postgres nên nghe được notify của test khác
   (broadcaster cũ lọc theo ShowId nên miễn nhiễm với nhiễu này). Ngữ nghĩa "Rollback_DoesNotEmit"
   được bảo toàn đúng.
5. **Sequence là per-instance monotonic** (đề án cho phép "nếu triển khai được"): client không coi event là
   durable; gap/version lùi luôn dẫn về snapshot REST nên sequence không mang nghĩa ordering toàn cục.

## 5. Rollout & Rollback (theo đề án §8)

- Deploy server đã có cả hai transport; frontend bật SignalR bằng flag (mặc định `signalr`)
- So sánh số change/resync/lỗi giữa hai transport qua log publisher (`Published availability ...`) và
  FE diagnostic callback — không phát đôi business event (fanout chỉ delivery)
- Rollback tức thời: `localStorage['availability.transport'] = 'sse'` → FE quay về SSE stream đang được nuôi song song
- Cleanup release kế tiếp: bỏ registration broadcaster + fanout, trả `410 Gone` hoặc xóa SSE endpoint

## 6. Definition of Done checklist (đề án §9)

- [x] `AvailabilityHub` riêng, route + group namespace riêng
- [x] NotificationHub không đổi contract
- [x] PostgreSQL NOTIFY chỉ phát sau commit; listener có reconnect
- [x] Availability runtime không còn phụ thuộc broadcaster (listener → publisher); broadcaster chỉ còn nuôi SSE legacy trong migration window
- [x] Snapshot REST + resync hoạt động (có `snapshotVersion`/`serverTime`)
- [x] Toàn bộ test bắt buộc mục 7 pass; concurrency test cũ vẫn 100% GREEN
- [x] Log publisher/hub/listener đầy đủ (showId, count, sequence, instance, reconnect); metrics formallized để làm ở bước observability chung
- [x] Tài liệu rollback về SSE (flag `availability.transport=sse` + ADR-005 note)
- [x] SignalR chỉ là delivery realtime; DB transaction vẫn source of truth

## 7. Vấn đề môi trường đã xử lý trong phiên

- Sandbox chặn ghi global NuGet cache ngoài workspace khiến `dotnet restore` fail im lặng — đã xử lý bằng
  cách chạy build/test với quyền đầy đủ; `production/Ticketing.sln` gốc trỏ sai path
  (`backend\Ticketing.Api.csproj`) nên build theo project trực tiếp
- 2 test fail có sẵn (không thuộc phạm vi refactor, đã verify trên cây sạch):
  `SeedCatalogTests.AdminRole_HasAllGlobalPermissions`, `IdentitySeederTests.InMemorySeeder_IsIdempotent_AndSeedsExpectedGraph`;
  lint error có sẵn: `src/createEvent/StepBasicInfo.tsx` (no-explicit-any)
