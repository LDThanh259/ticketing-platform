# Báo cáo review toàn diện — MapDefinition · Inventory · Booking

**Ngày:** 2026-08-25 · **Phạm vi:** mã nguồn 3 module (`Ticketing.MapDefinition`, `Ticketing.Inventory`, `Ticketing.Booking`) + hạ tầng dùng chung (CrossModuleUnitOfWork, Outbox/Inbox, AvailabilityNotifier/Listener) + đối chiếu 5 báo cáo phase và ADR liên quan.
**Phương pháp:** đọc trực tiếp toàn bộ source của 3 module, trace luồng hold/reserve/provision end-to-end, đối chiếu với `phase1–4-report.md`, `ADR-booking-inventory-consistency.md`, `docs/adr/004`, `implementation-spec-inventory-booking.md`.

---

## 1. Executive summary

| # | Mức | Phát hiện | Vị trí |
|---|-----|-----------|--------|
| F1 | 🔴 HIGH | **Thiếu expiry/release worker**: `ReleaseExpiredBatchAsync` 0 caller runtime → hold hết hạn không được quét dọn. Lưu ý tần suất: do cũng **không có cancel-hold API**, GA `HeldQuantity` rò rỉ ở **mọi** lần user bỏ giỏ giữa chừng (không chỉ khi hết hạn) — 🟡 *seat sweep ĐÃ WIRE (`HoldExpiryWorker`); GA release còn pending (cần `inventory_bucket_holds`)* | `InventoryModuleExtensions.cs`; grep toàn repo = 0 caller, đã loại trừ cả job-qua-chuỗi-cấu-hình |
| F1b | 🔴 HIGH (blocker độc lập) | **Luồng chốt bán chưa được nối**: `MarkSoldAsync` 0 caller — nhánh Payment→Order→Inventory **chưa tồn tại**; kể cả hold được thanh toán ngay lập tức cũng không bao giờ chuyển `Sold`. Khác bản chất với F1: F1 là rò rỉ dần, F1b là *không thể hoàn tất giao dịch nào cả* — 🟡 *bản tối giản ĐÃ CÓ: `POST /internal/holds/{id}/confirm` + audit log; track đầy đủ Payment→Order vẫn pending* | `IInventoryReservationService.cs:38`; toàn src = 0 caller (chỉ test gọi trực tiếp) |
| F2 | 🔴 HIGH | **MapDefinition không có đường ghi dữ liệu** — đã verify: **không có seed script/runbook nào** (grep `map_sections` trong *.sql/*.ps1/*.sh = 0, chỉ DDL trong design spec). Đồng thời `InMemorySeatMapReader` đăng ký DI **vô điều kiện** (singleton, không env-guard) → là nguồn capacity *đang sống* của Catalog ở **mọi** environment kể cả prod, trong khi Inventory provision từ DB — 2 nguồn sự thật — 🟡 *bước 1 ĐÃ FIX: `DbSeatMapReader` khi có Postgres; bước 2 (ingest) + bước 3 (cache) còn pending* | `MapDefinitionModuleExtensions.cs`, `InMemorySeatMapReader.cs:18-29` |
| F13 | 🟡 MED-HIGH | **Mâu thuẫn contract GA giữa Catalog và Inventory** — ✅ ĐÃ VERIFY + FIX: mapper truyền thẳng field gốc (không phải lỗi mapping), contract đã có `Capacity` trên payload; consumer giờ provision bucket từ `tt.Capacity` khi `SeatMapSectionId == null` | `CreateTicketTypeCommandHandler.cs:12,47` vs `EventPublishedConsumer.cs:42-48,67-74`; fix + test trong commit này |
| F3 | 🔴 HIGH (latent) | `ReleaseExpiredBatchAsync`: UPDATE không re-check điều kiện hết hạn trong WHERE (chỉ lọc ở SELECT riêng, non-atomic) → race clobber hold vừa tạo; notify dùng `ShowId` của dòng đầu tiên cho cả batch nhiều show — ✅ *ĐÃ FIX: single-statement UPDATE + SKIP LOCKED + RETURNING, notify gộp theo ShowId* | `InventoryReservationService.cs` (bản mới), chi tiết §4-F3 |
| F4 | 🟡 MED | Replay idempotency trả `ExpiresAt` = hạn lưu record (24h) thay vì hạn hold (15 phút) | `CreateHoldHandler.cs:286` |
| F5 | 🟡 MED | `RequestFingerprint` nullable trong DTO nhưng NOT NULL trong DB, insert `DBNull` → 500 nếu client gửi key mà thiếu fingerprint | `CreateHoldRequest.cs:18` vs `BookingDbContext.cs:103`, handler `:313` |
| F6 | 🟡 MED | `RoutingOutboxPublisher` dispatch bằng `FirstOrDefault` — chỉ 1 consumer/event type; consumer thứ 2 bị bỏ im lặng | `RoutingOutboxPublisher.cs:21` |
| F7 | 🟡 MED | Provision catch-all nuốt mọi exception (kể cả lỗi connection) → có thể âm thầm provision 0; nên chỉ bắt `23505` | `InventoryProvisioningService.cs:59,98` |
| F8 | 🟠 LOW-MED | Bucket unique theo `TicketTypeId` toàn cục (không kèm ShowId) — giả định TicketType không chia sẻ chéo show, chưa có gì ở Catalog đảm bảo | `InventoryDbContext.cs:53` |
| F9 | 🟠 LOW | Notify GA chạy **bên trong** transaction (ngược rule "notify sau commit" của seat) — an toàn nhờ NOTIFY transactional nhưng thêm round-trip trên hot row | `InventoryReservationService.cs:148` |
| F10 | 🟠 LOW | Booking chưa expose API HTTP nào — `CreateHoldHandler` chỉ tồn tại cho test | `BookingModuleExtensions.cs:40` |
| F11 | ⚪ INFO | Docs lệch code: phase2-report mô tả all-or-nothing bằng single-statement `NOT EXISTS`, code thực tế là per-seat loop + `RETURNING` (sau fix over-booking); ADR-004 cần đồng bộ | `phase2-report.md:18` |

**Điểm mạnh nổi bật** (đánh giá tốt, giữ nguyên): advisory-lock idempotency non-blocking đúng ADR-008; conditional UPDATE nhận biết EvalPlanQual + `RETURNING Version` chống over-booking; sort lock order chống deadlock; `dbNow` từ DB chống clock skew; CHECK constraint + partial index đầy đủ; idempotency 2 tầng (inbox dedup + unique index) cho provisioning; outbox có claim/backoff cấp số nhân/parking-lot 1h.

---

## 2. Kiến trúc & dependency graph

```
                    ┌──────────────────────────────────────────────┐
                    │ Core.Contracts (event contracts, readers)    │
                    └──────────────────────────────────────────────┘
                          ▲                ▲              ▲
        ┌─────────────────┘                │              └────────────┐
        │                                  │                           │
┌───────────────┐   IMapDefinitionReader  ┌────────────┐  ICatalogTTReader ┌─────────┐
│ MapDefinition │ ◄────────────────────── │ Inventory  │                   │ Catalog │
│ (venue layout)│                         │ (kho ghế)  │ ◄─────────────────└─────────┘
└───────────────┘                         └─────▲──────┘   (publish event → outbox)
       ▲ ISeatMapReader (InMemory!)             │ IInventoryReservationService
       │                                        │
┌──────┴───────┐                     ┌───────────┴────────────┐
│   Catalog    │                     │ Booking (Hold/Order)   │
└──────────────┘                     └────────────────────────┘
     Cả Inventory + Booking enlist chung 1 NpgsqlTransaction (ICrossModuleUnitOfWork, ADR-006)

Realtime: hold/sell/release → AvailabilityNotifier (pg_notify, transactional)
  → Postgres LISTEN/NOTIFY → InventoryNotifyListener → Fanout(SignalR hub + SSE legacy)
```

- Không có FK vật lý xuyên module (reference bằng Guid) — đúng ADR-010 modular monolith.
- Event flow: Catalog publish `catalog.event.published` → OutboxWorker → `RoutingOutboxPublisher` → `EventPublishedConsumer` (Inventory) đọc layout qua `IMapDefinitionReader` → provision unit/bucket.

---

## 3. Review theo module

### 3.1 MapDefinition (~19 files — nhỏ nhất, mức hoàn thành thấp nhất)

**Data model** (`MapDefinitionDbContext`): `map_sections` (CHECK xor Type/GaCapacity, jsonb polygon), `map_rows` (unique SectionId+RowLabel), `map_seat_definitions` (unique RowId+SeatNumber, partial index IsActive), `map_venue_images`. Schema sạch, tham chiếu `CatalogVenueId` bằng Guid không FK — nhất quán quyết định B.1 phase3.

**Điểm tốt:** constraint thiết kế chặt; reader DB-backed (`MapDefinitionReader`) viết gọn, đúng nghiệp vụ (Seated → seats active theo DisplayOrder; Ga → capacity).

**Vấn đề:**
- **Chưa có Api/ layer** — không endpoint nào tạo/sửa section/row/seat. Dữ liệu chỉ vào được bằng tay hoặc fixture test. Editor polygon nằm ở `poC/MapEditor` (submodule) chưa nối backend. → F2.
- `InMemorySeatMapReader` (seed từ config) vẫn là implementation của `ISeatMapReader` mà Catalog đang dùng để validate capacity khi tạo TicketType, trong khi provisioning dùng DB reader. Nếu config-seed ≠ DB → Catalog cho bán theo capacity X, kho thực tế Y. Đây là nợ kiến trúc được ghi nhận sẵn trong README ("thay bằng DB-backed khi có schema thật") nhưng schema đã có rồi — đến lúc thay. → F2.
- Domain entity gần như POJO thuần, không có invariant/method nghiệp vụ (chấp nhận được cho module read-heavy này).

### 3.2 Inventory (module quan trọng nhất về correctness)

**Entities:** `InventoryUnit` (Version = concurrency token, ActiveHoldId/HoldExpiresAt cho reclaim), `InventoryBucket` (Available computed). Denormalize RowLabel/SeatNumber lúc provision — hợp lý cho snapshot read.

**Provisioning** (`InventoryProvisioningService` + `EventPublishedConsumer`):
- Idempotency 2 tầng đúng thiết kế: inbox dedup theo `OutboxMessage.Id` + unique index defense-in-depth. Concurrent replay test 10 contenders pass.
- Consumer xử lý per-TicketType, skip online vé (không section) và section missing (warning) — hợp lý.
- ⚠️ Catch-all quá rộng (F7): `catch { Clear(); re-read }` sẽ nuốt cả timeout/connection error rồi trả kết quả re-read (có thể 0) như thành công. Nên bắt `PostgresException` SqlState `23505` thôi, các lỗi khác để outbox retry.
- ⚠️ GA capacity `layout.GaCapacity ?? 0` → bucket capacity 0 nếu section Ga thiếu dữ liệu — nên fail rõ hơn.

**Reservation service** (trái tim concurrency):
- `TryHoldSeatsAsync`: per-seat conditional UPDATE (`Available` OR `Held`-expired), sort Guid chống deadlock, `RETURNING Version` cho FE dedupe, chạy raw trên connection UoW (không qua EF enlist — bài học over-booking). All-or-nothing đạt được bằng cách rollback cả transaction nếu thiếu bất kỳ seat nào. ✅
- `TryHoldGaCapacityAsync`: UPDATE cộng `HeldQuantity` với điều kiện capacity trong WHERE + CHECK constraint backstop; failure-path đọc available còn lại trên cùng connection (tránh pool exhaustion). ✅ Nhưng gọi notify trong transaction (F9).
- `MarkSoldAsync`: EF tracked update + notify sau save — OK, nhưng **không ai gọi** (F1b — blocker độc lập, xem §4).
- `ReleaseExpiredBatchAsync`: xem F3 — 3 vấn đề cộng dồn (missing WHERE recheck, non-atomic, wrong ShowId).

**Notifier/Listener (Phase 5 + refactor SignalR):** `AvailabilityNotifier` pg_notify parameterized (chống injection), chunk 6000B < limit 8000B, NOTIFY transactional tự đảm bảo "chỉ báo khi commit" — thiết kế đúng. `InventoryNotifyListener` queue nội bộ + reconnect 5s + publisher fanout SignalR/SSE đã review kỹ ở báo cáo refactor — giữ nguyên đánh giá tốt.

### 3.3 Booking

**Data model:** `holds` (partial index ExpiresAt WHERE Active), `hold_items` (CHECK xor seat/bucket, unique HoldId+BucketId), `orders` (unique HoldId, Restrict delete), `booking_idempotency_records` (unique Scope+ActorId+KeyHash). Model chuẩn, index đúng truy vấn.

**CreateHoldHandler — luồng 10 bước** đều đúng thứ tự: validate duplicate → merge GA → map TicketType → validate min/max/IsActive qua `ICatalogTicketTypeReader` (Core.Contracts, tránh circular dep — quyết định phase3 tốt) → Begin UoW (dbNow từ DB) → idempotency (advisory try-lock → read → fingerprint check → replay/Processing) → hold seats → hold GA → ghi Hold → complete idempotency → commit → **notify SAU commit**.

- Advisory `pg_try_advisory_xact_lock` thay ON CONFLICT: quyết định đúng, có bằng chứng thực nghiệm trong report (ON CONFLICT 30s timeout dưới tải).
- Notify sau commit dùng Versions từ `RETURNING` — đúng pattern tránh phá row-lock serialization.
- ⚠️ F4: replay trả `existing.ExpiresAt` — đây là hạn lưu record idempotency (CreatedAt+24h), không phải hạn hold (15'). Client sẽ hiển thị sai thời gian giữ chỗ. Fix: lưu `ResponsePayload` (hoặc join bảng holds lấy ExpiresAt thật).
- ⚠️ F5: `RequestFingerprint` optional trong DTO nhưng column NOT NULL — request `(key, null)` hợp lệ về kiểu sẽ chết 23502 ở bước insert. Fix: `IsRequired(false)` hoặc bắt buộc fingerprint khi có key.
- ⚠️ F10: chưa có endpoint — module hiện là thư viện + test harness. Cần confirm đây là trạng thái kế hoạch (Phase tiếp theo) hay bị sói.

---

## 4. Đào sâu 3 finding HIGH

### F1 — Thiếu expiry/release worker (tách khỏi F1b)

**Chuỗi bằng chứng đầy đủ (đã verify, không chỉ grep tên method):**
1. Grep `MarkSoldAsync|ReleaseExpiredBatchAsync` toàn repo: chỉ interface + implementation + test gọi trực tiếp. Không có caller production.
2. Loại trừ job-qua-cấu-hình: grep `Hangfire|Quartz|[Cc]ronJob` trên mọi file `.json/.yaml/.yml/.sql/.ps1/.sh` = **0 kết quả** — không có scheduler nào đăng ký theo chuỗi method name.
3. Loại trừ trigger qua HTTP từ bên ngoài (K8s CronJob/external scheduler): bất khả thi hiện tại vì Booking **không có API endpoint nào** (F10) và Inventory cũng không có route mutation — không có URL nào để gọi.

**Hai hệ quả với tần suất khác nhau:**
- **Ghế**: không mất vĩnh viễn (conditional UPDATE cho phép chiếm hold expired) nhưng `ActiveHoldId` cũ bị ghi đè âm thầm; convert Order sau này sẽ silent no-op.
- **GA — rò rỉ nhanh hơn report sơ bộ ngụ ý**: ngoài hết hạn, **không tồn tại cancel-hold API** (grep cancel/release/unhold trong 2 module = 0) → mỗi lần user bỏ giỏ giữa chừng, `HeldQuantity` tăng vĩnh viễn +1 lần. Trên traffic thực, abandon rate cao hơn nhiều so với expire rate → capacity cạn theo cấp số.

**Giải pháp `inventory_bucket_holds(HoldId, BucketId, Quantity, ExpiresAt)` — đúng hướng, kèm 2 ràng buộc bắt buộc:**
1. **Atomic pairing**: mỗi lần `TryHoldGaCapacityAsync` tăng `HeldQuantity` phải INSERT đúng 1 row bucket_hold **trong cùng transaction** — thiếu 1 trong 2 thao tác là lệch state vĩnh viễn (không có đường tự hồi).
2. **Sweep an toàn multi-replica**: worker nhiều instance chạy song song không được double-decrement. Trong repo đã có pattern sẵn: `OutboxRepository.ClaimPendingAsync` dùng `FOR UPDATE SKIP LOCKED` (`OutboxRepository.cs:133`) — sweep nên claim theo kiểu tương tự (`DELETE ... WHERE ctid IN (SELECT ... FOR UPDATE SKIP LOCKED) RETURNING *`) hoặc advisory lock theo batch.
3. Chấp nhận nguồn sự thật thứ 3 về GA holding — nhưng nằm đúng module Inventory, tôn trọng ADR-010 (worker KHÔNG join thẳng sang `hold_items` của Booking dù share connection được qua UoW).

**Lưu ý vận hành khi bật lần đầu**: chưa từng có worker chạy → có thể dồn backlog hold-expired lớn. Phải chunk nhỏ (vd 500 row/lần, loop tới hết), không update cả backlog trong 1 statement — tránh khoá lâu/tranh chấp với luồng hold đang chạy.

### F1b — Luồng chốt bán chưa được nối (blocker độc lập, nặng hơn F1)

`MarkSoldAsync(holdId)` là cổng duy nhất chuyển Held→Sold nhưng 0 caller: **chưa tồn tại nhánh Payment→Order→Inventory** ở bất kỳ đâu — không có command tạo Order từ Hold, không có webhook handler VNPAY/Payment module gọi chốt bán, kể cả kịch bản "thanh toán ngay" cũng không thể hoàn tất. Đây không phải "thiếu phần dọn rác" mà là **một bounded context (fulfillment) chưa được xây**, phụ thuộc thiết kế Payment module (webhook idempotency — ADR checklist mục 4) và luồng Order trong Booking hiện mới chỉ có schema (`orders`, `order_items`).

Phạm vi tối thiểu để đóng F1b:
1. Booking: `ConvertHoldToOrderCommand` (Hold Active + chưa hết hạn → Order + OrderItems, tính AmountMinor từ Catalog price reader) trong cùng UoW transaction.
2. Cầu nối Payment→Booking: consumer/handler nhận payment success (idempotent theo ADR-008 scope riêng) → gọi `MarkSoldAsync` + đổi Order status.
3. Xử lý race "payment success ∥ hold vừa hết hạn" (ADR checklist mục 6): policy LATE_SUCCESS_REFUND_PENDING (open item #3).

### F2 — MapDefinition không có nguồn dữ liệu + dual reader (đã verify thêm 4 sự thật)

**(a) Không có seed script/runbook**: grep `map_sections` trong mọi `.sql/.ps1/.sh` = 0 (chỉ DDL trong design spec). Nghĩa là gap "không có API" **không thể hạ P1 theo lý do "vận hành thủ công được"** — thủ công cũng không có công cụ. Vẫn giữ P0, trừ khi team chủ động chấp nhận insert tay bằng psql cho venue đầu tiên (khi đó ghi runbook vào repo là điều kiện tối thiểu).

**(b) InMemorySeatMapReader là misconfiguration đang active, không chỉ nợ kỹ thuật tương lai**: DI registration **vô điều kiện** — `AddSingleton<ISeatMapReader>(new InMemorySeatMapReader(configuration))`, không env-guard, không profile. Nguồn capacity của Catalog ở prod hôm nay = dict trong memory seed từ `MapDefinition:SectionCapacities` (appsettings mặc định `{}` rỗng).

**(c) Hành vi thực tế khi config rỗng — hard-fail sớm ở Catalog, không phải silent drift (cho Reserved Seating)**: `CreateTicketTypeCommandHandler` reject tạo TicketType reserved-seating nếu section không có capacity ("does not exist or has no published capacity"). Tức là hiện trạng: **không thể tạo TicketType seated nào nếu không tự tay sửa appsettings per-environment** — cấu hình bị dùng làm database. Silent drift chỉ xảy ra khi ai đó đã seed config và giá trị lệch DB.

**(d) Mâu thuẫn contract GA (F13 mới)**: Catalog khai báo `SeatMapSectionId null = GA` và không validate gì khi null; consumer lại bỏ qua mọi TT không có section → GA bucket không bao giờ được provision cho TT theo đúng ngữ nghĩa Catalog. Đây là ví dụ rõ nhất rằng contract giữa 3 module chưa được đóng thành tài liệu chung (đề xuất: bổ sung bảng "ai sinh gì từ trường nào" vào `mapdefinition-design-spec.md`).

**Khuyến nghị fix có tính đến caching**: khi chuyển `ISeatMapReader` sang DB-backed (interface giữ nguyên như README module hứa hẹn), nếu thêm cache (section layout ít đổi, đáng cache) thì phải đặt nền invalidation ngay từ đầu (vd version column hoặc cache-aside TTL ngắn) — vì sau này MapDefinition API/editor ra đời, map sửa được mà cache stale sẽ tái tạo đúng class bug lệch-nhau-2-nguồn mà ta đang cố đóng.

### F3 — Race trong ReleaseExpiredBatchAsync (khi có worker thì mới nổ)

**Nâng cấp đề xuất fix theo phản biện — single-statement thay vì vá WHERE:**

```sql
UPDATE "inventory_units"
SET "Status" = 'Available', "ActiveHoldId" = NULL,
    "HoldExpiresAt" = NULL, "Version" = "Version" + 1
WHERE "Status" = 'Held' AND "HoldExpiresAt" IS NOT NULL AND "HoldExpiresAt" <= @dbNow
RETURNING "Id", "ShowId", "Version"
LIMIT @batchSize;
```

Lý do đi xa hơn việc chỉ thêm điều kiện vào ExecuteUpdate:
1. **Nhất quán pattern**: đây chính xác là pattern `TryHoldSeatsAsync` đã được review khen (conditional UPDATE + RETURNING) — release nên giống hold, giảm bề mặt lỗi do 2 luồng khác biệt.
2. **Loại bỏ hẳn khoảng hở SELECT→UPDATE**: dù thêm WHERE thì 2 bước vẫn vô hại về logic, nhưng 2 worker replica có thể cùng SELECT trùng tập rồi duplicate round-trip; 1 statement + `SKIP LOCKED`-style claim (nếu cần) xử lý sạch cả hai.
3. Notify group-by-ShowId tính trực tiếp từ RETURNING (Id, ShowId, Version đủ payload).

**Ranh giới phạm vi của fix này**: chỉ đóng gap cho **seat sweep**. **GA sweep là code mới hoàn toàn** (phụ thuộc thiết kế `inventory_bucket_holds` ở F1) — khi viết phải áp dụng ngay từ đầu nguyên tắc "notify sau commit, gộp theo ShowId", tránh tái diễn đúng lỗi F3 ở nhánh GA.

---

## 5. Đối chiếu tài liệu ↔ code

| Tài liệu | Nội dung | Code thực tế | Lệch? |
|---|---|---|---|
| phase2-report | All-or-nothing = 1 statement `NOT EXISTS` | Per-seat loop + RETURNING (fix over-booking) | ✅ cần cập nhật report/ADR-004 |
| phase2-report | Release chỉ ghế `Held` hết hạn | SELECT lọc nhưng UPDATE không re-check | ✅ F3 |
| phase3-report | Advisory lock, fingerprint reject, replay | Khớp | ❌ (trừ F4/F5 chi tiết nhỏ) |
| phase4-report | Provision idempotent 2 tầng, RoutingOutbox fallback | Khớp | ❌ (F6/F7 là rủi ro tiềm tàng) |
| ADR-011 (SSE) | Đã superseded bởi SignalR cho availability | Khớp (fanout SSE legacy còn giữ) | ❌ |
| ADR checklist §"Bộ test bắt buộc" | 8 mục | 5/8 có test, 3 mục N/A hoặc thiếu (xem §6) | ✅ gap |
| Open item #10 | Capacity update sau publish | Chưa xử lý (giữ capacity cũ) | đã ghi nhận đúng |

---

## 6. Test coverage vs ADR checklist "Bộ test bắt buộc"

| Mục checklist | Trạng thái | Bằng chứng |
|---|---|---|
| 100–1000 contenders 1 seat → đúng 1 hold | ✅ | `ReservedSeat_NContenders_*` (100/500/1000) |
| GA demand > capacity → không vượt | ✅ | `GaDemandExceedsCapacity_*` |
| Kill process giữa state-change & publish outbox → phục hồi | ⚠️ **thiếu test chuyên biệt** (outbox có claim/backoff nhưng chưa có test crash-recovery) | gap |
| Duplicate webhook Payment | ➖ N/A (Payment chưa nối Order) | gap lộ trình |
| Clock skew không ảnh hưởng expiry | ✅ (design: dbNow từ `SELECT NOW()` trong tx) | `BeginAsync` |
| Payment success ∥ expiry worker | ❌ chưa test được — **do F1 chưa có worker** | chặn F1 |
| 2 tab xem 1 show đồng bộ realtime | ✅ | SignalR protocol tests (7) sau refactor |
| Listener mất kết nối → reconnect, snapshot phục hồi | ✅ | `InventoryNotifyListenerTests` + snapshot REST tests |

Suite hiện tại: InventoryBooking 80/80, Media 26/26, root API 170/172 (2 pre-existing).

---

## 7. Khuyến nghị ưu tiên

**P0 (làm trước khi mở public flow):**
1. **Fix F3 ngay trong bản làm worker**: viết `HoldExpiryWorker` (seat sweep) bằng single-statement `UPDATE … WHERE expired RETURNING Id, ShowId, Version`, chunk nhỏ (500/loop) chống backlog lần đầu bật (F1+F3).
2. **GA release path**: thiết kế `inventory_bucket_holds` + atomic pairing trong `TryHoldGaCapacityAsync` + sweep claim kiểu `SKIP LOCKED`; GA sweep sinh ra phải notify-sau-commit gộp theo ShowId ngay từ đầu (F1 phần GA).
3. **Đóng contract GA Catalog↔Inventory** (F13): chốt convention "GA TicketType bắt buộc mang SeatMapSectionId trỏ section Ga" hoặc sửa consumer đọc theo nguồn khác; ghi vào design spec.
4. **MapDefinition ingest + thống nhất reader** (F2): quyết định API CRUD tối thiểu hoặc runbook seed (ghi vào repo); chuyển `ISeatMapReader` sang DB-backed (có phương án cache invalidation).

**P0-song-song (fulfillment track):**
5. **F1b — nhánh Payment→Order→Inventory**: `ConvertHoldToOrderCommand` (Booking) + consumer payment-success gọi `MarkSoldAsync` + policy race với expiry (LATE_SUCCESS_REFUND_PENDING, open item #3). Không mở bán public nếu chưa có.

**P1:**
6. Fix replay ExpiresAt (F4) và nullable fingerprint (F5).
7. `RoutingOutboxPublisher`: dispatch tới **tất cả** consumer khớp event type (F6).
8. Thu hẹp catch provisioning xuống `23505` (F7).

**P2:**
9. Expose Booking API (endpoint POST /holds) + rate-limit theo actor (F10) — đồng thời là điều kiện để sau này có external scheduler/cron gọi qua HTTP nếu chọn hướng đó.
10. Đồng bộ docs: cập nhật phase2-report/ADR-004 theo pattern UPDATE hiện tại; bổ sung test crash-recovery outbox; cân nhắc unique bucket `(ShowId, TicketTypeId)` khi migration kế tiếp (F8); bổ sung bảng contract "ai sinh gì từ trường nào" vào mapdefinition-design-spec.
11. Observability: Meter cho hold success/fail, sweep latency, NOTIFY backlog (đã note trong refactor report).

---

## 8. Trạng thái xử lý sau phản biện (cập nhật 2026-08-25)

Thực hiện theo thứ tự triển khai đã thống nhất (2 đợt): **F13 → F3+seat sweep ∥ F2.1 → F1b tối giản** (đợt 1) rồi **GA release path → khóa confirm endpoint → runbook seed map → MarkSold release bucket_hold** (đợt 2).

| Mục | Trạng thái | Chi tiết |
|---|---|---|
| **F13 verify** | ✅ | Mapper (`SubmitEventCommandHandler.PublishIntegrationEventAsync`) truyền thẳng `t.SeatMapSectionId` gốc — **không phải lỗi mapping**; `TicketTypePayload` đã mang sẵn `Capacity` cho mọi TT |
| **F13 fix** | ✅ | `EventPublishedConsumer`: nhánh `SeatMapSectionId == null` → provision bucket GA trực tiếp từ `tt.Capacity` (không qua MapDefinition — tránh lách quy tắc "GA phải trỏ section Ga giả"); `Capacity <= 0` → skip + warning. 2 test mới: bucket tạo đúng capacity 100 / zero-capacity skip. Bảng contract "trường nào sinh ra gì" thêm vào `mapdefinition-design-spec.md` mục 0.1 |
| **F3 fix** | ✅ | `ReleaseExpiredBatchAsync` viết lại thành **single-statement** `UPDATE … WHERE Held AND expired … RETURNING Id, ShowId, Version` với `FOR UPDATE SKIP LOCKED` trong subquery (multi-replica safe, pattern giống `ClaimPendingAsync`) — loại bỏ hoàn toàn khoảng hở SELECT→UPDATE và bug `FirstOrDefault()` ShowId |
| **F1 phần seat sweep** | ✅ | `HoldExpiryWorker` (BackgroundService, interval 10s cấu hình được `Inventory:ExpirySweepIntervalSeconds`, batch 500/`Inventory:ExpirySweepBatchSize`, loop tới hết backlog, delay 50ms giữa batch). Chỉ chạy khi hasPostgres |
| **F2 bước 1** | ✅ | `DbSeatMapReader` mới (Ga → `GaCapacity`, Seated → count seat active) + DI đổi: có Postgres → DB-backed (**xóa nguồn sự thật kép ngay lập tức**); InMemory chỉ còn cho dev/test thuần không DB. Catalog.Tests không ảnh hưởng (dùng fake riêng) |
| **F1b bản tối giản** | ✅ | `POST /internal/holds/{holdId}/confirm` (`BookingInternalEndpoints`): validate Active/chưa hết hạn (409 nếu sai), Held→Sold và Hold→Converted trong cùng UoW transaction, idempotent tự nhiên |
| **F1 phần GA release** (Ưu tiên 1) | ✅ Đợt 2 | Bảng `inventory_bucket_holds` (entity + migration `AddInventoryBucketHolds`: partial index `Released=false` + unique `(HoldId,BucketId)` khi active + CHECK quantity>0); **pairing CTE 1 statement** trong `TryHoldGaCapacityAsync` (UPDATE tăng HeldQuantity + INSERT row cùng lúc — không thể lệch state, 1 round-trip trên hot row); sweep **CTE 3 pha** mark-released → decrement gộp theo bucket → notify gộp ShowId, `FOR UPDATE SKIP LOCKED` multi-replica safe; worker riêng `GaHoldExpiryWorker` (config tách: `Inventory:GaSweepIntervalSeconds` / `Inventory:GaSweepBatchSize`). 4 test bắt buộc đủ: expire→hoàn trả đúng + idempotent; sold-trước-hết-hạn→không trừ nhầm; 2 replica song song không double-decrement; capacity vẫn chặn khi pairing active |
| **P4 — MarkSold release bucket_hold** (phát sinh từ P1) | ✅ Đợt 2 | Gap đúng như phản biện cảnh báo: `MarkSoldAsync` giờ đánh dấu `Released=true` cho bucket_hold của hold **trong cùng SaveChanges với units** — sweep sau đó không decrement nhầm quantity đã bán; test cover cả case hold-only-GA (0 units) |
| **P2 — Khóa confirm endpoint** (song song P1) | ✅ Đợt 2 | Policy `Admin` (`RequireRole("admin")`, policy có sẵn trong Identity) thay vì authenticated chung; rate limit 2 lớp built-in `AddRateLimiter` — 20 req/phút theo actor + 120 req/giờ theo IP; audit log đủ actor+IP+holdId+kết quả ở mọi nhánh; network-level: FE nginx trả 404 `/internal/*`, compose bind backend `127.0.0.1:5000`, production ingress chặn từ ngoài VPC (ghi trong compose + docker-setup) |
| **F2 bước 2 (chọn hướng runbook)** (Ưu tiên 3) | ✅ Đợt 2 | Theo tiêu chí timeline launch sớm: `docs/runbooks/seed-map-data.md` + `scripts/seed-map-data.sample.sql` — thứ tự section→rows→seats, cách lấy CatalogVenueId, query verify, rollback, và release-note bắt buộc "TicketType seated sẽ fail tới khi nạp map data". API CRUD để lộ trình (khi đó làm luôn F2 bước 3) |
| **F2 bước 3 (cache invalidation)** | ⏳ Sau API ingest | Version column trên `map_sections` + cache key `(sectionId, version)` + TTL 60s bảo hiểm phụ — thiết kế đã ghi sẵn tại `DbSeatMapReader` |
| **Track fulfillment đầy đủ** (Ưu tiên 6) | ⏳ Thiết kế song song | ConvertHoldToOrderCommand + chốt webhook vs polling Payment (quyết định trước khi code vì ảnh hưởng thiết kế idempotency riêng) + state machine LATE_SUCCESS_REFUND_PENDING (open item #3) |

**Test sau 2 đợt thay đổi:** InventoryBooking **85/85** (+1 test F13, +4 test GA release), root API **170/172** (2 fail pre-existing), backend build 0 warning/error.

---

## 9. Kết luận (cập nhật sau đợt fix thứ hai)

Ba module tạo thành một lõi giao dịch chắc tay: các quyết định khó (all-or-nothing hold, idempotency, cross-module transaction, NOTIFY semantics) đều được giải đúng và có test concurrency trên Postgres thật bảo vệ. Sau 2 đợt fix: **đã đóng hoàn toàn F13, F3, F1 (cả seat lẫn GA release path), khóa được confirm endpoint, và có đường nạp map data bằng runbook**. Còn lại để mở public flow: API ingest MapDefinition (+ cache invalidation đi kèm — F2.2/2.3), và track fulfillment đầy đủ Payment→Order thay cho endpoint nội bộ thủ công.
