# Ticketing — nghiệp vụ

> Phạm vi: chỉ đối chiếu mã nguồn trong `production/` tại commit `ebf425424117de0351df03be4ae81bc877f469ce`. Tài liệu ngoài production chỉ là nguồn yêu cầu hoặc lịch sử. Không có build/test/runtime được chạy trong đợt audit tĩnh này.

## Mục tiêu và ranh giới

**Actor:** Khách mua vé và bộ phận hỗ trợ

**Mục tiêu:** Phát hành một vé cho mỗi admission unit đã thanh toán và quản lý QR.

**Phụ thuộc:** Đề xuất: Booking, Payment event, Inventory, Notification, Identity; Admission kiểm tra vé.

**Rủi ro chi phối:** Chưa có controller, persistence, phát hành hay QR production.

**Kết luận production-ready:** Chưa. Nhóm này còn 2 chức năng P0 và 3 chức năng chưa triển khai; phải đóng các gate trong tài liệu triển khai và gắn bằng chứng runtime hiện tại trước go-live.

## Danh mục chức năng

| ID | Chức năng | Ưu tiên | Trạng thái nguồn |
|---|---|---:|---|
| [TICKETING-001](#TICKETING-001) | Phát hành vé sau Paid | P0 | TRIỂN KHAI (evidence LOCAL — chưa staging) |
| [TICKETING-002](#TICKETING-002) | Xem vé và QR của khách | P0 | CHƯA TRIỂN KHAI |
| [TICKETING-003](#TICKETING-003) | Thu hồi vé khi refund hoặc hủy | P1 | CHƯA TRIỂN KHAI |

<a id="TICKETING-001"></a>
## TICKETING-001 — Phát hành vé sau Paid

**Trạng thái:** [TRIỂN KHAI — evidence LOCAL 2026-09-27, chưa có staging](../../reports/2026-09-27-ticketing-001-tickets-paypal-approval.md). Consumer `payment.confirmed` phát hành idempotent trên PostgreSQL thật; `GET /api/v1/me/tickets` để buyer đọc vé. Từ 2026-10-01, phần **ghi** đã có snapshot ghế D9/D10a (vé reserved mang `InventoryUnitId`/`SeatLabel`/`SectionId`/`MapVersionId`, vé GA để null) — cũng chỉ có evidence local; **phần đọc/hiển thị ghế ở check-in chưa có** (Prompt 9). Chưa đóng go-live: thiếu staging, và `payment.refunded` chưa có consumer nên **chưa thu hồi được vé**.

**User story.** Với vai trò khách mua vé và bộ phận hỗ trợ, tôi cần phát hành vé sau paid để phát hành một vé cho mỗi admission unit đã thanh toán và quản lý QR.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Nhận order.paid qua inbox.
2. Đọc order/items authoritative.
3. Với mỗi quantity tạo ticket unit ordinal.
4. Unique OrderItemId/Ordinal tránh vé trùng.
5. Lưu tickets và delivery event cùng transaction.
6. Đánh inbox đã xử lý.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Module chưa có domain/service; chưa có ticket unique keys.

**Dữ liệu vào**

orderId uuid, messageId unique; chỉ từ outbox verified Paid.

**Dữ liệu ra**

TicketView {id,orderItemId,ordinal,showId,status:'Issued'}; lỗi ORDER_NOT_PAID, INVENTORY_NOT_SOLD.

**Đối chiếu nguồn.** Production chưa có đường xử lý hoàn chỉnh. Luồng chuẩn và contract là đặc tả mục tiêu; tệp được dẫn là điểm tích hợp dự kiến hoặc mô hình nền. Nguồn chính: [TicketingModuleExtensions.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Ticketing/TicketingModuleExtensions.cs:1) — `Task<IReadOnlyList<TicketView>> IssueTicketsAsync(Guid orderId, string messageId, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="TICKETING-002"></a>
## TICKETING-002 — Xem vé và QR của khách

**Trạng thái:** [CHƯA TRIỂN KHAI].

**User story.** Với vai trò khách mua vé và bộ phận hỗ trợ, tôi cần xem vé và qr của khách để phát hành một vé cho mỗi admission unit đã thanh toán và quản lý QR.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác thực owner.
2. Lấy ticket còn quyền xem.
3. Tạo QR payload tối thiểu ticketId/showId/tokenVersion/kid/expiry.
4. Ký bằng key máy chủ; không nhúng PII.
5. Trả chi tiết và QR cho SPA; không cache public.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Chưa có tickets API hoặc QR signer.

**Dữ liệu vào**

ticketId UUID; page/pageSize1..100 cho list; actor server.

**Dữ liệu ra**

200 {ticketId,showId,status,qrToken:string,validUntil:UTC};401/404.

**Đối chiếu nguồn.** Production chưa có đường xử lý hoàn chỉnh. Luồng chuẩn và contract là đặc tả mục tiêu; tệp được dẫn là điểm tích hợp dự kiến hoặc mô hình nền. Nguồn chính: [TicketingModuleExtensions.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Ticketing/TicketingModuleExtensions.cs:1) — `Task<CustomerTicketView?> GetMyTicketAsync(Guid ticketId, Guid actorId, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="TICKETING-003"></a>
## TICKETING-003 — Thu hồi vé khi refund hoặc hủy

**Trạng thái:** [CHƯA TRIỂN KHAI].

**User story.** Với vai trò khách mua vé và bộ phận hỗ trợ, tôi cần thu hồi vé khi refund hoặc hủy để phát hành một vé cho mỗi admission unit đã thanh toán và quản lý QR.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Nhận refund-confirmed hoặc operator được quyền kèm reason.
2. Khóa ticket.
3. Nếu đã Revoked trả trạng thái cũ; nếu CheckedIn ghi exception theo policy.
4. Mark Revoked và tăng TokenVersion.
5. Audit và phát ticket.revoked để thông báo.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Chưa có revoke workflow; không thể ngăn QR sau hoàn tiền.

**Dữ liệu vào**

reason1..1000; id uuid; quyền tickets.revoke.

**Dữ liệu ra**

200 {ticketId,status:'Revoked',tokenVersion};403/404/409.

**Đối chiếu nguồn.** Production chưa có đường xử lý hoàn chỉnh. Luồng chuẩn và contract là đặc tả mục tiêu; tệp được dẫn là điểm tích hợp dự kiến hoặc mô hình nền. Nguồn chính: [TicketingModuleExtensions.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Ticketing/TicketingModuleExtensions.cs:1) — `Task<TicketView> RevokeTicketAsync(Guid ticketId, string reason, Guid actorId, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.
