# Payment — kỹ thuật

> Đây là trạng thái code thực tế trên branch `payment-001-005-phase-8` và contract mục tiêu cho Phase 8B. Không production-ready.

## Kiến trúc module

Mục tiêu kỹ thuật: Xác minh thanh toán, đối soát và hoàn tiền an toàn. Dependency chung: Đề xuất: Booking/order, Inventory/UoW, outbox; Ticketing nhận sự kiện paid.

~~~mermaid
flowchart LR
  Caller["Actor / module gọi"] --> Entry["API, UI hoặc worker Payment"]
  Entry --> UseCase["Use case theo từng feature ID"]
  UseCase --> State["Persistence / external adapter"]
  UseCase --> Dependency["Module và hạ tầng phụ thuộc"]
~~~

### Thành phần và luồng dữ liệu

| Thành phần production | Vai trò |
|---|---|
| [PaymentEndpoints.cs](../../production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs) | Create attempt, VNPAY IPN, admin exception query và refund request. |
| [PaymentDbContext.cs](../../production/backend/src/Modules/Ticketing.Payment/Persistence/PaymentDbContext.cs) | EF model cho `payment_attempts`, `payment_provider_events`, `payment_exceptions`. |
| [VnpayAdapter.cs](../../production/backend/src/Modules/Ticketing.Payment/Infrastructure/VnpayAdapter.cs) | Tạo/verify URL và chữ ký VNPAY; refund/query chưa có. |
| [PaymentReconciliationWorker.cs](../../production/backend/src/Modules/Ticketing.Payment/Infrastructure/PaymentReconciliationWorker.cs) | Chỉ expire Pending attempt quá hạn; chưa reconciliation provider. |
| [IPaymentProvider.cs](../../production/backend/src/Modules/Ticketing.Payment/Contracts/IPaymentProvider.cs) | Provider contract chung cho checkout, webhook, refund và query. |
| [PayPalAdapter.cs](../../production/backend/src/Modules/Ticketing.Payment/Infrastructure/PayPalAdapter.cs) | PayPal OAuth, Orders/Capture checkout, webhook verification, capture refund và query. |

Luồng chuẩn đi từ actor/caller qua endpoint, component hoặc worker; application/service áp quy tắc và scope; persistence/external adapter thực hiện tác dụng phụ; response hoặc event được trả/phát sau ranh giới transaction. Phần provider refund/query còn là pattern đích cho Phase 8B.

### Schema dữ liệu dùng chung

EF model hiện có 3 bảng và 3 migration Payment: `payment_attempts`, `payment_provider_events`, `payment_exceptions`. Có unique provider reference, unique provider event key, unique exception/idempotency và partial unique index chỉ một Pending attempt/order.

### Dependency và cấu hình

- Thư viện/service/module: Đề xuất: Booking/order, Inventory/UoW, outbox; Ticketing nhận sự kiện paid.
- Biến môi trường/cấu hình: `VNPay__TmnCode`, `VNPay__HashSecret`, `VNPay__BaseUrl`, `VNPay__ReturnUrl`, `VNPay__IpnUrl`; Compose map từ `VNPAY_*` trong `.env`.
- PayPal: `PayPal__ClientId`, `PayPal__ClientSecret`, `PayPal__BaseUrl`, `PayPal__WebhookId`, `PayPal__ReturnUrl`, `PayPal__CancelUrl`; chỉ đọc từ environment/secret manager.
- Secret phải đến từ secret manager hoặc environment tại runtime, không ghi trong repo/log.


## Quy ước

Envelope, Problem Details, tiền tệ, thời gian, transaction và mã lỗi chung: [Hợp đồng chung](../00-tong-quan/hop-dong-chung.md). Nghiệp vụ: [01-nghiep-vu.md](01-nghiep-vu.md). Triển khai: [03-trien-khai.md](03-trien-khai.md).

<a id="PAYMENT-001"></a>
## PAYMENT-001 — Tạo lần thanh toán VNPAY

### Ví dụ contract tĩnh

Request POST /api/payments/attempts:

