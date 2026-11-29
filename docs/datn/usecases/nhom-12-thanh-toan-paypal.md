# Đặc tả backend — Nhóm 12: Thanh toán và xác nhận từ cổng

Tài liệu thuộc gói đặc tả use case cốt lõi của báo cáo ĐATN. Danh mục UC chuẩn:
[10-core-usecase-catalog.md](../10-core-usecase-catalog.md). Chỉ dùng sequence có sẵn, không vẽ lại.

Phạm vi: 3 UC cốt lõi của nhóm 12 — tạo checkout PayPal (UC12-03), yêu cầu capture (UC12-04),
tiếp nhận và xác minh webhook (UC12-05). Luồng xem kết quả trở về từ cổng dùng lại
`GET /api/booking/orders/{id}` và được xem là bước đọc lại của UC11-05.

## 0. Phạm vi provider (đã xác minh)

**Provider thuộc phạm vi MVP là PayPal. VNPay KHÔNG hoạt động.**

Bằng chứng:

| Nguồn | Nội dung |
|---|---|
| `production/backend/src/Ticketing.Api/appsettings.json:158-160` | `"Vnpay": { "Enabled": false }` |
| `production/docker-compose.yml:330` | `Payment__Vnpay__Enabled: ${PAYMENT_VNPAY_ENABLED:-false}` — mặc định `false`, và `.env` không đặt biến này |
| `PaymentEndpoints.cs:43-47` | Hai route VNPay (`POST /api/payments/attempts`, `/api/payments/webhooks/vnpay/ipn`) chỉ được map **bên trong** khối `if (configuration.GetValue<bool>("Payment:Vnpay:Enabled", false))` |
| Chạy thật trên stack đang chạy | `POST /api/payments/webhooks/vnpay/ipn` → **404**. Route này được miễn CSRF (`CsrfMiddleware.cs:72`) nên 404 phản ánh đúng routing, không phải middleware chặn |

Vì vậy tài liệu này **không** mô tả VNPay như một provider đang hoạt động, và không có UC nào
trong nhóm 12 thuộc về VNPay. `VnpayAdapter` và `CreateAttempt` vẫn tồn tại trong mã nhưng
không được nạp tuyến khi cấu hình hiện tại.

**PayPal không hỗ trợ VND.** `PayPalAdapter.Supported` chỉ nhận các tiền tệ trong
`CurrencyCatalog.Supported` có `MinorUnitDigits == 2`; `SupportsCurrency` kiểm tra tập này.
Comment trong `PayPalAdapter.cs:33-52` ghi rõ sandbox trả `422 CURRENCY_NOT_SUPPORTED` cho VND.
Hệ quả: đơn VND bị chặn ở `409 currency_not_supported` **trước khi** tạo attempt (xem UC12-03).

Cấu hình PayPal hiện dùng (từ `production/.env` + `docker-compose.yml:316-321`):
`PayPal__ClientId`, `PayPal__ClientSecret`, `PayPal__BaseUrl` (sandbox),
`PayPal__WebhookId`, `PayPal__ReturnUrl`, `PayPal__CancelUrl`.
`appsettings.json:155-157` đặt `Payment:PayPal:WebhookRateLimitPerMinute = 120`.

## Sơ đồ use case của nhóm

![Use case diagram nhóm 12 — Thanh toán và xác nhận từ cổng](uc-12-1-thanh-toan-paypal.png)

*Nguồn: trang `12.1 · Thanh toán và xác nhận từ cổng` (trang 18/42) trong [uc-full-he-thong.drawio](../../diagrams/usecase/uc-full-he-thong.drawio).*

---

## UC12-03 — Tạo checkout PayPal

### 1. Tóm tắt chức năng

Use case tạo một attempt thanh toán PayPal cho một đơn đang chờ thanh toán và trả về đường dẫn approval để người mua tiếp tục trên cổng. Hệ thống xác thực actor, đọc một mốc thời gian duy nhất từ database, kiểm tra idempotency theo `(actor, order, key)`, bảo đảm mỗi đơn chỉ có tối đa một attempt chưa kết thúc, và chặn sớm nếu đơn không còn thanh toán được hoặc tiền tệ không được PayPal hỗ trợ. Việc gọi PayPal được tách khỏi phần ghi attempt: attempt được commit trước, sau đó mới khởi tạo checkout.

