# ADR: Thiết kế Booking & Inventory — Chống Overbooking

**Ngày:** 2026-08-23
**Trạng thái:** Accepted (baseline để bắt đầu code)
**Phạm vi:** `Ticketing.Inventory`, `Ticketing.Booking`
**Tài liệu tham chiếu:** `booking-concurrency` spike (HoldService, PaymentRaceService, HoldExpiryWorker), "Booking consistency và chống overbooking" (baseline design, 2026-08-13)

---

## Bối cảnh chung

Hệ thống Ticketing hiện đã hoàn thiện Identity, Catalog, Media, Notification. Năm module còn lại (Booking, Inventory, Payment, Ticketing, Admission) chỉ là placeholder, khiến luồng mua vé chưa hoạt động end-to-end. ADR này chốt các quyết định thiết kế cho 2 module đầu tiên được triển khai — **Inventory** và **Booking** — làm nền tảng cho Payment/Ticketing/Admission sau này.

---

## ADR-001: Thứ tự triển khai module

**Quyết định:** Triển khai theo thứ tự `Inventory → Booking → Payment → Ticketing → Admission`.

**Lý do:**
- Payment, Ticketing, Admission đều phụ thuộc vào việc có cơ chế giữ chỗ/trừ kho đáng tin cậy — không có ý nghĩa nếu làm trước.
- Rủi ro kỹ thuật cao nhất (concurrency, chống overbooking) nằm ở Inventory/Booking, nên xử lý sớm để validate kiến trúc trước khi các module phụ thuộc vào nó.
- Đã có spike `booking-concurrency` chứng minh được cách tiếp cận — tận dụng ngay thay vì để lâu.

**Hệ quả:** Admission có thể lùi sau MVP launch vì không chặn luồng bán vé end-to-end (có thể check-in thủ công tạm thời).

---

## ADR-002: Nguồn sự thật là Postgres, không dùng Redis distributed lock ở giai đoạn đầu

**Quyết định:** Toàn bộ quyết định hold/sell (seat, GA) dùng transaction Postgres (conditional UPDATE, row lock, CHECK constraint) làm source of truth duy nhất. Không thêm Redis distributed lock trong lần triển khai đầu tiên.

**Lý do:**
- Spike đã chứng minh Postgres đủ xử lý contention với retry có bounded backoff.
- Redis chỉ nên là cache/read-acceleration, không phải bản ghi quyết định quyền sở hữu ghế — nếu Redis down, hệ thống vẫn phải đúng.
- Thêm Redis sớm là tối ưu hóa sớm không cần thiết; chỉ cân nhắc khi benchmark thực tế cho thấy Postgres là bottleneck.

**Hệ quả:** Cần load-test theo kịch bản ADR-008 trước khi launch sự kiện có lượng truy cập cực cao, để xác nhận ngưỡng chịu tải thực tế và quyết định thời điểm cần Redis reservation front-door (xem Open Items).

---

## ADR-003: Hỗ trợ đồng thời cả GA và Seat-map ngay từ đầu, dùng mô hình Hold/HoldItem thống nhất

**Quyết định:** Một `Hold` có thể chứa cả `HoldItem` trỏ tới ghế cụ thể (`inventory_unit_id`) lẫn `HoldItem` trỏ tới bucket GA (`bucket_id`), trong cùng một request giỏ hàng.

**Lý do:** Một show thực tế có thể có cả vé VIP theo ghế và vé GA đứng cùng lúc; tách riêng 2 luồng sẽ buộc client gọi 2 API và tự xử lý rollback nếu 1 trong 2 phần thất bại.

**Hệ quả:** API `POST /api/booking/holds` phải orchestrate cả 2 loại trong cùng 1 transaction (xem ADR-005); logic seat và logic GA vẫn tách biệt ở tầng implementation nhưng cùng all-or-nothing.

---

## ADR-004: Cơ chế locking theo loại inventory

