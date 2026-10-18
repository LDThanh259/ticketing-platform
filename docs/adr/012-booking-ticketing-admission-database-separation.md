# ADR 012: Điều kiện tách database Booking, Ticketing và Admission

**Status:** Proposed — chưa cho phép tách database hay bỏ FK  
**Date:** 2026-10-18  
**Related:** [ADR 010](010-backend-modular-monolith.md), [module dependency rules](../../production/backend/ModuleDependencyRules.md)

## Quyết định hiện tại

Giữ ba module trên database chung và giữ nguyên toàn bộ FK, migration và luồng runtime. Có thể nghiên cứu tách Ticketing khỏi Booking trước; **chưa chấp thuận tách Admission khỏi Ticketing**. Event bất đồng bộ không thay thế được việc khóa vé và ghi check-in trong cùng transaction khi check-in đua với thu hồi. Chỉ mở rollout sau khi chứng minh được một giao thức có cùng mức bảo vệ, đối soát dữ liệu hiện hữu và đường quay lui không mất lịch sử.

## Hiện trạng có thể kiểm chứng từ mã nguồn

| FK liên module (ON DELETE RESTRICT) | Principal / owner | Dependent / migration owner | Invariant FK thực sự bảo vệ |
|---|---|---|---|
| `FK_tickets_order_items_OrderItemId` | `order_items.Id` / Booking, `20260823121358_InitialBookingSchema` | `tickets.OrderItemId` / Ticketing, `20260927103809_InitialTicketingSchema` | Mỗi vé trỏ tới dòng order tồn tại; không xóa dòng order khi còn vé. FK **không** chứng minh order Paid, ordinal trong quantity, hay snapshot vé khớp dòng order. |
| `FK_check_ins_tickets_TicketId` | `tickets.Id` / Ticketing, `20260927103809_InitialTicketingSchema` | `check_ins.TicketId` / Admission, `20261002120000_InitialAdmissionSchema` | Mỗi check-in Accepted trỏ tới vé tồn tại; không xóa vé đã check-in. FK **không** chứng minh vé đúng show, chưa bị thu hồi hay chưa dùng lại. |
| `FK_offline_check_in_bundle_tickets_tickets_TicketId` | `tickets.Id` / Ticketing | `offline_check_in_bundle_tickets.TicketId` / Admission, `20261011003404_AddOfflineAdmissionCheckIns` | Snapshot cấp cho thiết bị offline phải trỏ tới vé tồn tại; giữ vé khi bundle còn tham chiếu. Không chứng minh vé vẫn hợp lệ tại lúc quét. |
| `FK_offline_check_in_events_tickets_TicketId` | `tickets.Id` / Ticketing | `offline_check_in_events.TicketId` / Admission, cùng migration offline | Nhật ký đồng bộ offline trỏ tới vé tồn tại; giữ vé để đối soát. Không chứng minh sự kiện được chấp nhận. |

FK trong từng module vẫn có thể giữ sau khi tách: Booking `order_items → orders`, `order_item_seat_allocations → order_items`; Ticketing `ticket_qr_issue_audits → tickets`; Admission `check_ins`/assignment/bundle/event → `gates` hoặc bundle và `offline_revoked_admissions → offline_check_in_events`. Cột `TicketId` của `offline_revoked_admissions` hiện là tham chiếu mềm, **không có FK trực tiếp** tới `tickets`.

`BootstrapPersistenceAsync` hiện migrate Identity → Auth → Notification → Media → Inventory → MapDefinition → Catalog → **Booking → Payment → Ticketing → Admission**, dưới một PostgreSQL advisory lock. Production cấm `Migrations:ApplyOnStartup=true`; migration chạy qua release step. Ticketing phải theo Booking để tạo FK `tickets → order_items`; Admission phải theo Ticketing để tạo các FK `→ tickets`. Trên DB chung, rollback schema phải đi ngược thứ tự; khi đã có vé/check-in thì giữ schema, rollback binary hoặc roll-forward, không chạy `Down` xóa lịch sử.

Ngoài FK, `TicketIssuer` đang xử lý `payment.confirmed` bằng cách đọc order Paid, khóa row `orders FOR UPDATE`, dùng ID vé xác định từ `(OrderItemId, Ordinal)` và unique `(OrderItemId, Ordinal)`; inbox và ghi vé cùng transaction. `CheckInService` dùng `ITicketStateGuard` khóa vé trong cùng transaction ghi `check_ins`, kèm unique `check_ins.TicketId` và idempotency record. Đây là các bảo đảm xuyên module **sẽ mất khi chuyển connection/DB**, dù có xóa FK hay không.