### 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC12-03 |
| Tên | Tạo checkout PayPal |
| Mô tả | Tạo mới hoặc khôi phục attempt PayPal cho đơn của actor, khởi tạo checkout phía PayPal và trả về `redirectUrl` để chuyển hướng người mua. |
| Tác nhân | Người mua vé, PayPal |
| Mức độ ưu tiên | Cao |
| Tiền điều kiện | Người dùng đã đăng nhập. Đơn tồn tại và thuộc actor, đang `PendingPayment`, còn hạn, còn hơn 3 phút, `BuyerTotalMinor > 0`, tiền tệ nằm trong tập PayPal hỗ trợ. Chưa có attempt nào ở trạng thái chưa kết thúc. |
| Hậu điều kiện | Tạo mới `payment_attempts` (status `Pending`) kèm `provider_fee_records` (status `Unknown`); sau đó lưu `ProviderReference` và `ProviderApprovalUrl` vào attempt. Không đổi trạng thái đơn. |
| Luồng chính | 1. Kiểm tra provider đang đăng ký là `PayPal`, ngược lại 503.<br>2. Yêu cầu actor; thiếu → 401.<br>3. Kiểm tra `Idempotency-Key` dài 1..255.<br>4. Đọc body `{ orderId }`; thiếu → 400 `order_id_required`.<br>5. Đọc một mốc `now` duy nhất từ database.<br>6. Tra attempt theo `(ActorId, OrderId, IdempotencyKey)`.<br>7. Nếu có: kiểm tra provider mismatch, trạng thái `UnknownPendingReconciliation`, hoặc đi tiếp vào `EnsurePayPalCheckoutAsync` với `created = false`.<br>8. Đọc snapshot đơn của actor; không có → 404.<br>9. Nếu đơn đã có attempt `UnknownPendingReconciliation` → 409 `payment_pending_reconciliation`.<br>10. Kiểm tra `IsPendingPayment` và `ExpiresAt > now` → 409 `order_not_payable`.<br>11. Kiểm tra còn hơn 3 phút → `HoldExpiring`.<br>12. Kiểm tra `BuyerTotalMinor > 0` → 409 `payment_amount_not_positive`.<br>13. Kiểm tra `provider.SupportsCurrency(order.Currency)` → 409 `currency_not_supported`.<br>14. Nếu đã có attempt `Pending` của cùng actor + PayPal còn hạn → khôi phục attempt đó.<br>15. Mọi trường hợp còn lại có attempt `Pending` → 409 `payment_attempt_active`.<br>16. Tạo attempt mới và một `provider_fee_records` (status `Unknown`), lưu.<br>17. Nếu insert thua do race → đọc lại attempt theo key/pending và xử lý như bước 6–15.<br>18. Gọi `EnsurePayPalCheckoutAsync(created = true)`. |
| Luồng thay thế | A1. Cùng key, cùng `(actor, order)`, đã có attempt: trả lại đúng checkout đã lưu (200), không gọi PayPal.<br>A2. Key đã dùng cho provider khác: 409 `idempotency_key_provider_mismatch` kèm `retryWithNewIdempotencyKey = true`.<br>A3. Attempt đã có `ProviderApprovalUrl`: trả về URL đó, không gọi PayPal.<br>A4. Attempt đã hết hạn/đã Paid/đã Refunded: 200 với `redirectUrl = null`.<br>A5. Attempt còn hạn nhưng chưa có URL và chưa có `ProviderRequestId`: 409 `approval_url_unavailable`.<br>A6. Gọi PayPal lỗi mạng/timeout/JSON sai: giữ nguyên attempt `Pending` + `ProviderRequestId`, ghi `ReconciliationNote = "checkout_creation_outcome_unknown"`, trả 502.<br>A7. Đơn đã đổi sau khi tạo attempt: `RecheckPayableOrderAsync` sai → 409 `order_not_payable`, không huỷ attempt (để reconciliation xử lý). |
| Luồng ngoại lệ | E1. Provider không phải PayPal → 503.<br>E2. Chưa đăng nhập → 401.<br>E3. `Idempotency-Key` dài 0 hoặc > 255 → 400 `invalid_idempotency_key`.<br>E4. Body không có `orderId` → 400 `order_id_required`.<br>E5. Đơn không tồn tại/không thuộc actor → 404.<br>E6. Đơn không `PendingPayment`, đã quá hạn, còn dưới 3 phút, hoặc tổng tiền ≤ 0 → 409 tương ứng.<br>E7. Tiền tệ không được PayPal hỗ trợ → 409 `currency_not_supported`.<br>E8. Đã có attempt chưa kết thúc → 409 `payment_attempt_active`.<br>E9. Có attempt `UnknownPendingReconciliation` → 409 `payment_pending_reconciliation`.<br>E10. PayPal từ chối tạo checkout → 502 kèm `ReconciliationNote`. |
| Quy tắc nghiệp vụ | R1. Mỗi đơn có tối đa một attempt `Pending` hoặc `UnknownPendingReconciliation`, do UNIQUE `IX_payment_attempts_OrderId_Unresolved` bảo đảm.<br>R2. Mỗi đơn có tối đa một attempt `Paid`, do UNIQUE `IX_payment_attempts_OrderId_Paid` bảo đảm.<br>R3. `Idempotency-Key` là UNIQUE theo `(ActorId, OrderId, IdempotencyKey)` và không phân biệt provider — một key chỉ dùng được cho một provider.<br>R4. `ProviderReference` khởi tạo là `TP{guid:N}` và giữ ổn định cho tới khi lưu được cả PayPal order id lẫn approval URL.<br>R5. `ProviderRequestId = checkout-{attemptId:N}` được dùng làm `PayPal-Request-Id`, nên retry sau khi mất response trả về cùng một order phía PayPal.<br>R6. Số tiền và tiền tệ của attempt chụp từ đơn; attempt không tự suy diễn giá.<br>R7. Không có bước nào ở use case này đánh dấu đơn `Paid`; việc đó chỉ xảy ra ở UC12-05 qua settlement đã xác minh.<br>R8. `MinimumAttemptRemaining = 3 phút`: nếu đơn còn ít hơn 3 phút thì không tạo attempt mới.<br>R9. Say `ExpiresAt` của attempt kế thừa `order.ExpiresAt`, không tự đặt hạn mới. |
| Yêu cầu phi chức năng | P1. Yêu cầu đăng nhập.<br>P2. `now` đọc từ `SELECT NOW()` của PostgreSQL để mọi so sánh trong request dùng cùng một mốc.<br>P3. Gọi provider có thể ném `HttpRequestException`/`TimeoutException`/`OperationCanceledException`/`InvalidOperationException`/`JsonException`; tất cả được coi là "kết quả không xác định", không phải thất bại.<br>P4. Rate limit: không áp cho route này (chỉ route webhook có `paypal-webhook-ip`). |

