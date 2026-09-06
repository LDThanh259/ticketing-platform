# Payment — nghiệp vụ

> Phạm vi: chỉ đối chiếu mã nguồn trong `production/` tại commit `ebf425424117de0351df03be4ae81bc877f469ce`. Tài liệu ngoài production chỉ là nguồn yêu cầu hoặc lịch sử. Không có build/test/runtime được chạy trong đợt audit tĩnh này.

## Mục tiêu và ranh giới

**Actor:** Khách mua vé, VNPAY và quản trị viên

**Mục tiêu:** Xác minh thanh toán, đối soát và hoàn tiền an toàn.

**Phụ thuộc:** Đề xuất: Booking/order, Inventory/UoW, outbox; Ticketing nhận sự kiện paid.

**Rủi ro chi phối:** Module production chỉ là placeholder; spike chữ ký chưa phải payment workflow.

**Kết luận production-ready:** Chưa. Nhóm này còn 4 chức năng P0 và 5 chức năng chưa triển khai; phải đóng các gate trong tài liệu triển khai và gắn bằng chứng runtime hiện tại trước go-live.

## Danh mục chức năng

| ID | Chức năng | Ưu tiên | Trạng thái nguồn |
|---|---|---:|---|
| [PAYMENT-001](#PAYMENT-001) | Tạo lần thanh toán VNPAY | P0 | CHƯA TRIỂN KHAI |
| [PAYMENT-002](#PAYMENT-002) | Nhận và xác minh IPN thanh toán | P0 | CHƯA TRIỂN KHAI |
| [PAYMENT-003](#PAYMENT-003) | Thanh toán đến muộn và hàng chờ hoàn tiền | P0 | CHƯA TRIỂN KHAI |
| [PAYMENT-004](#PAYMENT-004) | Hoàn tiền toàn phần | P0 | CHƯA TRIỂN KHAI |
| [PAYMENT-005](#PAYMENT-005) | Đối soát payment và refund | P1 | CHƯA TRIỂN KHAI |

<a id="PAYMENT-001"></a>
## PAYMENT-001 — Tạo lần thanh toán VNPAY

**Trạng thái:** [CHƯA TRIỂN KHAI].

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
- AddPaymentModule chỉ trả services; chưa có attempt/API hoặc config provider production.

**Dữ liệu vào**

orderId:uuid bắt buộc; Idempotency-Key:string1..255; returnUrl lấy từ cấu hình allowlist.

**Dữ liệu ra**

201/replay200 {attemptId,orderId,status:'Pending',redirectUrl,expiresAt};400/401/404/409 ORDER_NOT_PAYABLE;502 PROVIDER_UNAVAILABLE.

**Đối chiếu nguồn.** Production chưa có đường xử lý hoàn chỉnh. Luồng chuẩn và contract là đặc tả mục tiêu; tệp được dẫn là điểm tích hợp dự kiến hoặc mô hình nền. Nguồn chính: [PaymentModuleExtensions.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Payment/PaymentModuleExtensions.cs:1) — `Task<PaymentAttemptView> CreatePaymentAttemptAsync(Guid orderId, Guid actorId, string idempotencyKey, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="PAYMENT-002"></a>
## PAYMENT-002 — Nhận và xác minh IPN thanh toán

**Trạng thái:** [CHƯA TRIỂN KHAI].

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

**Đối chiếu nguồn.** Production chưa có đường xử lý hoàn chỉnh. Luồng chuẩn và contract là đặc tả mục tiêu; tệp được dẫn là điểm tích hợp dự kiến hoặc mô hình nền. Nguồn chính: [PaymentModuleExtensions.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Payment/PaymentModuleExtensions.cs:1) — `Task<ProviderAcknowledgement> HandleVnpayIpnAsync(IReadOnlyDictionary<string,string> query, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="PAYMENT-003"></a>
## PAYMENT-003 — Thanh toán đến muộn và hàng chờ hoàn tiền

**Trạng thái:** [CHƯA TRIỂN KHAI].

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

**Đối chiếu nguồn.** Production chưa có đường xử lý hoàn chỉnh. Luồng chuẩn và contract là đặc tả mục tiêu; tệp được dẫn là điểm tích hợp dự kiến hoặc mô hình nền. Nguồn chính: [PaymentModuleExtensions.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Payment/PaymentModuleExtensions.cs:1) — `Task<PaymentExceptionView> HandleLateSuccessAsync(Guid attemptId, string providerTransactionId, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="PAYMENT-004"></a>
## PAYMENT-004 — Hoàn tiền toàn phần

**Trạng thái:** [CHƯA TRIỂN KHAI].

**User story.** Với vai trò khách mua vé, vnpay và quản trị viên, tôi cần hoàn tiền toàn phần để xác minh thanh toán, đối soát và hoàn tiền an toàn.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Admin có quyền và MFA nhập reason.
2. Khóa payment đã Paid hoặc late success.
3. Tạo refund Pending duy nhất, amount bằng captured chưa refunded.
4. Gọi provider bằng key bền vững ngoài DB lock.
5. Đối soát kết quả xác minh.
6. Mark Refunded, revoke ticket và audit; không tự mở lại inventory.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Chưa có production refund; chính sách tự mở inventory chưa chốt trong MVP.

**Dữ liệu vào**

reason:string1..1000; id UUID; header Idempotency-Key.

**Dữ liệu ra**

202 {refundId,status:'Pending',amountMinor,currency};400/403/404/409; state Pending|Succeeded|Failed|UnknownPendingReconciliation.

**Đối chiếu nguồn.** Production chưa có đường xử lý hoàn chỉnh. Luồng chuẩn và contract là đặc tả mục tiêu; tệp được dẫn là điểm tích hợp dự kiến hoặc mô hình nền. Nguồn chính: [PaymentModuleExtensions.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Payment/PaymentModuleExtensions.cs:1) — `Task<RefundView> RequestFullRefundAsync(Guid paymentId, string reason, Guid actorId, string idempotencyKey, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="PAYMENT-005"></a>
## PAYMENT-005 — Đối soát payment và refund

**Trạng thái:** [CHƯA TRIỂN KHAI].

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

**Đối chiếu nguồn.** Production chưa có đường xử lý hoàn chỉnh. Luồng chuẩn và contract là đặc tả mục tiêu; tệp được dẫn là điểm tích hợp dự kiến hoặc mô hình nền. Nguồn chính: [PaymentModuleExtensions.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Payment/PaymentModuleExtensions.cs:1) — `Task<ReconciliationBatchResult> ReconcileAsync(int batchSize, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.