## Cơ chế cần thiết nếu tách

| Invariant cần giữ | Cơ chế đề xuất và consistency | Retry, idempotency, orphan |
|---|---|---|
| Vé chỉ phát cho item của order Paid; đúng số lượng và snapshot | Booking/Payment phát sự kiện **settlement đã xác nhận** qua transactional outbox, mang `OrderId`, item ID, quantity, allocation/snapshot, version và event ID. Ticketing xác thực hợp đồng và ghi vé + inbox atomically trong DB của mình. **Eventual consistency**: Paid có thể chưa có vé; không hiển thị là hoàn tất phát hành cho tới khi đủ vé. Giữ unique `(OrderItemId, Ordinal)` và ID xác định. Không dùng request từ client làm bằng chứng Paid. | Retry lỗi tạm thời với backoff; event trùng/đảo thứ tự phải được inbox/version xử lý; poison event vào quarantine và đối soát thủ công. So sánh Paid item/quantity với vé theo `OrderItemId`, báo thiếu/thừa/vé không có item. |
| Item/order có vé không bị xóa, lịch sử vẫn tra được | Booking cam kết **không hard-delete** item/order đã settled hoặc được phát vé; dùng retention/tombstone bền vững và một deletion barrier có xác nhận từ Ticketing nếu sau này bắt buộc xóa. Đây là chính sách nghiệp vụ cần phê duyệt, không thể thay bằng event xóa bất đồng bộ. | Quét hai chiều item↔vé theo ID, theo dõi watermark của event và độ trễ; chặn cutover nếu có orphan, không tự tạo item giả hay xóa vé để sửa số liệu. |
| Check-in/bundle/event offline chỉ tham chiếu vé có thật và đúng show | Ticketing cung cấp trạng thái vé có version; Admission chỉ ghi sau khi xác thực ticket ID, show, token version và trạng thái. Bản sao trạng thái từ event có thể phục vụ đọc/bundle nhưng **eventual consistency không đủ để quyết định Accepted**. Giữ unique `check_ins.TicketId`, ID sự kiện offline và idempotency trong Admission DB. | Retry lookup khi timeout nhưng fail closed, không ghi Accepted khi chưa xác minh; đồng bộ offline phải chống replay theo event ID và giữ toàn bộ outcome để đối soát. Quét mọi `TicketId` trong `check_ins`, bundle tickets, offline events với Ticketing; phân biệt vé bị xóa, vé chưa replicate và event pending bằng watermark. |
| Thu hồi vé và Accepted check-in không cùng thắng trong race | **Điều kiện chặn tách Admission:** thiết kế giao thức có một điểm phân xử tuyến tính cho từng ticket (ví dụ Ticketing sở hữu quyết định `Admit`/`Revoke` atomically, trả decision ID bền vững; Admission lưu check-in bằng inbox rồi xác nhận kết quả), kèm giao thức phục hồi khi quyết định đã commit nhưng ghi Admission thất bại. Phải định nghĩa rõ thời điểm Accepted có hiệu lực, timeout/unknown, mất mạng và thứ tự với refund. Chưa có thiết kế hoặc bằng chứng thực nghiệm cho giao thức này. | Retry cùng decision/request ID phải trả cùng kết quả; reconcile decision đã commit với check-in chưa ghi, không phát hai Accepted; fail closed khi không biết trạng thái. Offline vốn cho phép đồng bộ trễ: cần chính sách riêng cho vé thu hồi sau khi phát bundle và xung đột giữa thiết bị, không được tuyên bố linearizable khi offline. |

Các event và API trên là **đề xuất**, chưa tồn tại như hợp đồng triển khai. Không đặt SLA hoặc ngưỡng orphan tùy ý trước khi Product và Operations chốt tác động của việc Paid chờ vé và cửa soát vé mất kết nối.

## Rollout và rollback đề xuất (chưa được duyệt)