### 3. Sequence diagram

Người mua đã đăng nhập gửi yêu cầu; trình duyệt gọi `POST /api/payments/paypal/attempts` với header `Idempotency-Key` và body `{ orderId }`. API xác thực actor, kiểm tra provider là `PayPal`, đọc một mốc duy nhất bằng `SELECT NOW()` rồi tra `payment_attempts` theo `(ActorId, OrderId, IdempotencyKey)`. Nếu chưa có attempt, API đọc snapshot đơn, kiểm tra đơn còn thanh toán được và tiền tệ được hỗ trợ, ghi attempt `Pending` kèm `provider_fee_records` `Unknown` rồi commit. Sau commit, `PayPalAdapter.CreateCheckoutAsync` gọi `POST /v2/checkout/orders` lên PayPal sandbox; lỗi mạng giữ attempt `Pending` với `ReconciliationNote = "checkout_creation_outcome_unknown"` và trả `502`, còn thành công thì lưu `ProviderReference`, `ProviderApprovalUrl` và trả `redirectUrl`.

![Sequence UC12-03 — Tạo checkout PayPal](../../diagrams/sequence/by-usecase/seq-UC12-03.png)

*File nguồn: [seq-UC12-03.drawio](../../diagrams/sequence/by-usecase/seq-UC12-03.drawio) — 121 message.*

### 4. Dữ liệu sử dụng

**`payment_attempts`** là bảng duy nhất được ghi mới. `Id` (`uuid`) là khóa chính; `OrderId`, `ActorId`, `IdempotencyKey` (`varchar(255)`), `ProviderReference` (`varchar(100)`, UNIQUE `IX_payment_attempts_ProviderReference`) và `Provider` (`varchar(32)`, `NOT NULL DEFAULT 'VNPay'` nhưng PayPal ghi đè thành `"PayPal"`) đều `NOT NULL`; `ProviderRequestId` và `ProviderApprovalUrl` để `NULL` lúc đầu và chỉ được điền sau khi PayPal trả kết quả. `AmountMinor` và `Currency` được chụp từ đơn, bị CHECK `chk_payment_attempt_amount_positive` (`> 0`) và `chk_payment_attempt_currency` (∈ {`VND`,`USD`,`EUR`,`GBP`}); `Status` bị CHECK `chk_payment_attempt_status` giới hạn ở {`Pending`,`Paid`,`Expired`,`Refunded`,`UnknownPendingReconciliation`}. `ExpiresAt` và `CreatedAt` là `NOT NULL`, còn `PaidAt`, `RefundedAt`, `ProviderTransactionReference` (capture id) và `RefundReason` là nullable. Nhóm cột đối soát gồm `ReconciliationNote` (`varchar(500)`, nhận `"checkout_creation_outcome_unknown"`), `NextReconciliationAt`, `LastReconciledAt`, `ReconciliationAttempts` (`NOT NULL DEFAULT 0`) và `RequiresManualReview` (`NOT NULL DEFAULT false`). Bất biến do database bảo đảm: UNIQUE partial `IX_payment_attempts_OrderId_Unresolved` chỉ cho một attempt `Pending` hoặc `UnknownPendingReconciliation` mỗi đơn, UNIQUE partial `IX_payment_attempts_OrderId_Paid` chỉ cho một attempt `Paid`, và UNIQUE `(ActorId, OrderId, IdempotencyKey)` khiến idempotency key không phân biệt provider.

**`provider_fee_records`** nhận đúng một dòng cho mỗi attempt: `Id` (`uuid`) là khóa chính, `PaymentAttemptId` (`uuid`) `NOT NULL` và UNIQUE `IX_provider_fee_records_PaymentAttemptId` với FK thật tới `payment_attempts(Id)` `ON DELETE CASCADE`, `Currency` (`varchar(10)`) `NOT NULL`, `Status` (`varchar(16)`) `NOT NULL` nhận `Unknown` khi tạo và bị CHECK `chk_provider_fee_amount_status` buộc `Status = 'Unknown'` ⇔ `AmountMinor IS NULL`; `AmountMinor`, `Source`, `ReferenceId` và `ReportedAt` còn `NULL`.

**`orders`** chỉ được đọc qua `IBookingPaymentState.GetPaymentAttemptSnapshotAsync(orderId, actor)`, gồm `Id` (khóa chính), `ActorId` (owner scope), `Status`, `ExpiresAt`, `BuyerTotalMinor` và `Currency`; các cột này `NOT NULL` và là nguồn duy nhất cho `Status`, `ExpiresAt`, `AmountMinor`, `Currency` của attempt — attempt không tự suy diễn giá. `payment_attempts.OrderId` là tham chiếu mềm tới `orders.Id`, không có FK.

### 5. API và phân quyền

Nhóm 12 chỉ mở một endpoint cho use case này: `POST /api/payments/paypal/attempts`, do `PaymentEndpoints.CreatePayPalAttempt` xử lý rồi gọi `EnsurePayPalCheckoutAsync` và `PayPalAdapter.CreateCheckoutAsync`. Route yêu cầu đăng nhập qua `RequireAuthorization()`, actor lấy từ `ICurrentUserContext`; request gồm header `Idempotency-Key` dài 1..255 ký tự và body `{ orderId: guid }`. Không có rate limit riêng cho route này — chính sách `paypal-webhook-ip` chỉ áp cho route webhook. Chống trùng dựa vào UNIQUE `(ActorId, OrderId, IdempotencyKey)` và `ProviderRequestId = checkout-{attemptId:N}` dùng làm `PayPal-Request-Id`, nhờ đó retry sau khi mất response trả về cùng một order phía PayPal; khi `SaveChangesAsync` thua vì race, handler đọc lại attempt theo key hoặc theo attempt `Pending` rồi xử lý như luồng tra cứu ban đầu.