**Quyết định:**
- **Seat (reserved):** một câu `UPDATE` atomic trên toàn bộ danh sách seat, điều kiện `status='AVAILABLE' OR (status='HELD' AND hold_expires_at<=@db_now)`; xác nhận affected-row-count bằng đúng số lượng yêu cầu, nếu thiếu thì rollback toàn bộ (all-or-nothing).
- **GA:** `SELECT ... FOR UPDATE` khóa row bucket, kiểm tra `available = sellable_capacity - sold_quantity - held_quantity` ở tầng ứng dụng, tăng `held_quantity` qua UPDATE có điều kiện, đồng thời có `CHECK (held_quantity + sold_quantity <= sellable_capacity)` ở DB làm lớp phòng thủ thứ hai.
- Chuẩn hóa/sắp xếp `inventoryUnitIds` theo thứ tự ổn định trước khi UPDATE để giảm deadlock giữa các giỏ hàng tranh chấp chéo.
- Reclaim hold hết hạn xảy ra **ngay trong conditional UPDATE** (on-access), không chỉ phụ thuộc background worker.

**Lý do:** Đúng theo baseline design đã được duyệt và đã kiểm chứng qua spike.

---

## ADR-005: Ranh giới module Inventory vs Booking

**Quyết định:**
- **`Ticketing.Inventory`** sở hữu `inventory_units`, `inventory_buckets` — không biết gì về khách hàng hay giỏ hàng. Expose ra ngoài qua interface `IInventoryReservationService` (in-process, không qua HTTP) với 2 method: `TryHoldSeatsAsync`, `TryHoldGaCapacityAsync`.
- **`Ticketing.Booking`** sở hữu `holds`, `hold_items`, `orders`, `order_items`, `idempotency_records` (scope riêng của Booking). Gọi vào `IInventoryReservationService` để thực hiện phần inventory trong luồng tạo Hold.
- `orders.hold_id` có `UNIQUE constraint` — một Hold chỉ chuyển thành tối đa một Order.
- Payment **không** đụng trực tiếp bảng `orders`/`inventory_units` — giao tiếp qua outbox/inbox event (`OrderPaid` do Booking publish, Payment/Ticketing subscribe).

**Lý do:** Giữ đúng tinh thần modular monolith — module boundary rõ ràng ở compile-time, tránh lặp lại tình trạng chồng lấn trách nhiệm Booking/Payment như trong spike (nơi `PaymentRaceService` đọc/ghi trực tiếp bảng `orders`).

---

## ADR-006: Transaction xuyên module dùng shared connection, không dùng saga/2PC

**Quyết định:** `Ticketing.Inventory` và `Ticketing.Booking` dùng 2 `DbContext` riêng biệt nhưng trỏ vào cùng 1 Postgres database. Để đảm bảo atomic khi tạo Hold (ghi cả bảng Inventory lẫn Booking), dùng cơ chế:
- Đăng ký 1 `NpgsqlConnection` **Scoped** trong DI, dùng chung cho request.
- `ICrossModuleUnitOfWork` (đặt tại `Ticketing.Infrastructure`) mở transaction trên connection này, `Enlist()` cả 2 `DbContext` qua `Database.UseTransaction(...)`.
- `IInventoryReservationService` không tự mở transaction riêng — chạy trên context đã được enlist sẵn từ Booking (bên gọi).
- Commit/rollback được điều phối tập trung tại 1 orchestrator (`HoldCreationHandler` trong Booking).

**Lý do:** Vì cả 2 module dùng chung 1 database vật lý, không cần distributed transaction/saga cho riêng bước Hold — chỉ cần với việc thông báo ra ngoài phạm vi 1 request (outbox).

**Hệ quả:** `IInventoryReservationService` không hoàn toàn "đóng gói" theo nghĩa thuần túy (method signature cần nhận connection/transaction context) — đây là thỏa hiệp có chủ đích của modular monolith, khác với microservices thật.

---

## ADR-007: Order kế thừa `expires_at` từ Hold, không có payment window riêng

**Quyết định:** `orders.expires_at = holds.expires_at` tại thời điểm checkout — không kéo dài thời gian giữ chỗ khi chuyển Hold → Order.

**Lý do:** Đơn giản hóa mô hình dữ liệu và logic expiry worker (chỉ cần theo dõi 1 mốc thời gian).

**Rủi ro đi kèm:** Nếu checkout xảy ra gần cuối vòng đời Hold (ví dụ phút 14/15 của hold 15 phút), khách có thể không đủ thời gian hoàn tất redirect thanh toán VNPAY, dẫn tới tỉ lệ `PAYMENT_LATE_SUCCESS` cao hơn dự kiến.