~~~json
{
  "orderId": "11111111-1111-1111-1111-111111111111"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | LOCAL ACCEPTANCE - provider sandbox pending |
| HTTP/event/job | POST /api/payments/attempts |
| Auth | Đề xuất: authenticated và owner/tenant scope trừ khi đặc tả nghiệp vụ nói public. |
| Điểm vào | [PaymentModuleExtensions.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Payment/PaymentModuleExtensions.cs:1) — `Task<PaymentAttemptView> CreatePaymentAttemptAsync(Guid orderId, Guid actorId, string idempotencyKey, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `Task<PaymentAttemptView> CreatePaymentAttemptAsync(Guid orderId, Guid actorId, string idempotencyKey, CancellationToken ct)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

orderId:uuid bắt buộc; Idempotency-Key:string1..255; returnUrl lấy từ cấu hình allowlist.

### Response

201/replay200 {attemptId,orderId,status:'Pending',redirectUrl,expiresAt};400/401/404/409 ORDER_NOT_PAYABLE;502 PROVIDER_UNAVAILABLE.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác thực chủ order PendingPayment còn hạn.
2. Đọc amount/currency từ order, không nhận giá từ client.
3. Dedup actor/order/idempotencyKey.
4. Lưu attempt Pending với provider reference duy nhất.
5. Tạo URL ký theo adapter VNPAY và trả redirect URL, không đánh order Paid.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- API, schema và VNPAY adapter đã có; provider sandbox callback/refund vẫn pending.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Payment/PaymentModuleExtensions.cs`; cần trace caller/callee trong acceptance.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Tạo persistence payment_attempts, provider ref unique; timeout hữu hạn; chỉ 1 active attempt/order theo giả định MVP; tài liệu adapter cần đối chiếu contract sandbox của merchant trước tích hợp.

<a id="PAYMENT-002"></a>
## PAYMENT-002 — Nhận và xác minh IPN thanh toán

### Ví dụ contract tĩnh

Request GET /webhooks/vnpay/ipn (đề xuất, xác nhận transport với merchant contract): không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | LOCAL ACCEPTANCE - public callback pending |
| HTTP/event/job | GET /webhooks/vnpay/ipn (đề xuất, xác nhận transport với merchant contract) |
| Auth | Đề xuất: authenticated và owner/tenant scope trừ khi đặc tả nghiệp vụ nói public. |
| Điểm vào | [PaymentModuleExtensions.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Payment/PaymentModuleExtensions.cs:1) — `Task<ProviderAcknowledgement> HandleVnpayIpnAsync(IReadOnlyDictionary<string,string> query, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `Task<ProviderAcknowledgement> HandleVnpayIpnAsync(IReadOnlyDictionary<string,string> query, CancellationToken ct)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

query nguyên trạng của VNPAY, gồm merchant/ref/amount/response code/transaction reference/signature; adapter version cố định sau đối chiếu sandbox.

### Response

ACK {RspCode:string,Message:string} theo contract provider đã được kiểm chứng; domain nội bộ Accepted|Duplicate|InvalidSignature|AmountMismatch|LateSuccess. Chưa gán mã provider giả định.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Nhận raw query theo contract provider và giới hạn payload.
2. Xác minh chữ ký trước mọi state change.
3. So merchant/reference/amount/currency với attempt DB.
4. Dedup provider event bằng unique constraint.
5. Khóa order/hold, kiểm tra deadline theo DB.
6. Hợp lệ còn hạn: Paid+Sold và event phát hành vé cùng transaction; ghi receipt.
7. Commit rồi trả ACK theo provider.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Chưa có production webhook; redirect browser không đủ chứng minh thanh toán.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Payment/PaymentModuleExtensions.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

API provider không dựa cookie/CSRF; PayPal webhook gọi verify-webhook-signature trước state change; provider event unique bảo vệ replay. PayPal refund/query đã có adapter; reconciliation worker chưa gọi query.

<a id="PAYMENT-003"></a>
## PAYMENT-003 — Thanh toán đến muộn và hàng chờ hoàn tiền

### Ví dụ contract tĩnh

Request Nội bộ từ IPN; GET /api/admin/payment-exceptions:

~~~json
{
  "resourceId": "11111111-1111-1111-1111-111111111111"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |
| CONFLICT | 409 | Xung đột trạng thái | Phiên bản, trạng thái, idempotency hoặc tài nguyên cạnh tranh không cho phép |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | LOCAL ACCEPTANCE - provider refund pending |
| HTTP/event/job | Nội bộ từ IPN; GET /api/admin/payment-exceptions |
| Auth | Đề xuất: authenticated và owner/tenant scope trừ khi đặc tả nghiệp vụ nói public. |
| Điểm vào | [PaymentModuleExtensions.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Payment/PaymentModuleExtensions.cs:1) — `Task<PaymentExceptionView> HandleLateSuccessAsync(Guid attemptId, string providerTransactionId, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `Task<PaymentExceptionView> HandleLateSuccessAsync(Guid attemptId, string providerTransactionId, CancellationToken ct)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

attemptId từ lookup đã verified; providerTransactionId; dbNow.

### Response

{exceptionId,type:'LateSuccessRefundPending',amountMinor,currency:'VND'}; không trả ticket.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Khóa order/hold khi nhận success đã xác minh.
2. Nếu hold/order hết hạn hoặc inventory đã release, không mua lại inventory.
3. Ghi exception LateSuccessRefundPending với provider amount/ref.
4. Gửi thông báo vận hành có idempotency.
5. Trả ACK để provider không retry vô hạn.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Chưa có payment exception model và workflow late-success.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Payment/PaymentModuleExtensions.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Thêm payment_exceptions unique attempt/type; order giữ Expired, không phát vé; liên kết yêu cầu refund toàn phần và reconciliation; test success đúng thời điểm expiry chỉ có một nhánh thắng.

<a id="PAYMENT-004"></a>
## PAYMENT-004 — Hoàn tiền toàn phần

### Ví dụ contract tĩnh

Request POST /api/admin/payments/{id}/refunds:

~~~json
{
  "reason": "example"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | LOCAL ACCEPTANCE - provider API pending |
| HTTP/event/job | POST /api/admin/payments/{id}/refunds |
| Auth | Đề xuất: authenticated và owner/tenant scope trừ khi đặc tả nghiệp vụ nói public. |
| Điểm vào | [PaymentModuleExtensions.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Payment/PaymentModuleExtensions.cs:1) — `Task<RefundView> RequestFullRefundAsync(Guid paymentId, string reason, Guid actorId, string idempotencyKey, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `Task<RefundView> RequestFullRefundAsync(Guid paymentId, string reason, Guid actorId, string idempotencyKey, CancellationToken ct)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

reason:string1..1000; id UUID; header Idempotency-Key.

### Response

202 {refundId,status:'Pending',amountMinor,currency};400/403/404/409; state Pending|Succeeded|Failed|UnknownPendingReconciliation.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Admin có quyền và MFA nhập reason.
2. Khóa payment đã Paid hoặc late success.
3. Tạo refund Pending duy nhất, amount bằng captured chưa refunded.
4. Gọi provider bằng key bền vững ngoài DB lock.
5. Đối soát kết quả xác minh.
6. Mark Refunded, revoke ticket và audit; không tự mở lại inventory.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Chưa có production refund; chính sách tự mở inventory chưa chốt trong MVP.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Payment/PaymentModuleExtensions.cs`; cần trace caller/callee trong acceptance.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chọn mặc định không mở inventory; retry không tạo refund thứ hai; timeout chuyển UnknownPendingReconciliation thay báo thất bại chắc chắn; amount/currency server-owned.

<a id="PAYMENT-005"></a>
## PAYMENT-005 — Đối soát payment và refund

### Ví dụ contract tĩnh

Request Nội bộ worker; GET /api/admin/payments/{id}:

~~~json
{
  "resourceId": "11111111-1111-1111-1111-111111111111"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |
| NOT_FOUND | 404 | Không tìm thấy | ID không tồn tại hoặc được che bởi owner scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | PARTIAL - expiry worker only |
| HTTP/event/job | Nội bộ worker; GET /api/admin/payments/{id} |
| Auth | Đề xuất: authenticated và owner/tenant scope trừ khi đặc tả nghiệp vụ nói public. |
| Điểm vào | [PaymentModuleExtensions.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Payment/PaymentModuleExtensions.cs:1) — `Task<ReconciliationBatchResult> ReconcileAsync(int batchSize, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `Task<ReconciliationBatchResult> ReconcileAsync(int batchSize, CancellationToken ct)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

batchSize1..100; provider lookup key lưu DB.

### Response

{checked,updated,unresolved}; discrepancy gắn order/attempt/refund.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Worker chọn attempt/refund Pending hoặc Unknown quá timeout.
2. Query provider theo reference.
3. Xác minh kết quả server-server.
4. Áp cùng state transition IPN/refund, không viết trạng thái trực tiếp.
5. Ghi discrepancy và audit vận hành.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Không có reconciliation worker hoặc persistence.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Payment/PaymentModuleExtensions.cs`; cần trace caller/callee trong acceptance.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Tạo batch100 mỗi5phút là giả định khởi đầu; retry exponential tối đa5 rồi operator queue; không hoàn/phát vé bằng browser return; số lần/query timeout cấu hình.

<a id="SETTLEMENT-HELD-SOLD"></a>
## Hợp đồng `Held → Sold` khi settlement (ranh giới Payment ↔ Inventory)

Đây là phần Payment **sở hữu** trong luồng giữ vé, nên tài liệu này ghi lại dù luồng bắt đầu ở Booking.

### Mọi thay đổi trạng thái tiền đi qua một cửa duy nhất

`IPaymentSettlementService.ApplyVerifiedPaymentSuccessAsync` là **điểm vào duy nhất** được
phép đổi trạng thái tài chính. Cả ba nơi đều gọi nó, không có đường tắt nào khác:

| Nơi gọi | File |
|---|---|
| IPN webhook | `Api/PaymentEndpoints.cs` |
| Provider query (xác minh thủ công) | `Api/PaymentEndpoints.cs` |
| Reconciliation worker | `Infrastructure/PaymentReconciliationWorker.cs` |

Thêm một đường mới mà gọi thẳng `MarkSoldAsync` là phá invariant: bỏ qua dedup, bỏ qua
transition, bỏ qua outbox.

### Trình tự trong settlement thành công

1. Khoá dòng hold: `SELECT "Id" FROM "holds" WHERE "Id" = @id FOR UPDATE`.
2. Đọc hold kèm items; tách ra `seatIds` ( vé có chỗ) và `buckets` (GA, gộp theo bucket).
3. `inventory.MarkSoldAsync(hold.Id, dbNow, seatIds, buckets, ct)`.
4. `hold.Status = Converted`, `order.Status = Paid`, `order.PaidAt = dbNow`.

Bước 3 phải nằm trong **cùng transaction** với bước 4. Đó là lý do bước 1 khoá trước: nếu không
khoá, một hold có thể vừa bị sweep giải phóng vừa bị settlement bán.

### Hai điều khoá được bên trong `MarkSoldAsync`

**(a) Chuyển số là MỘT statement.** `HeldQuantity` trừ và `SoldQuantity` cộng trong cùng một
CTE (`Inventory/Application/InventoryReservationService.cs`), kèm guard `HeldQuantity >= qty`.
Không được tách thành hai lệnh update — sẽ có lúc đọc được trạng thái trung gian mà
`chk_bucket_capacity` (`Held + Sold <= SellableCapacity`) hoặc lệnh khác nhìn thấy.

**(b) `Released = true` đánh dấu NGAY, không trừ thêm lần nữa.** `HeldQuantity` ở đây được
trừ đúng một lần (ở (a)). `inventory_bucket_holds.Released` chỉ là **cờ chặn sweep trừ nhầm
lần hai**, tuyệt đối không đi kèm một phép trừ riêng. Nếu ai đó hiểu nhầm rằng cờ đó đòi hỏi
trừ thêm, sweep sau sẽ trừ lần nữa và **rò capacity vĩnh viễn** — số GA bị giữ mà không ai
giải phóng, và số đó không tự hồi phục. Đây là lý do `InventoryBucketHold` tồn tại.

### Hỏng thì phải rollback, không bán một phần

`MarkSoldAsync` ném `InvalidOperationException` / `DbUpdateException` / `NpgsqlException` khi
hold không còn sở hữu đủ inventory. Settlement bắt, `RollbackAsync`, ghi log, và trả
`InventoryUnavailable` với `Detail = "inventory_not_owned"`. Attempt vẫn ở `Pending` để retry
hoặc đưa vào manual review. Đây là hành vi **cố ý**: bán một phần sẽ tạo ra vé không khớp với
tiền đã thu.

Riêng trường hợp thanh toán đến muộn, trả về `LateSuccessRefundPending` và **không** gọi
`MarkSoldAsync` — vé đã hết giờ thì không bán, tiền phải hoàn.

### Kết quả kiểm chứng (2026-09-26)

Đã thêm `GaSettlementCounterTests` phủ 8 tình huống: GA thuần, seat + GA, retry lặp, thanh toán
đồng thời, rollback, hold hết hạn, và tương tác với sweep. **Không tái hiện được lỗi
`HeldQuantity → SoldQuantity`.** Kết luận: tài liệu cũ mô tả sai, code đúng — **không sửa code**.
Báo cáo đầy đủ: `docs/reports/2026-09-26-BACKEND-booking-buyer-ratelimit-ga.md`, mục 3.

Còn mở: chưa có test khẳng định ở **cấp DB** rằng settlement và cancel/expiry không tranh nhau
khoá dưới tải nặng.

### Ranh giới PII

`orders` nay mang buyer snapshot (`BuyerFullName`, `BuyerEmail`, `BuyerPhone`) cho đối soát và
thuế. Payment **đọc** bảng `orders` (qua `BookingDbContext`) nhưng các response của Payment —
gồm cả exception query và refund — **không được** đưa các trường đó ra ngoài. Chúng chỉ dùng
để đối soát nội bộ. Quyết định lưu giữ/xoá PII vẫn là gate mở, xem mục 5 của report trên.

## Phụ lục schema DTO/model

Không nhận diện DTO C# trực tiếp cho nhóm này; contract đề xuất nằm ở từng chức năng.