Phản hồi `201 Created` kèm `Location` là `/api/payments/paypal/attempts/{attemptId}` (mẫu `/api/payments/paypal/attempts/{attempt.Id}` nội suy từ attempt vừa ghi), thân gồm `{ attemptId, provider, providerReference, status, redirectUrl }`; `200 OK` khi khôi phục attempt đã có. Mã lỗi: `400` `invalid_idempotency_key` hoặc `order_id_required`; `401` khi thiếu actor; `404` khi đơn không tồn tại hoặc không thuộc actor; `409` với `order_not_payable`, `payment_amount_not_positive`, `currency_not_supported`, `payment_attempt_active`, `payment_pending_reconciliation`, `idempotency_key_provider_mismatch` (kèm `retryWithNewIdempotencyKey = true`) và `approval_url_unavailable`; `502` khi kết quả gọi PayPal không xác định; `503` khi provider không phải PayPal. Không có bước nào trong use case này đánh dấu đơn `Paid`.

---

## UC12-04 — Yêu cầu capture giao dịch PayPal

### 1. Tóm tắt chức năng

Use case cho phép client yêu cầu PayPal capture một order đã được approve, sau khi người mua quay về từ cổng. Đây **chỉ là bước phía provider**: hệ thống không ghi `Paid` ở đây, vì `Paid` chỉ được ghi từ webhook hoặc provider query đã xác minh. Nếu HTTP timeout hoặc bị huỷ, hệ thống không kết luận là chưa capture — nó chuyển attempt sang `UnknownPendingReconciliation` để đối soát xử lý.

### 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC12-04 |
| Tên | Yêu cầu capture giao dịch PayPal |
| Mô tả | Gọi PayPal capture cho một attempt PayPal thuộc actor, trả về trạng thái capture và capture reference. |
| Tác nhân | Người mua vé, PayPal |
| Mức độ ưu tiên | Cao |
| Tiền điều kiện | Người dùng đã đăng nhập. Attempt tồn tại, thuộc actor, `Provider = "PayPal"`, `ProviderReference` bằng `OrderToken` trong request. |
| Hậu điều kiện | Nếu PayPal trả `COMPLETED`: trả về `status` và `transactionReference`. Nếu outcome không xác định: attempt chuyển `UnknownPendingReconciliation` kèm `ReconciliationNote = "capture_outcome_unknown"`. Không ghi `Paid`. |
| Luồng chính | 1. Kiểm tra provider là `PayPal`, ngược lại 503.<br>2. Yêu cầu actor và `OrderToken` khác rỗng; thiếu → 400 `order_token_required`.<br>3. Tra attempt theo `(ActorId, Provider = "PayPal", ProviderReference = OrderToken)`; không có → 404.<br>4. Nếu attempt đã `Paid` → 200 `{ status: "already_paid" }`.<br>5. Gọi `provider.CapturePaymentAsync(attempt.ProviderReference)`.<br>6. Trả 200 với `{ status, transactionReference }`. |
| Luồng thay thế | A1. PayPal trả `status = COMPLETED`: `status = "Succeeded"`, kèm capture id.<br>A2. PayPal trả status khác `COMPLETED`: `status = "Pending"`.<br>A3. Timeout/huỷ: reload attempt; nếu vẫn `Pending` thì đặt `UnknownPendingReconciliation` + `ReconciliationNote = "capture_outcome_unknown"` + `NextReconciliationAt = UtcNow`, trả `202 Accepted` với `{ status: "UnknownPendingReconciliation" }`.<br>A4. Attempt đã `Paid`: 200 `already_paid`, không gọi PayPal. |
| Luồng ngoại lệ | E1. Provider không phải PayPal → 503.<br>E2. Chưa đăng nhập hoặc thiếu `OrderToken` → 400 `order_token_required`.<br>E3. Không tìm thấy attempt theo `(actor, provider, token)` → 404.<br>E4. `HttpRequestException`/`TimeoutException`/`OperationCanceledException` → 202 `UnknownPendingReconciliation`.<br>E5. `DbUpdateConcurrencyException` khi lưu: bỏ qua, vì một webhook đã xác minh có thể đã thắng.<br>E6. **Không có** lỗi "capture failed" — mã nguồn không phân biệt trạng thái capture thất bại ở endpoint này; `capture.Status` được trả nguyên cho client. |
| Quy tắc nghiệp vụ | R1. Capture chỉ là bước provider-side; `Paid` không được ghi ở endpoint này.<br>R2. Attempt được định danh bằng `(ActorId, Provider, ProviderReference)` — `OrderToken` chính là PayPal order id đã lưu.<br>R3. HTTP timeout không phải bằng chứng PayPal chưa capture, nên phải chuyển sang đối soát.<br>R4. `NextReconciliationAt` đặt bằng `DateTime.UtcNow` (không phải `dbNow`) ở nhánh này.<br>R5. Capture được gọi lại theo `ProviderReference` đã lưu, không sinh request id mới.<br>R6. Endpoint không kiểm tra trạng thái đơn; đơn đã hết hạn hay bị huỷ vẫn có thể gọi capture — settlement mới là nơi quyết định. |
| Yêu cầu phi chức năng | P1. Yêu cầu đăng nhập.<br>P2. Không có idempotency key; việc chống trùng dựa vào trạng thái attempt và `already_paid`.<br>P3. Gọi PayPal dùng `PayPal-Request-Id = "capture:{providerReference}"` (xem `PayPalAdapter.CapturePaymentAsync`). |

