# ADR: Thiết kế Booking & Inventory — Chống Overbooking

**Ngày:** 2026-08-23 (bản hợp nhất cuối cùng)
**Trạng thái:** Accepted (baseline để bắt đầu code)
**Phạm vi:** `Ticketing.Inventory`, `Ticketing.Booking`, `Ticketing.MapDefinition` (liên đới), realtime (liên đới)
**Tài liệu liên quan:**
- `booking-concurrency` spike (HoldService, PaymentRaceService, HoldExpiryWorker)
- "Booking consistency và chống overbooking" — baseline design 2026-08-13
- `mapdefinition-design-spec.md` — chi tiết ADR-010
- `sse-inventory-realtime-spec.md` — chi tiết ADR-011
- `implementation-spec-inventory-booking.md` — chi tiết code hóa toàn bộ ADR dưới đây

**Lịch sử thay đổi quan trọng so với các bản nháp trước:**
- ADR-003 (v1) từng đề xuất rút gọn về "chỉ GA" do hiểu sai rằng seat-level chưa từng là yêu cầu thật — **đã sửa lại**: seat-level là yêu cầu nghiệp vụ có thật (sự kiện có khu vực ghế cố định kiểu Napf), giữ nguyên `InventoryUnit`.
- Bổ sung ADR-010 (ranh giới MapDefinition/Inventory, cơ chế Instantiate qua outbox) và ADR-011 (realtime qua SSE).

---

## ADR-001: Thứ tự triển khai module

**Quyết định:** `Inventory → Booking → Payment → Ticketing → Admission`, với `MapDefinition` triển khai **song song** với Inventory (không phải trước, không phải sau — xem ADR-010 lý do).

**Lý do:** Payment/Ticketing/Admission phụ thuộc vào cơ chế giữ chỗ/trừ kho; rủi ro kỹ thuật cao nhất (concurrency, overbooking) nằm ở Inventory/Booking nên xử lý sớm; đã có spike validate sẵn cách tiếp cận.

---

## ADR-002: Nguồn sự thật là Postgres, không dùng Redis distributed lock ở giai đoạn đầu

**Quyết định:** Toàn bộ quyết định hold/sell dùng transaction Postgres (conditional UPDATE, row lock, CHECK constraint). Không thêm Redis distributed lock trong lần triển khai đầu tiên.

**Lý do:** Spike đã chứng minh Postgres đủ xử lý contention với retry có bounded backoff; Redis chỉ nên là cache, không phải nguồn quyết định quyền sở hữu ghế.

**Hệ quả:** Cần load-test (ADR checklist §16 baseline) trước khi launch sự kiện lượng truy cập cực cao, quyết định ngưỡng cần Redis reservation front-door (Open item).

---

## ADR-003 (đã sửa): Hỗ trợ cả GA và Seat-map ngay từ đầu — 2 mô hình dữ liệu riêng biệt

**Quyết định:** Một sự kiện có thể có cả khu vực GA (đứng, không phân biệt vị trí) và khu vực Seated (ghế cố định, chọn đúng ghế) cùng lúc. Một `Hold` chứa `HoldItem` trỏ tới `bucket_id` (GA) hoặc `inventory_unit_id` (Seated), có thể trộn cả 2 loại trong 1 giỏ hàng.

**Lý do:** Đây là 2 dạng sự kiện thật trong nghiệp vụ (concert GA thuần túy vs concert có khán đài ghế ngồi kiểu Napf), không phải suy diễn kỹ thuật.

**Ràng buộc bổ sung (phát hiện khi review dedupe):**
- Trùng `InventoryUnitId` trong cùng 1 request Seats → **reject**, trả lỗi `400 DUPLICATE_SEAT_IN_REQUEST` (không tự dedupe âm thầm vì đây thường là lỗi client).
- Trùng `BucketId` trong cùng 1 request GaItems → **tự động gộp** (cộng dồn `Quantity`) trước khi tạo `hold_items`.
- Validate `Quantity` theo `min/max order` đã cấu hình ở `TicketType` (Catalog) — Booking phải đọc giá trị này (qua interface in-process, xem ADR chi tiết trong Implementation Spec) trước khi gọi Inventory, không chỉ dựa vào tồn kho còn đủ hay không.

---

## ADR-004: Cơ chế locking theo loại inventory