1. Trên bản sao dữ liệu gần production, chụp count/checksum theo khóa và quét orphan cho bốn FK; xác minh quantity, Paid, status, show, lịch sử offline; xử lý sai lệch theo nguồn sở hữu, lưu bằng chứng. Không suy diễn bản ghi principal từ dependent.
2. Thiết kế và version hợp đồng settlement, ticket state, revoke/admit; thêm outbox/inbox và đối soát ở DB chung trước. Chạy shadow consumer/read model; so kết quả với DB hiện hữu và đo lag. FK cùng transaction cũ vẫn là hàng rào trong giai đoạn này.
3. Rehearsal copy/backfill theo snapshot + change stream có watermark; quiesce hoặc dual-read có kiểm soát để bắt kịp writes, so count/checksum/orphan và thứ tự event. Migrate từng cặp phụ thuộc, trước hết Booking→Ticketing; chỉ chuyển writer một lần khi consumer bắt kịp và có runbook dừng phát hành. Không dual-write độc lập không có recovery protocol.
4. Chỉ sau khi các gate đạt mới đề xuất migration **mới** bỏ FK liên DB và thay model mapping; không sửa migration lịch sử. Đổi connection và bootstrap/release job theo owner DB; có kiểm tra migration history và cấu hình DB sạch. Tách Admission sau một quyết định riêng về race revoke/check-in và offline.
5. Trước điểm cắt, rollback binary/config về writer cũ và replay event có ID ổn định. Sau khi DB mới nhận write, **không** trỏ binary cũ vào DB cũ vì sẽ mất vé/check-in; dừng writes, giữ cả hai DB và roll-forward hoặc restore qua quy trình replay đã rehearsal. Không chạy `Down` trên dữ liệu nghiệp vụ. Cần RPO/RTO, cutover window và người quyết định dừng/tiếp tục được phê duyệt.

## Chi phí vận hành và bằng chứng bắt buộc

Tách DB tăng độ trễ phát vé và phụ thuộc mạng ở cổng; cần vận hành thêm broker/outbox lag, inbox/quarantine, replay, backup/restore đồng bộ theo watermark, cảnh báo orphan và quy trình sửa dữ liệu. Không còn FK/transaction chung để tự động phân xử lỗi; on-call phải có quyền dừng issuance/check-in khi trạng thái không chắc chắn. Giữ DB chung tránh các chi phí này trong khi chưa có yêu cầu vận hành đủ mạnh để bù lại.

Test tối thiểu trước khi chấp thuận: migration clean DB và upgrade có dữ liệu theo thứ tự mới; backfill/replay với event trùng, đảo thứ tự, crash giữa các commit; nhiều replica phát vé cùng order; concurrent revoke/check-in và timeout ở mọi điểm commit; hai máy quét cùng vé, offline replay/xung đột/thu hồi sau bundle; orphan scan hai chiều; N-1 binary trên schema mở rộng; cutover/rollback và backup/restore trên staging có dữ liệu gần thật. Chạy backend suite qua `scripts/test.ps1` (mỗi suite một process), sau đó rehearsal PostgreSQL staging; test local không thay thế gate staging.

## Quyết định còn phải thống nhất

1. Product/Finance: thời gian tối đa Paid→đủ vé, chính sách khi issuance kẹt và retention/tombstone của order/item/vé/check-in.
2. Product/Security/Ops: ngữ nghĩa check-in so với refund/revoke, đặc biệt offline; cổng fail closed trong bao lâu, ai được override và cách audit.
3. Architecture/Ops: giao thức phân xử Admit/Revoke, quyền sở hữu decision log, xử lý commit một phía, SLO/RPO/RTO, quyền cutover/rollback và cơ chế đối soát.
4. Có nhu cầu tách database thật sự đủ lớn để chịu thêm chi phí và rủi ro trên hay tiếp tục giữ modular monolith với DB chung theo ADR 010.

## Nguồn kiểm tra

- [Booking initial migration](../../production/backend/src/Modules/Ticketing.Booking/Infrastructure/Persistence/Migrations/20260823121358_InitialBookingSchema.cs), [Ticketing initial migration](../../production/backend/src/Modules/Ticketing.Ticketing/Persistence/Migrations/20260927103809_InitialTicketingSchema.cs), [Admission initial migration](../../production/backend/src/Modules/Ticketing.Admission/Persistence/Migrations/20261002120000_InitialAdmissionSchema.cs), [Admission offline migration](../../production/backend/src/Modules/Ticketing.Admission/Persistence/Migrations/20261011003404_AddOfflineAdmissionCheckIns.cs).
- [BootstrapPersistenceAsync](../../production/backend/src/Ticketing.Api/Program.cs), [TicketIssuer](../../production/backend/src/Modules/Ticketing.Ticketing/Application/TicketIssuer.cs), [CheckInService](../../production/backend/src/Modules/Ticketing.Admission/Application/CheckInService.cs).
- [Booking migration handoff](../reports/2026-09-06-van-hanh-002-booking-migration.md), [Admission migration runbook](../module-admission/04-runbook.md), [Phase 9 implementation/migration notes](../reports/2026-10-02-phase-9-ticketing-admission-implementation.md).