### 3. Sequence diagram

Sau khi quay về từ cổng, người mua bấm xác nhận và trình duyệt gửi `POST /api/payments/paypal/capture` với body `{ orderToken }`, trong đó `orderToken` chính là `ProviderReference` đã lưu. API kiểm tra provider là `PayPal` cùng actor, rồi tra `payment_attempts` theo `(ActorId, Provider = "PayPal", ProviderReference = OrderToken)`; attempt đã `Paid` cho `200 already_paid` mà không gọi PayPal. Ngược lại, `PayPalAdapter.CapturePaymentAsync` gọi `POST /v2/checkout/orders/{orderToken}/capture` với `PayPal-Request-Id = capture:{providerReference}`; `COMPLETED` cho `Succeeded` kèm capture id, trạng thái khác cho `Pending`. Timeout hoặc bị huỷ khiến API reload attempt, đặt `UnknownPendingReconciliation` với `ReconciliationNote = "capture_outcome_unknown"` và `NextReconciliationAt = UtcNow` rồi trả `202`; không có bước nào ghi `Paid`.

![Sequence UC12-04 — Yêu cầu capture giao dịch PayPal](../../diagrams/sequence/by-usecase/seq-UC12-04.png)

*File nguồn: [seq-UC12-04.drawio](../../diagrams/sequence/by-usecase/seq-UC12-04.drawio) — 53 message.*

### 4. Dữ liệu sử dụng

**`payment_attempts`** được đọc và có thể cập nhật. Khóa chính là `Id`; `ActorId` (`uuid`, `NOT NULL`) là owner scope; `Provider` (`varchar(32)`, `NOT NULL`) phải bằng `"PayPal"`; `ProviderReference` (`varchar(100)`, `NOT NULL`, UNIQUE `IX_payment_attempts_ProviderReference`) chính là `OrderToken` trong request; `Status` (`varchar(40)`, `NOT NULL`) bị CHECK `chk_payment_attempt_status` giới hạn ở {`Pending`,`Paid`,`Expired`,`Refunded`,`UnknownPendingReconciliation`}. Nhánh outcome không xác định chỉ ghi ba cột: `ReconciliationNote` (`varchar(500)`) nhận `"capture_outcome_unknown"`, `NextReconciliationAt` (`timestamptz`, nullable) nhận `DateTime.UtcNow`, và `RequiresManualReview` (`boolean`, `NOT NULL`) giữ nguyên; `ProviderTransactionReference` (`varchar(100)`, nullable) chỉ do settlement ghi capture id. Việc tra attempt dùng điều kiện owner + provider + token nên một token không thuộc actor sẽ cho `404` thay vì lộ attempt của người khác. `payment_attempts.OrderId` là tham chiếu mềm tới `orders.Id`, không có FK.

**`orders`** không được đọc trực tiếp trong UC12-04 — việc kiểm tra đơn thuộc settlement. **`payment_provider_events`** không được ghi ở đây, chỉ settlement ghi. **`provider_fee_records`** không đọc cũng không ghi trong use case này. Hệ quả về bất biến: `UnknownPendingReconciliation` là trạng thái duy nhất mà use case này có thể đưa attempt vào, còn mọi transition khác chỉ đến từ settlement đã xác minh.

### 5. API và phân quyền

Use case này có đúng một endpoint: `POST /api/payments/paypal/capture`, do `PaymentEndpoints.CapturePayPalPayment` xử lý rồi gọi `PayPalAdapter.CapturePaymentAsync`; route yêu cầu đăng nhập qua `RequireAuthorization()`, actor lấy từ `ICurrentUserContext`, body là `{ orderToken: string }`. Không có rate limit riêng cho route này và không có idempotency key: chống trùng dựa vào trạng thái attempt cùng nhánh `already_paid`, còn phía PayPal dùng `PayPal-Request-Id = "capture:{providerReference}"` nên retry không sinh capture mới.

Phản hồi `200 OK` với `{ status, transactionReference }`, hoặc `200` với `{ status: "already_paid" }` khi attempt đã `Paid`. Nhánh outcome không xác định trả `202 Accepted` với `{ status: "UnknownPendingReconciliation" }` sau khi reload attempt và chỉ chuyển trạng thái nếu attempt vẫn `Pending`; `DbUpdateConcurrencyException` bị bỏ qua vì một webhook đã xác minh có thể đã thắng. Mã lỗi: `400` `order_token_required` khi thiếu actor hoặc `OrderToken` rỗng, `404` khi không tìm thấy attempt theo `(actor, provider, token)`, `503` khi provider không phải PayPal. Không có lỗi "capture failed": `capture.Status` được trả nguyên cho client và endpoint không kiểm tra trạng thái đơn — đơn đã hết hạn hay bị huỷ vẫn gọi được capture, settlement mới là nơi quyết định. Mọi phản hồi chỉ chứa `status` và `transactionReference`, không kèm dữ liệu đơn.

---

## UC12-05 — Tiếp nhận và xác minh webhook PayPal

### 1. Tóm tắt chức năng

Use case tiếp nhận webhook từ PayPal, kiểm tra hình thức envelope và chữ ký qua API xác minh của PayPal, rồi mới xử lý sự kiện. Mọi thay đổi trạng thái tài chính đều đi qua `IPaymentSettlementService` — endpoint không tự viết `Paid` và không tự phát outbox. Sự kiện `PAYMENT.CAPTURE.COMPLETED` dẫn tới settle; `CHECKOUT.ORDER.APPROVED` dẫn tới capture rồi query lại; các loại còn lại được lưu vết và có thể mở hồ sơ cần người xử lý.