**Quyết định:**
- **Seat (reserved):** 1 câu `UPDATE` atomic trên toàn bộ danh sách seat, điều kiện `status='AVAILABLE' OR (status='HELD' AND hold_expires_at<=@db_now)` (reclaim on-access); affected-row-count phải bằng đúng số lượng yêu cầu, thiếu thì rollback toàn bộ.
- **GA:** `SELECT ... FOR UPDATE` khóa row bucket, kiểm tra `available = sellable_capacity - sold_quantity - held_quantity` ở tầng ứng dụng, tăng `held_quantity` qua UPDATE có điều kiện + `CHECK` constraint ở DB làm lớp phòng thủ thứ hai.
- Sắp xếp `inventoryUnitIds` theo thứ tự ổn định trước khi UPDATE để giảm deadlock.

**Lý do:** Đúng theo baseline design đã duyệt và đã kiểm chứng qua spike.

---

## ADR-005: Ranh giới module Inventory vs Booking

**Quyết định:**
- **`Ticketing.Inventory`** sở hữu `inventory_units`, `inventory_buckets` — không biết về khách hàng/giỏ hàng. Expose qua `IInventoryReservationService` (in-process).
- **`Ticketing.Booking`** sở hữu `holds`, `hold_items`, `orders`, `order_items`, `idempotency_records` (scope riêng Booking).
- `orders.hold_id` có `UNIQUE constraint`.
- Payment giao tiếp với Booking qua outbox/inbox (`OrderPaid`), không đụng trực tiếp bảng `orders`.

---

## ADR-006: Transaction xuyên module dùng shared connection, không dùng saga/2PC

**Quyết định:** `Ticketing.Inventory` và `Ticketing.Booking` dùng 2 `DbContext` riêng nhưng cùng 1 Postgres database. Atomic qua `ICrossModuleUnitOfWork`: 1 `NpgsqlConnection` Scoped dùng chung, mở 1 transaction, `Enlist()` cả 2 `DbContext`. `IInventoryReservationService` không tự mở transaction — chạy trên context đã enlist sẵn từ Booking.

**Hệ quả:** `IInventoryReservationService` nhận connection/transaction context qua tham số — thỏa hiệp có chủ đích của modular monolith.

---

## ADR-007: Order kế thừa `expires_at` từ Hold, không có payment window riêng

**Quyết định:** `orders.expires_at = holds.expires_at` tại thời điểm checkout.

**Rủi ro:** Checkout gần cuối vòng đời Hold → không đủ thời gian redirect thanh toán VNPAY → tăng tỉ lệ `PAYMENT_LATE_SUCCESS`.

**Biện pháp:** Rule tầng ứng dụng — từ chối checkout nếu hold còn lại dưới ngưỡng tối thiểu (đề xuất 3 phút, cần tinh chỉnh theo số liệu thật), trả lỗi `HOLD_EXPIRING_TOO_SOON`.

---

## ADR-008: Idempotency mỗi module tự sở hữu bảng riêng theo scope

**Quyết định:** Không dùng chung 1 bảng `idempotency_records` xuyên module — mỗi module có bảng riêng, phân biệt bằng `scope`.

**Cơ chế:** `(scope, actor_id, key_hash, request_fingerprint, status, resource_id, response_status, created_at, expires_at)`. Cùng key khác fingerprint → `409 IDEMPOTENCY_KEY_REUSED`. Đang `PROCESSING` → `409/425` kèm retry hint. Retention 24h.

---

## ADR-009: Outbox cho mọi domain event, tận dụng hạ tầng sẵn có

**Quyết định:** Mọi state change quan trọng (`InventoryHeld`, `OrderCreated`, `OrderPaid`...) ghi outbox cùng transaction, dùng lại `Ticketing.Infrastructure` Outbox/Inbox pattern đã có.

---

## ADR-010: Ranh giới MapDefinition/Inventory và cơ chế Instantiate

