# Payment — nghiệp vụ

> Phạm vi: implementation evidence local trên branch `payment-001-005-phase-8`, chưa phải staging/provider evidence.

## Mục tiêu và ranh giới

**Actor:** Khách mua vé, VNPAY và quản trị viên

**Mục tiêu:** Xác minh thanh toán, đối soát và hoàn tiền an toàn.

**Phụ thuộc:** Đề xuất: Booking/order, Inventory/UoW, outbox; Ticketing nhận sự kiện paid.

**Rủi ro chi phối:** Provider sandbox, refund API thật và reconciliation query chưa được chứng minh.

**Kết luận production-ready:** Không production-ready. Đây là **IMPLEMENTATION EVIDENCE / LOCAL PARTIAL**; còn provider sandbox, webhook public, refund, reconciliation và rollback/staging gates.

## Danh mục chức năng

| ID | Chức năng | Ưu tiên | Trạng thái nguồn |
|---|---|---:|---|
| [PAYMENT-001](#PAYMENT-001) | Tạo lần thanh toán VNPAY | P0 | IMPLEMENTATION EVIDENCE / LOCAL PARTIAL |
| [PAYMENT-002](#PAYMENT-002) | Nhận và xác minh IPN thanh toán | P0 | IMPLEMENTATION EVIDENCE / LOCAL PARTIAL |
| [PAYMENT-003](#PAYMENT-003) | Thanh toán đến muộn và hàng chờ hoàn tiền | P0 | IMPLEMENTATION EVIDENCE / LOCAL PARTIAL |
| [PAYMENT-004](#PAYMENT-004) | Hoàn tiền toàn phần | P0 | IMPLEMENTATION EVIDENCE / LOCAL PARTIAL |
| [PAYMENT-005](#PAYMENT-005) | Đối soát payment và refund | P1 | PARTIAL / PROVIDER RECONCILIATION PENDING |

<a id="PAYMENT-001"></a>
## PAYMENT-001 — Tạo lần thanh toán VNPAY

**Trạng thái:** [LOCAL ACCEPTANCE]. API và schema đã có; cần sandbox provider smoke trước khi đóng.

**User story.** Với vai trò khách mua vé, vnpay và quản trị viên, tôi cần tạo lần thanh toán vnpay để xác minh thanh toán, đối soát và hoàn tiền an toàn.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác thực chủ order PendingPayment còn hạn.
2. Đọc amount/currency từ order, không nhận giá từ client.
3. Dedup actor/order/idempotencyKey.
4. Lưu attempt Pending với provider reference duy nhất.
5. Tạo URL ký theo adapter VNPAY và trả redirect URL, không đánh order Paid.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- API và cấu hình provider local đã có; merchant sandbox production credentials/callback vẫn cần nghiệm thu riêng.

**Dữ liệu vào**

orderId:uuid bắt buộc; Idempotency-Key:string1..255; returnUrl lấy từ cấu hình allowlist.

**Dữ liệu ra**

201/replay200 {attemptId,orderId,status:'Pending',redirectUrl,expiresAt};400/401/404/409 ORDER_NOT_PAYABLE;502 PROVIDER_UNAVAILABLE.

**Đối chiếu nguồn.** Code hiện có `POST /api/payments/attempts`, lưu attempt và trả URL VNPAY ký; amount lấy từ order. Chưa có provider sandbox evidence.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="PAYMENT-002"></a>
## PAYMENT-002 — Nhận và xác minh IPN thanh toán

**Trạng thái:** [LOCAL ACCEPTANCE]. Chữ ký, amount/reference và replay đã có; callback public tunnel chưa chạy.

**User story.** Với vai trò khách mua vé, vnpay và quản trị viên, tôi cần nhận và xác minh ipn thanh toán để xác minh thanh toán, đối soát và hoàn tiền an toàn.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Nhận raw query theo contract provider và giới hạn payload.
2. Xác minh chữ ký trước mọi state change.
3. So merchant/reference/amount/currency với attempt DB.
4. Dedup provider event bằng unique constraint.
5. Khóa order/hold, kiểm tra deadline theo DB.
6. Hợp lệ còn hạn: Paid+Sold và event phát hành vé cùng transaction; ghi receipt.
7. Commit rồi trả ACK theo provider.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Chưa có production webhook; redirect browser không đủ chứng minh thanh toán.

**Dữ liệu vào**

query nguyên trạng của VNPAY, gồm merchant/ref/amount/response code/transaction reference/signature; adapter version cố định sau đối chiếu sandbox.

**Dữ liệu ra**

ACK {RspCode:string,Message:string} theo contract provider đã được kiểm chứng; domain nội bộ Accepted|Duplicate|InvalidSignature|AmountMismatch|LateSuccess. Chưa gán mã provider giả định.

**Đối chiếu nguồn.** Code hiện có `GET/POST /api/payments/webhooks/vnpay/ipn`, kiểm tra chữ ký/merchant/reference/amount/currency, reserve provider event unique và xử lý idempotent trong CrossModuleUnitOfWork. Chưa có public tunnel/provider callback evidence.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="PAYMENT-003"></a>
## PAYMENT-003 — Thanh toán đến muộn và hàng chờ hoàn tiền

**Trạng thái:** [LOCAL ACCEPTANCE]. Late success được giữ ở hàng chờ refund/reconciliation, không phát vé.

**User story.** Với vai trò khách mua vé, vnpay và quản trị viên, tôi cần thanh toán đến muộn và hàng chờ hoàn tiền để xác minh thanh toán, đối soát và hoàn tiền an toàn.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Khóa order/hold khi nhận success đã xác minh.
2. Nếu hold/order hết hạn hoặc inventory đã release, không mua lại inventory.
3. Ghi exception LateSuccessRefundPending với provider amount/ref.
4. Gửi thông báo vận hành có idempotency.
5. Trả ACK để provider không retry vô hạn.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Chưa có payment exception model và workflow late-success.

**Dữ liệu vào**

attemptId từ lookup đã verified; providerTransactionId; dbNow.

**Dữ liệu ra**

{exceptionId,type:'LateSuccessRefundPending',amountMinor,currency:'VND'}; không trả ticket.

**Đối chiếu nguồn.** IPN đã tạo `LateSuccessRefundPending`, chuyển attempt/order sang trạng thái chờ xử lý và ghi outbox; không phát vé/không MarkSold. Refund provider chưa được gọi.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="PAYMENT-004"></a>
## PAYMENT-004 — Hoàn tiền toàn phần

**Trạng thái:** Endpoint gọi provider và chỉ xác nhận refund khi kết quả provider được xác minh; test HTTP dùng provider giả, chưa có evidence sandbox/staging trong finding này.

**User story.** Với vai trò khách mua vé, vnpay và quản trị viên, tôi cần hoàn tiền toàn phần để xác minh thanh toán, đối soát và hoàn tiền an toàn.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Admin có quyền và MFA nhập reason.
2. Khóa payment đã Paid hoặc late success.
3. Tạo refund Pending duy nhất với toàn bộ `PaymentAttempt.AmountMinor` của attempt.
4. Gọi provider bằng key bền vững ngoài DB lock.
5. Đối soát kết quả xác minh.
6. Mark Refunded, revoke ticket và audit; không tự mở lại inventory.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- API không nhận amount tùy chọn và chỉ hoàn toàn bộ `AmountMinor` của một attempt; partial refund chưa được hỗ trợ.
- Nếu order có vé đã check-in, mặc định từ chối refund. Admin chỉ đi tiếp khi gửi `OverrideCheckedIn` cùng `OverrideReason`; hệ thống ghi audit override. Đây là guard hiện hành, không phải quyết định policy cho mọi trường hợp refund sau check-in.
- Chính sách mở lại inventory sau refund chưa được owner chốt; không diễn giải code hiện tại thành quyết định sản phẩm.

**Dữ liệu vào**

reason:string1..1000; id UUID; header Idempotency-Key.

**Dữ liệu ra**

202 {refundId,status:'Pending',amountMinor,currency};400/403/404/409; state Pending|Succeeded|Failed|UnknownPendingReconciliation.

**Đối chiếu nguồn.** Code hiện có `POST /api/admin/payments/{id}/refunds`, MFA/admin authorization, reason/idempotency và `RefundPendingProviderConfirmation`; provider request dùng toàn bộ `PaymentAttempt.AmountMinor`, còn kết quả chỉ thành `Refunded` sau khi đối soát số tiền và currency.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="PAYMENT-005"></a>
## PAYMENT-005 — Đối soát payment và refund

**Trạng thái:** [PARTIAL - EXPIRY WORKER]. Worker expire pending; queryDR/refund-status reconciliation còn chờ provider sandbox.

**User story.** Với vai trò khách mua vé, vnpay và quản trị viên, tôi cần đối soát payment và refund để xác minh thanh toán, đối soát và hoàn tiền an toàn.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Worker chọn attempt/refund Pending hoặc Unknown quá timeout.
2. Query provider theo reference.
3. Xác minh kết quả server-server.
4. Áp cùng state transition IPN/refund, không viết trạng thái trực tiếp.
5. Ghi discrepancy và audit vận hành.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Không có reconciliation worker hoặc persistence.

**Dữ liệu vào**

batchSize1..100; provider lookup key lưu DB.

**Dữ liệu ra**

{checked,updated,unresolved}; discrepancy gắn order/attempt/refund.

**Đối chiếu nguồn.** `PaymentReconciliationWorker` hiện chỉ expire các Pending attempt quá hạn mỗi phút; chưa query provider, refund status hay persistence discrepancy.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.