### 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC12-05 |
| Tên | Tiếp nhận và xác minh webhook PayPal |
| Mô tả | Nhận webhook PayPal, giới hạn kích thước, kiểm tra header và cert URL, xác minh chữ ký qua PayPal, rồi áp dụng kết quả đã xác minh vào attempt/đơn. |
| Tác nhân | PayPal |
| Mức độ ưu tiên | Cao |
| Tiền điều kiện | `PayPal:WebhookId` đã cấu hình. Request có đủ 5 header chữ ký và `PAYPAL-CERT-URL` hợp lệ. |
| Hậu điều kiện | Ghi `payment_provider_events` cho sự kiện đã xác minh (idempotent theo `ProviderEventKey`). Với capture thành công: đơn chuyển `Paid` (hoặc `LateSuccessRefundPending` nếu không còn bán được), `payment_attempts.Status = Paid`, phát outbox `payment.confirmed`. Với sự kiện cần xem xét: tạo/cập nhật `payment_exceptions` và đặt `RequiresManualReview`. |
| Luồng chính | 1. Chặn body > 64 KiB → 413.<br>2. Đọc body theo từng khối, chặn nếu vượt 64 KiB; giải mã UTF-8 strict, lỗi → 400 `invalid_paypal_webhook`.<br>3. Kiểm tra envelope (`id`, `event_type`, `resource` là object) → 400.<br>4. Kiểm tra header chữ ký và cert URL (https, host `paypal.com`/`*.paypal.com`, path `/v1/notifications/certs/`, transmission time ≤ 5 phút) → 400.<br>5. Kiểm tra provider là `PayPal` → 503.<br>6. Gọi `provider.VerifyWebhookAsync(headers, rawBody)` → lỗi/không xác minh được → 400.<br>7. Kiểm tra `ProviderEventKey` dài 1..255 và `EventType` khác rỗng → 400.<br>8. Tìm attempt theo `ProviderReference`, nếu không có thì theo `ProviderTransactionReference`.<br>9. Nếu `PAYMENT.CAPTURE.COMPLETED`: settlement `ApplyVerifiedPaymentSuccessAsync` với event key `paypal:{ProviderEventKey}`.<br>10. Nếu `CHECKOUT.ORDER.APPROVED`: `CaptureApprovedPayPalOrderAsync` (capture → query → settle).<br>11. Nếu có `reviewType` và có attempt: lưu event, trả 200 `manual_review`.<br>12. Nếu không có attempt: ghi event rồi trả 500 (để PayPal retry).<br>13. Còn lại: lưu event, trả 200 `stored`. |
| Luồng thay thế | A1. `PAYMENT.CAPTURE.COMPLETED` nhưng `webhook.Status != Succeeded` → 400 `invalid_paypal_webhook`.<br>A2. Không tìm thấy attempt cho capture event → ghi event rồi 500.<br>A3. `CHECKOUT.ORDER.APPROVED` nhưng không có attempt → ghi event rồi 500.<br>A4. Attempt đã `Paid` khi capture approved → 200 `already_paid`.<br>A5. Capture trả status khác `Succeeded` → 200 `capture_pending`.<br>A6. Query sau capture lệch `ProviderReference` → đánh dấu `UnknownPendingReconciliation` (`approved_webhook_provider_reference_mismatch`) rồi 500.<br>A7. Capture hoặc query timeout → đánh dấu `UnknownPendingReconciliation` rồi 503.<br>A8. Event trùng `ProviderEventKey` đã ghi → settlement trả `Duplicate` → 200 `duplicate`.<br>A9. Settlement trả `AmountMismatch` → 400 `paypal_amount_mismatch`; `ReferenceMismatch` → 400 `paypal_reference_mismatch`; `InventoryUnavailable` → 500.<br>A10. Event thuộc nhóm cần xử lý (`DENIED`, `REVERSED`, `REFUNDED`, `DISPUTE.*`) → lưu event + mở `payment_exceptions` + `RequiresManualReview = true` → 200 `manual_review`. |
| Luồng ngoại lệ | E1. Body > 64 KiB → 413.<br>E2. Body không phải UTF-8 hợp lệ, envelope sai, header thiếu, cert URL sai, chữ ký không xác minh được → 400 với các mã tương ứng.<br>E3. `PayPal:WebhookId` chưa cấu hình → `RequiredOption` ném, `HasValidPayPalWebhookHeaders` trả `false` → 400.<br>E4. `InvalidOperationException`/`JsonException`/`FormatException` từ provider → 400.<br>E5. Không tìm thấy attempt cho event đã xác minh → 500 (ghi event để retry).<br>E6. Không có route nào của UC12-05 yêu cầu đăng nhập — đây là webhook, xác thực bằng chữ ký. |
| Quy tắc nghiệp vụ | R1. Chỉ event đã xác minh qua `/v1/notifications/verify-webhook-signature` với `verification_status = SUCCESS` mới được xử lý.<br>R2. `ProviderEventKey` là khoá chống trùng, UNIQUE `IX_payment_provider_events_ProviderEventKey`; giá trị lưu có tiền tố `paypal:`.<br>R3. Endpoint không tự ghi trạng thái tài chính; mọi transition đi qua `IPaymentSettlementService`.<br>R4. `PAYMENT.CAPTURE.COMPLETED` yêu cầu `webhook.Status = Succeeded` mới settle.<br>R5. `CHECKOUT.ORDER.APPROVED` không được coi là đã thanh toán: phải capture rồi **query lại** để xác nhận.<br>R6. Query phải trả đúng `ProviderReference` đã lưu; lệch là lỗi, không phải chuyển sang trạng thái khác.<br>R7. PayPal success bắt buộc có capture reference; thiếu thì không đánh `Paid` và không coi là đã xác minh.<br>R8. Sự kiện cần người xử lý không đổi trạng thái tài chính, chỉ mở hồ sơ và đặt cờ.<br>R9. Các loại event và `reviewType`: `PAYMENT.CAPTURE.DENIED` → `PaymentRequiresManualReview`; `PAYMENT.CAPTURE.REVERSED`/`PAYMENT.CAPTURE.REFUNDED`/`CHECKOUT.PAYMENT-APPROVAL.REVERSED` → `ProviderReversedOrRefundedExternally`; `CUSTOMER.DISPUTE.CREATED`/`UPDATED`/`RESOLVED` → `ProviderDispute`.<br>R10. Settlement khóa `payment_attempts` bằng `FOR UPDATE` rồi đọc lại; nếu đã `Paid`/`Refunded` thì chỉ ACK, không đổi state và không phát outbox lần hai. |
| Yêu cầu phi chức năng | P1. Không yêu cầu đăng nhập; rate limit `paypal-webhook-ip` (`Payment:PayPal:WebhookRateLimitPerMinute = 120`).<br>P2. CSRF được miễn cho đúng đường dẫn này (`CsrfMiddleware.cs:71`).<br>P3. Settlement dùng savepoint `before_inventory_sale` để chỉ rollback phần bán tồn kho khi mất quyền sở hữu.<br>P4. Settlement phát outbox `payment.confirmed` **trong cùng transaction**, không gọi side effect ngoài sau commit. |

