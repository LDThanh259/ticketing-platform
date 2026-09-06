# Sprint 06 — Reserved seating

**Trạng thái:** Forecast  
**Outcome:** Customer xem seat map published, chọn seat và tạo atomic reserved hold 15 phút.

## Điều kiện đầu vào

- Stable map/seat identity và map snapshot schema.
- Reserved locking benchmark/ADR accepted.
- Map Engine package baseline đạt performance/accessibility criteria.
- Show có published map fixture trước khi Map Editor production hoàn tất.

## Phạm vi dự kiến

- Inventory units cho seat + ticket type mapping.
- Published map/availability API.
- Seat viewer: LOD, legend, selection, accessible list alternative.
- Multi-seat all-or-nothing hold, conflict UX và realtime update.
- Reuse order/VNPAY/ticket pipeline.
- Concurrency/performance tests.

## Ngoài phạm vi

- Full Map Editor production.
- Seat recommendation/adjacency optimization nâng cao.

## Demo

Hai customer chọn cùng seat; đúng một hold thành công. Customer thắng hoàn tất sandbox purchase và nhận seat-specific ticket.

## Exit criteria

- Không overbooking/partial hold.
- Map 10k-seat profile đạt budget hoặc có approved mitigation.
- Accessible purchase alternative pass.
- Sprint 07 map version/publish contracts Ready.
> **Archived 2026-09-06 — superseded.** Kế hoạch/sprint hoặc PoC cũ đã được thay thế bằng 184 work package và runbook production; nội dung không còn là kế hoạch thực thi chính. Nguồn tin cậy hiện tại: [bộ tài liệu production](F:/Learn/ticketing-platform/docs/00-tong-quan/kien-truc-tong-the.md). Giữ lại để truy vết lịch sử; không dùng làm đặc tả triển khai mới.
>