**Quyết định (chi tiết đầy đủ tại `mapdefinition-design-spec.md`):**
- `Ticketing.MapDefinition` sở hữu dữ liệu **tĩnh**: `Venue`, `Section` (Ga|Seated), `Row`, `SeatDefinition`. Trả lời "ghế này có tồn tại không, tên gì".
- `Ticketing.Inventory` sở hữu dữ liệu **động**: `InventoryUnit`/`InventoryBucket` — snapshot trạng thái Available/Held/Sold **cho 1 show cụ thể**, sinh ra tại thời điểm publish, không tự đồng bộ ngược khi MapDefinition đổi sau đó.
- Cơ chế nối 2 module: **Phương án B** — Catalog phát outbox event `ShowPublished` (ShowId + mapping TicketTypeId↔SectionId) → Inventory có consumer (inbox dedup theo `event_id`) → gọi in-process `IMapDefinitionReader.GetSectionLayoutAsync` → tự sinh `InventoryUnit`/`InventoryBucket`.
- **Điều kiện tiên quyết chưa xác nhận:** Catalog hiện chưa chắc đã có outbox integration cho hành động submit event — cần xác nhận trước khi code, có thể phải sửa Catalog (module đã hoàn thiện).

---

## ADR-011: Realtime availability qua SSE, publisher là Inventory

**Quyết định (chi tiết đầy đủ tại `sse-inventory-realtime-spec.md`):**
- Dùng SSE (không dùng chung SignalR của Notification) — lý do mục đích khác nhau (tồn kho công khai một chiều vs thông báo cá nhân hóa).
- Publisher duy nhất: `Ticketing.Inventory`, phát qua Postgres `LISTEN/NOTIFY` (không cần thêm hạ tầng Redis/RabbitMQ cho v1).
- Bắt buộc có snapshot REST đi kèm SSE để FE tự phục hồi khi mất event (SSE là kênh best-effort, không phải nguồn sự thật).
- Yêu cầu thay đổi hạ tầng nginx (`proxy_buffering off`) — dễ bị bỏ sót, phải có trong checklist QA.

---

## Open items — cần ADR/benchmark riêng (chưa chốt)

| # | Vấn đề | Ghi chú |
|---|---|---|
| 1 | Ngưỡng chuyển từ Postgres-only sang Redis reservation front-door | Cần benchmark tải thực tế |
| 2 | GA bucket sharding khi hot-row contention cực cao | Chỉ làm khi số liệu yêu cầu |
| 3 | SLA/quy trình xử lý `LATE_SUCCESS_REFUND_PENDING` | Cần thêm trang Admin Console mới |
| 4 | Refund bình thường có mở bán lại inventory không | Mặc định: **không** |
| 5 | Ngưỡng chính xác `HOLD_EXPIRING_TOO_SOON` | Cần số liệu redirect VNPAY thực tế |
| 6 | Catalog có outbox integration cho `ShowPublished` chưa | Điều kiện tiên quyết của ADR-010, cần xác nhận trước khi code |
| 7 | Số lượng connection SSE đồng thời tối đa mỗi instance chịu được | Cần benchmark trước khi launch sự kiện hot |
| 8 | Khách chưa đăng nhập có được xem SSE tồn kho không | Quyết định sản phẩm, không phải kỹ thuật |
| 9 | Editor vẽ polygon/upload ảnh cho MapDefinition có trong scope lần này không | Ảnh hưởng lớn effort FE, cần chốt với sản phẩm |
| 10 | Sửa event đã publish rồi submit lại với capacity khác (vd GA 100 → 150) | **Tình trạng hiện tại (Phase 4):** unique index `TicketTypeId` chặn tạo bucket trùng → `ProvisionGaBucketAsync` re-read trả bucket cũ, **giữ capacity cũ**, không update. Cần quyết định nghiệp vụ: có cho phép tăng/giảm capacity sau publish không? Nếu có → cần cơ chế update bucket + xử lý đã bán/đã hold. Phát hiện ngoài kế hoạch (giống vụ Venue/VenueMapImage) |

---

## Bộ test bắt buộc trước khi coi module "hoàn thành"

- 100–1.000 request đồng thời tranh cùng 1 seat → đúng 1 hold thành công.
- GA capacity N với tổng request > N → tổng hold/sold không vượt N.
- Kill process giữa state-change và publish outbox → outbox phục hồi đúng.
- Duplicate/reorder webhook (Payment) → order/ticket không nhân đôi.
- Clock skew client không ảnh hưởng expiry (dùng `db_now`).
- Payment success đồng thời expiry worker → nhất quán theo lock/state policy.
- 2 tab trình duyệt cùng xem 1 show, xác nhận SSE đồng bộ đúng (ADR-011).
- SSE listener mất kết nối Postgres giữa chừng → reconnect tự động, không mất trạng thái vĩnh viễn nhờ snapshot REST.