### 3. Sequence diagram

PayPal gửi webhook tới `POST /api/payments/webhooks/paypal` kèm năm header chữ ký và `PAYPAL-CERT-URL`. API chặn body trên 64 KiB (`413`), giải mã UTF-8 strict, kiểm tra envelope và header (https, host `paypal.com` hoặc `*.paypal.com`, path `/v1/notifications/certs/`, transmission time ≤ 5 phút), rồi `PayPalAdapter.VerifyWebhookAsync` gọi `/v1/notifications/verify-webhook-signature`; chỉ `verification_status = SUCCESS` mới đi tiếp, ngược lại trả `400 invalid_paypal_signature`. Attempt được tra theo `ProviderReference` rồi `ProviderTransactionReference`: `PAYMENT.CAPTURE.COMPLETED` vào `IPaymentSettlementService.ApplyVerifiedPaymentSuccessAsync` với key `paypal:{ProviderEventKey}`, `CHECKOUT.ORDER.APPROVED` qua `CaptureApprovedPayPalOrderAsync` (capture → query → settle), còn lại chỉ lưu `payment_provider_events` và mở `payment_exceptions` khi có `reviewType`.

![Sequence UC12-05 — Tiếp nhận và xác minh webhook PayPal](../../diagrams/sequence/by-usecase/seq-UC12-05.png)

*File nguồn: [seq-UC12-05.drawio](../../diagrams/sequence/by-usecase/seq-UC12-05.drawio) — 223 message.*

### 4. Dữ liệu sử dụng

**`payment_provider_events`** được ghi cho mỗi event đã xác minh: `Id` (`uuid`) là khóa chính, `ProviderEventKey` (`varchar(255)`, `NOT NULL`, UNIQUE `IX_payment_provider_events_ProviderEventKey`) là khóa chống trùng và luôn có tiền tố `paypal:`, `ProviderReference` (`text`, `NOT NULL`), `EventType` (`varchar(120)`, nullable), `PaymentAttemptId` (`uuid`, nullable, tham chiếu mềm không có FK), `ResponseJson` (`text`, `NOT NULL`) và `CreatedAt` (`timestamptz`, `NOT NULL`).

**`payment_attempts`** được đọc, khóa `FOR UPDATE` trong `IPaymentSettlementService` rồi cập nhật: `Id` (khóa chính, điều kiện khóa), `ProviderReference` (`varchar(100)`, `NOT NULL`, UNIQUE — dùng để tìm attempt), `ProviderTransactionReference` (`varchar(100)`, nullable — vừa là đường tìm dự phòng vừa là nơi settlement ghi capture id), `Status` (`varchar(40)`, CHECK 5 giá trị), `PaidAt` (settlement đặt bằng `dbNow`), `NextReconciliationAt`, `LastReconciledAt`, `ReconciliationNote` (nullable) và `RequiresManualReview` (`NOT NULL DEFAULT false`).

**`payment_exceptions`** được tạo hoặc cập nhật khi event có `reviewType`: `Id` là khóa chính, `PaymentAttemptId` (`uuid`, `NOT NULL`) và `Type` (`varchar(80)`, `NOT NULL`, nhận `PaymentRequiresManualReview` / `ProviderReversedOrRefundedExternally` / `ProviderDispute`) bị ràng buộc bởi UNIQUE `IX_payment_exceptions_PaymentAttemptId_Type` và `IX_payment_exceptions_PaymentAttemptId_Type_IdempotencyKey`; `Provider` (`varchar(32)`, nullable, nhận `"PayPal"`), `ProviderReference` (`varchar(100)`, `NOT NULL`), `AmountMinor` (`bigint`, `NOT NULL`, CHECK `>= 0`), `ActualAmountMinor` và `ActualCurrency` (nullable, CHECK `>= 0`), `Status` (`varchar(40)`, CHECK ∈ {`Pending`,`Resolved`,`Refunded`}), `Reason` (`varchar(1000)`, nhận `provider_event:{EventType}`), `ProviderEventKey` (nullable), `RequiresManualReview` (`NOT NULL`) và `ReconciliationNote` (nhận `"provider_event_requires_operator_review"`); index `IX_payment_exceptions_Type_Status_CreatedAt` phục vụ truy vấn hồ sơ.