**Biện pháp giảm thiểu:** Thêm rule tầng ứng dụng (Booking) — từ chối checkout nếu hold còn lại dưới ngưỡng tối thiểu (đề xuất 3 phút), trả lỗi `HOLD_EXPIRING_TOO_SOON`, yêu cầu client tạo hold mới. Ngưỡng cụ thể cần tinh chỉnh sau khi có số liệu thực tế về thời gian redirect trung bình của VNPAY.

---

## ADR-008: Idempotency mỗi module tự sở hữu bảng riêng theo scope

**Quyết định:** Không dùng chung 1 bảng `idempotency_records` xuyên module. Mỗi module (Booking, Payment sau này...) có bảng riêng, phân biệt bằng `scope` (`holds:reserved`, `holds:ga`, `orders:checkout`...).

**Lý do:** Tránh coupling ngược — nếu dùng chung bảng, Payment sẽ phải phụ thuộc schema của Booking.

**Cơ chế:** Record gồm `(scope, actor_id, key_hash, request_fingerprint, status, resource_id, response_status, created_at, expires_at)`. Cùng key + khác fingerprint → `409 IDEMPOTENCY_KEY_REUSED`. Đang `PROCESSING` → trả `409/425` kèm retry hint. Retention dài hơn retry window nghiệp vụ (đề xuất 24h, theo spike).

---

## ADR-009: Outbox cho mọi domain event, tận dụng hạ tầng sẵn có

**Quyết định:** Mọi state change quan trọng (`InventoryHeld`, `OrderCreated`, sau này `OrderPaid`) ghi outbox **cùng transaction** với state change, dùng lại `Ticketing.Infrastructure` Outbox/Inbox pattern đã có (đăng ký kiểu tương tự `OutboxWorker` hiện hữu).

**Lý do:** Đảm bảo publisher gửi at-least-once mà không cần dual-write DB+MQ không có recovery; consumer (Notification, Ticketing sau này) idempotent qua inbox.

---

## Open items — cần ADR/benchmark riêng trước khi quyết định (chưa chốt trong lần này)

| # | Vấn đề | Ghi chú |
|---|---|---|
| 1 | Ngưỡng chuyển từ Postgres-only sang Redis reservation front-door | Cần benchmark tải thực tế trước |
| 2 | GA bucket sharding khi 1 bucket có hot-row contention cực cao | Chỉ làm khi số liệu yêu cầu |
| 3 | SSE hay WebSocket cho realtime availability (§11 baseline) | Chưa cấp thiết cho MVP, có thể để UI poll tạm thời |
| 4 | SLA/quy trình xử lý `LATE_SUCCESS_REFUND_PENDING` | Cần thêm trang Admin Console mới để xử lý hoàn tiền thủ công — hiện chưa có trong 15 trang admin đã liệt kê |
| 5 | Refund bình thường có mở bán lại inventory hay không | Mặc định hiện tại: **không** (theo baseline) |
| 6 | Ngưỡng tối thiểu cho rule `HOLD_EXPIRING_TOO_SOON` (ADR-007) | Cần số liệu thời gian redirect VNPAY thực tế |

---

## Bộ test bắt buộc trước khi coi module "hoàn thành" (theo baseline §16)

- 100–1.000 request đồng thời tranh cùng 1 seat → đúng 1 hold thành công.
- GA capacity N với tổng request > N → tổng hold/sold không vượt N.
- Kill process ở mọi điểm giữa state-change và publish outbox → outbox phục hồi đúng.
- Duplicate/reorder webhook (khi có Payment) → order/ticket không nhân đôi.
- Clock skew ở client không ảnh hưởng expiry (dùng `db_now`, không dùng giờ client).
- Payment success đồng thời với expiry worker chạy → kết quả nhất quán theo lock/state policy, không mất tiền/vé âm thầm.
> **Archived 2026-09-06 — superseded.** Thiết kế mục tiêu cũ đã được đối chiếu và thay thế bằng tài liệu production có truy vết theo chức năng. Nguồn tin cậy hiện tại: [bộ tài liệu production](F:/Learn/ticketing-platform/docs/00-tong-quan/kien-truc-tong-the.md). Giữ lại để truy vết lịch sử; không dùng làm đặc tả triển khai mới.
>