**`orders`** được đọc và khóa qua `IBookingPaymentState` với `Id`, `HoldId`, `ActorId`, `Status` (phải `PendingPayment` để settle), `ExpiresAt` (so với `dbNow`) và `BuyerTotalMinor`/`Currency` (đối chiếu attempt); **`outbox_messages`** nhận thông điệp `payment.confirmed` do settlement ghi trong cùng transaction. `payment_attempts.OrderId` là tham chiếu mềm tới `orders.Id`; chỉ `provider_fee_records.PaymentAttemptId → payment_attempts.Id` là FK thật có cascade.

### 5. API và phân quyền

Không route nào của UC12-05 yêu cầu đăng nhập; xác thực dựa hoàn toàn vào chữ ký. Endpoint duy nhất là `POST /api/payments/webhooks/paypal` (tên route `PayPalWebhook`), do `PaymentEndpoints.PayPalWebhook` xử lý rồi gọi `PayPalAdapter.VerifyWebhookAsync` và `IPaymentSettlementService`; route được miễn CSRF (`CsrfMiddleware.cs:71`) và bị rate limit `paypal-webhook-ip` với `Payment:PayPal:WebhookRateLimitPerMinute = 120`. Chống replay có ba lớp: `PAYPAL-TRANSMISSION-TIME` không quá 5 phút, `PAYPAL-CERT-URL` phải là https và trỏ về host `paypal.com`/`*.paypal.com` dưới path `/v1/notifications/certs/`, và UNIQUE `IX_payment_provider_events_ProviderEventKey` khiến event trùng trả `200 duplicate`. Chữ ký không được tự kiểm tại server: `PayPalAdapter` gọi API `verify-webhook-signature` của PayPal và chỉ chấp nhận `verification_status = SUCCESS`.

Phản hồi `200` với `{ status }` ∈ {`processed`, `late_success_refund_pending`, `duplicate`, `acknowledged`, `manual_review`, `stored`, `ignored`, `already_paid`, `capture_pending`}. Mã lỗi: `400` `invalid_paypal_webhook`, `400` `invalid_paypal_signature`, `400` `paypal_amount_mismatch`, `400` `paypal_reference_mismatch`, `413`, `422`, `500` khi không tìm thấy attempt cho event đã xác minh hoặc khi `InventoryUnavailable`, `502` và `503` khi capture hoặc query timeout.

`ApplyVerifiedPaymentSuccessAsync` không phải endpoint mà là service dùng chung cho webhook PayPal, provider query và admin refund, nên phân quyền theo caller: webhook không cần đăng nhập, các caller khác có `RequireAuthorization` riêng. Settlement khóa `payment_attempts` bằng `FOR UPDATE`, đối chiếu `ProviderReference`, đặt chỗ provider event để chống trùng, đối chiếu tiền và capture reference rồi mới `MarkPaidAsync` và phát outbox `payment.confirmed` trong cùng transaction; nếu attempt đã `Paid` hoặc `Refunded` thì chỉ ACK (`acknowledged`), không đổi state và không phát outbox lần hai.

---

## Ghi chú chung

- **Provider hoạt động duy nhất trong phạm vi MVP là PayPal.** VNPay bị tắt bằng cấu hình
  (`appsettings.json` `Payment:Vnpay:Enabled = false`, `docker-compose.yml` mặc định `false`) và
  hai route VNPay không được map — đã xác minh runtime trả 404 cho `/api/payments/webhooks/vnpay/ipn`.
- **Không có giao dịch thật nào trong tài liệu này.** Các mã/state mô tả là mã nguồn và ràng buộc
  database đã kiểm tra; không có số tiền, capture id, event key hay giao dịch mẫu nào được bịa ra.
- **Trạng thái attempt hợp lệ** (`chk_payment_attempt_status`): `Pending`, `Paid`, `Expired`,
  `Refunded`, `UnknownPendingReconciliation`. Không có trạng thái nào khác được mô tả.
- **Trạng thái đơn** vẫn theo `orders.Status` với 6 giá trị trong `chk_order_status`; UC12-05 chỉ
  chuyển đơn sang `Paid` thông qua `bookingState.MarkPaidAsync`.
- Các câu SQL là **tương đương/minh hoạ** lấy từ mã nguồn, không phải SQL ghi lại từ runtime.
  Phần EF Core được diễn đạt bằng LINQ/lambda tương ứng.
- Ràng buộc FK thật đã kiểm tra trên database:
  `provider_fee_records.PaymentAttemptId → payment_attempts(Id)` ON DELETE CASCADE.
  `payment_provider_events.PaymentAttemptId` và `payment_exceptions.PaymentAttemptId` là tham chiếu mềm.
  `payment_attempts.OrderId` là tham chiếu mềm tới `orders.Id`.
- Những chỗ chưa đủ căn cứ đã được đánh dấu **Cần xác nhận** thay vì suy diễn (nhánh
  `isAwaitingVerification` của luồng xem kết quả và chính sách làm mới định kỳ, vốn thuộc UC12-06
  nay đã gộp vào luồng đọc của UC11-05).