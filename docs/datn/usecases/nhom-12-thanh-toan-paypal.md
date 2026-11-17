# Đặc tả backend — Nhóm 12: Thanh toán và xác nhận từ cổng

Tài liệu thuộc gói đặc tả use case cốt lõi của báo cáo ĐATN. Danh mục UC chuẩn:
[10-core-usecase-catalog.md](../10-core-usecase-catalog.md). Chỉ dùng sequence có sẵn, không vẽ lại.

Phạm vi: 4 UC của nhóm 12 theo catalog — tạo checkout PayPal (UC12-03), yêu cầu capture
(UC12-04), tiếp nhận và xác minh webhook (UC12-05), xem kết quả trở về từ cổng (UC12-06).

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

![Sequence UC12-03 — Tạo checkout PayPal](../../diagrams/sequence/by-usecase/seq-UC12-03.png)

*File nguồn: [seq-UC12-03.drawio](../../diagrams/sequence/by-usecase/seq-UC12-03.drawio) — 121 message.*

### 4. Bảng dữ liệu liên quan

**`payment_attempts`** — bảng chính, ghi mới.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` | `uuid` | PK |
| `OrderId` | `uuid` | NOT NULL, UNIQUE partial `IX_payment_attempts_OrderId_Unresolved`, `..._Paid` |
| `ActorId` | `uuid` | NOT NULL |
| `IdempotencyKey` | `varchar(255)` | NOT NULL, UNIQUE `(ActorId, OrderId, IdempotencyKey)` |
| `ProviderReference` | `varchar(100)` | NOT NULL, UNIQUE `IX_payment_attempts_ProviderReference` |
| `Provider` | `varchar(32)` | NOT NULL DEFAULT `'VNPay'` — PayPal ghi đè thành `"PayPal"` |
| `ProviderRequestId` | `varchar(255)` | NULL — giá trị `PayPal-Request-Id` |
| `ProviderApprovalUrl` | `varchar(2048)` | NULL — redirect URL của PayPal |
| `AmountMinor` | `bigint` | NOT NULL, CHECK `chk_payment_attempt_amount_positive` (`> 0`) |
| `Currency` | `varchar(10)` | NOT NULL, CHECK `chk_payment_attempt_currency` ∈ {`VND`,`USD`,`EUR`,`GBP`} |
| `Status` | `varchar(40)` | NOT NULL, CHECK `chk_payment_attempt_status` ∈ {`Pending`,`Paid`,`Expired`,`Refunded`,`UnknownPendingReconciliation`} |
| `ExpiresAt` | `timestamptz` | NOT NULL — kế thừa `orders.ExpiresAt` |
| `CreatedAt` / `PaidAt` / `RefundedAt` | `timestamptz` | NOT NULL / NULL / NULL |
| `ProviderTransactionReference` | `varchar(100)` | NULL — capture id |
| `ReconciliationNote` | `varchar(500)` | NULL — ghi `"checkout_creation_outcome_unknown"` khi outcome không xác định |
| `NextReconciliationAt` / `LastReconciledAt` / `ReconciliationAttempts` | | NULL / NULL / NOT NULL DEFAULT 0 |
| `RequiresManualReview` | `boolean` | NOT NULL DEFAULT `false` |
| `RefundReason` | `varchar(32)` | NULL |

**`provider_fee_records`** — ghi mới một dòng cho mỗi attempt.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` | `uuid` | PK |
| `PaymentAttemptId` | `uuid` | NOT NULL, UNIQUE `IX_provider_fee_records_PaymentAttemptId`, FK → `payment_attempts(Id)` ON DELETE CASCADE |
| `Currency` | `varchar(10)` | NOT NULL |
| `Status` | `varchar(16)` | NOT NULL — `Unknown` khi tạo; CHECK `chk_provider_fee_amount_status` buộc `Status = 'Unknown'` ⇔ `AmountMinor IS NULL` |
| `AmountMinor` | `bigint` | NULL |
| `Source` / `ReferenceId` / `ReportedAt` | | NULL |

**`orders`** — đọc qua `IBookingPaymentState.GetPaymentAttemptSnapshotAsync(orderId, actor)`.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` | `uuid` | PK |
| `ActorId` | `uuid` | NOT NULL — owner scope |
| `Status` | `varchar(32)` | NOT NULL — phải `PendingPayment` |
| `ExpiresAt` | `timestamptz` | NOT NULL — điều kiện còn hạn và còn hơn 3 phút |
| `BuyerTotalMinor` | `bigint` | NOT NULL — nguồn của `AmountMinor` |
| `Currency` | `varchar(10)` | NOT NULL — nguồn của `Currency` |

Quan hệ: `provider_fee_records.PaymentAttemptId → payment_attempts.Id` (FK thật, cascade).
`payment_attempts.OrderId` là tham chiếu mềm tới `orders.Id`.

### 5. Mapping hành động người dùng và database

#### 5.1. POST /api/payments/paypal/attempts

- **Method/đường dẫn:** `POST /api/payments/paypal/attempts`
- **Handler:** `PaymentEndpoints.CreatePayPalAttempt` → `EnsurePayPalCheckoutAsync` → `PayPalAdapter.CreateCheckoutAsync`
- **Quyền truy cập:** `RequireAuthorization()`; actor từ `ICurrentUserContext`.
- **Request (header + body):** `Idempotency-Key` (1..255 ký tự); `{ orderId: guid }`.
- **Response:** `201 Created` + `Location: /api/payments/paypal/attempts/{attemptId}` với
  `{ attemptId, provider, providerReference, status, redirectUrl }`; `200 OK` khi khôi phục attempt đã có.
- **Lỗi:** 400, 401, 404, 409 (`order_not_payable`, `payment_amount_not_positive`,
  `currency_not_supported`, `payment_attempt_active`, `payment_pending_reconciliation`,
  `idempotency_key_provider_mismatch`, `approval_url_unavailable`), 502 (outcome không xác định), 503 (provider sai).

Các bước theo thứ tự:

1. **Kiểm tra provider.**

```csharp
// Tương đương: bước 1
if (!string.Equals(provider.ProviderName, "PayPal", StringComparison.OrdinalIgnoreCase))
    return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
```

2. **Actor và idempotency key.**

```csharp
// Tương đương: bước 2
if (user.UserId is not Guid actor) return Results.Unauthorized();
var key = http.Request.Headers["Idempotency-Key"].ToString();
if (key.Length is < 1 or > 255) return Results.BadRequest(new { error = "invalid_idempotency_key" });
var request = await JsonSerializer.DeserializeAsync<CreateAttemptRequest>(http.Request.Body, ...);
if (request?.OrderId is not Guid orderId) return Results.BadRequest(new { error = "order_id_required" });
```

3. **Một mốc thời gian duy nhất.**

```sql
-- Tương đương: bước 3
SELECT NOW() AS "Value";
```

4. **Tra attempt theo key.**

```csharp
// Tương đương: bước 4
var sameKey = await db.PaymentAttempts
    .FirstOrDefaultAsync(x => x.ActorId == actor && x.OrderId == orderId && x.IdempotencyKey == key, ct);
if (sameKey is not null)
    return IsProviderMismatch(sameKey, "PayPal")
        ? IdempotencyKeyProviderConflict(sameKey.Provider)
        : sameKey.Status == PaymentStatus.UnknownPendingReconciliation
            ? PaymentPendingReconciliation()
            : await EnsurePayPalCheckoutAsync(http, db, bookingState, provider, links, logger, sameKey, now, false, ct);
```

5. **Đọc snapshot đơn (owner-scoped).**

```csharp
// Tương đương: bước 5
var order = await bookingState.GetPaymentAttemptSnapshotAsync(orderId, actor, ct);
if (order is null) return Results.NotFound();
if (await HasUnknownAttemptAsync(db, orderId, ct)) return PaymentPendingReconciliation();
```

6. **Kiểm tra đơn thanh toán được.**

```csharp
// Tương đương: bước 6
if (!order.IsPendingPayment || order.ExpiresAt <= now)
    return Results.Conflict(new { error = "order_not_payable" });
if (order.ExpiresAt - now < TimeSpan.FromMinutes(3))   // MinimumAttemptRemaining
    return HoldExpiring();
if (order.BuyerTotalMinor <= 0)
    return Results.Conflict(new { error = "payment_amount_not_positive" });
```

7. **Kiểm tra tiền tệ trước khi tạo attempt.**

```csharp
// Tương đương: bước 7
if (!provider.SupportsCurrency(order.Currency))
    return CurrencyNotSupported(provider.ProviderName, order.Currency);
// -> 409 { error = "currency_not_supported", provider, currency }
```

```csharp
// Tương đương: bước 7b — PayPalAdapter
private static readonly HashSet<string> Supported = CurrencyCatalog.Supported
    .Where(c => c.MinorUnitDigits == 2)
    .Select(c => c.Code)
    .ToHashSet(StringComparer.OrdinalIgnoreCase);

public bool SupportsCurrency(string currency) =>
    !string.IsNullOrWhiteSpace(currency) && Supported.Contains(currency.Trim());
```

8. **Attempt Pending đã tồn tại.**

```csharp
// Tương đương: bước 8
var pending = await db.PaymentAttempts
    .FirstOrDefaultAsync(x => x.OrderId == orderId && x.Status == PaymentStatus.Pending, ct);
if (pending is not null)
{
    if (pending.ActorId == actor
        && string.Equals(pending.Provider, "PayPal", StringComparison.OrdinalIgnoreCase)
        && pending.ExpiresAt > now)
        return await EnsurePayPalCheckoutAsync(http, db, bookingState, provider, links, logger, pending, now, false, ct);
    return Results.Conflict(new { error = "payment_attempt_active", provider = pending.Provider });
}
```

9. **Tạo attempt và bản ghi phí.**

```csharp
// Tương đương: bước 9
var attempt = new PaymentAttempt
{
    Id = Guid.NewGuid(), OrderId = orderId, ActorId = actor, IdempotencyKey = key,
    ProviderReference = $"TP{Guid.NewGuid():N}", AmountMinor = order.BuyerTotalMinor,
    Currency = order.Currency, Status = PaymentStatus.Pending, ExpiresAt = order.ExpiresAt,
    CreatedAt = now
};
attempt.Provider = "PayPal";
attempt.ProviderRequestId = $"checkout-{attempt.Id:N}";
db.PaymentAttempts.Add(attempt);
db.ProviderFeeRecords.Add(new ProviderFeeRecord
{
    Id = Guid.NewGuid(), PaymentAttemptId = attempt.Id, Currency = attempt.Currency,
    Status = ProviderFeeStatus.Unknown
});
```

10. **Lưu; xử lý race.**

```csharp
// Tương đương: bước 10
try { await db.SaveChangesAsync(ct); }
catch (DbUpdateException)
{
    db.ChangeTracker.Clear();
    var concurrent = await db.PaymentAttempts.AsNoTracking()
        .FirstOrDefaultAsync(x => x.ActorId == actor && x.OrderId == orderId && x.IdempotencyKey == key, ct);
    if (concurrent is not null)
        return IsProviderMismatch(concurrent, "PayPal")
            ? IdempotencyKeyProviderConflict(concurrent.Provider)
            : concurrent.Status == PaymentStatus.UnknownPendingReconciliation
                ? PaymentPendingReconciliation()
                : AttemptResponse(concurrent, now);

    if (await HasUnknownAttemptAsync(db, orderId, ct)) return PaymentPendingReconciliation();

    var raced = await db.PaymentAttempts
        .FirstOrDefaultAsync(x => x.OrderId == orderId && x.Status == PaymentStatus.Pending, ct);
    if (raced is not null)
    {
        if (raced.ActorId == actor
            && string.Equals(raced.Provider, "PayPal", StringComparison.OrdinalIgnoreCase)
            && raced.ExpiresAt > now)
            return await EnsurePayPalCheckoutAsync(http, db, bookingState, provider, links, logger, raced, now, false, ct);
        return Results.Conflict(new { error = "payment_attempt_active", provider = raced.Provider });
    }
    return Results.Conflict(new { error = "payment_attempt_active" });
}
return await EnsurePayPalCheckoutAsync(http, db, bookingState, provider, links, logger, attempt, now, true, ct);
```

11. **Khởi tạo checkout (`EnsurePayPalCheckoutAsync`).**

```csharp
// Tương đương: bước 11a
if (attempt.Status != PaymentStatus.Pending || attempt.ExpiresAt <= now)
    return AttemptResponse(attempt, now);
if (!await RecheckPayableOrderAsync(db, bookingState, attempt, ct))
    return Results.Conflict(new { error = "order_not_payable" });
if (!string.IsNullOrWhiteSpace(attempt.ProviderApprovalUrl))
    return AttemptResponse(attempt, now);

var requestId = attempt.ProviderRequestId;
if (string.IsNullOrWhiteSpace(requestId))
    return Results.Conflict(new { error = "approval_url_unavailable", attemptId = attempt.Id, status = attempt.Status.ToString() });

var webhookUrl = links.GetUriByName(http, "PayPalWebhook") ?? "/api/payments/webhooks/paypal";
```

```csharp
// Tương đương: bước 11b — gọi PayPal
checkout = await provider.CreateCheckoutAsync(new PaymentProviderCreateRequest(
    attempt.Id, attempt.OrderId, requestId, attempt.AmountMinor, attempt.Currency,
    "", webhookUrl, requestId), ct);
```

12. **Outcome không xác định → 502.**

```csharp
// Tương đương: bước 11c
catch (Exception ex) when (ex is HttpRequestException or TimeoutException
    or OperationCanceledException or InvalidOperationException or JsonException)
{
    logger.LogWarning(ex, "PayPal checkout creation outcome is unknown for attempt {AttemptId} order {OrderId}: {Reason}", ...);
    using var cleanupTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
    try
    {
        await db.Entry(attempt).ReloadAsync(cleanupTimeout.Token);
        if (attempt.Status == PaymentStatus.Pending)
        {
            attempt.ReconciliationNote = "checkout_creation_outcome_unknown";
            await db.SaveChangesAsync(cleanupTimeout.Token);
        }
    }
    catch (DbUpdateConcurrencyException) { /* A verified transition won the row; never overwrite financial state. */ }
    return Results.StatusCode(StatusCodes.Status502BadGateway);
}
```

13. **Lưu kết quả PayPal.**

```csharp
// Tương đương: bước 11d
await db.Entry(attempt).ReloadAsync(ct);
if (attempt.Status != PaymentStatus.Pending || attempt.ExpiresAt <= now)
    return AttemptResponse(attempt, now);
if (!string.IsNullOrWhiteSpace(attempt.ProviderApprovalUrl))
    return AttemptResponse(attempt, now);

attempt.ProviderReference = checkout.ProviderReference;
attempt.ProviderApprovalUrl = checkout.RedirectUrl;
attempt.ReconciliationNote = null;
await db.SaveChangesAsync(ct);
```

14. **Phía PayPal (`PayPalAdapter.CreateCheckoutAsync`).**

```csharp
// Tương đương: bước 14a
var body = new
{
    intent = "CAPTURE",
    purchase_units = new[]
    {
        new
        {
            reference_id = request.AttemptId.ToString("N"),
            custom_id = request.AttemptId.ToString("N"),
            amount = new { currency_code = request.Currency, value = FormatAmount(request.AmountMinor) }
        }
    },
    application_context = new
    {
        return_url = string.IsNullOrWhiteSpace(request.ReturnUrl)
            ? RequiredOption(_options.ReturnUrl, "PayPal:ReturnUrl")
            : request.ReturnUrl,
        cancel_url = _options.CancelUrl
    }
};
using var response = await SendAsync(HttpMethod.Post, "/v2/checkout/orders", body,
    request.IdempotencyKey ?? request.ProviderReference, ct);
```

```csharp
// Tương đương: bước 14b
using var json = await ParseAsync(response, ct);
var providerReference = Required(json.RootElement, "id");
var redirect = json.RootElement.GetProperty("links").EnumerateArray()
    .FirstOrDefault(x => x.GetProperty("rel").GetString() == "approve")
    .GetProperty("href").GetString();
if (string.IsNullOrWhiteSpace(redirect)) throw new InvalidOperationException("PayPal approval link missing.");
return new PaymentProviderCheckoutResult(redirect, providerReference, json.RootElement.GetRawText());
```

15. **Đóng gói phản hồi.**

```csharp
// Tương đương: bước 15
var body = new
{
    attemptId = attempt.Id, provider = provider.ProviderName,
    providerReference = attempt.ProviderReference, status = attempt.Status.ToString(),
    redirectUrl = checkout.RedirectUrl
};
return created
    ? Results.Created($"/api/payments/paypal/attempts/{attempt.Id}", body)
    : Results.Ok(body);
```

16. **Không có bước nào đánh dấu đơn `Paid`** trong use case này.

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

![Sequence UC12-04 — Yêu cầu capture giao dịch PayPal](../../diagrams/sequence/by-usecase/seq-UC12-04.png)

*File nguồn: [seq-UC12-04.drawio](../../diagrams/sequence/by-usecase/seq-UC12-04.drawio) — 53 message.*

### 4. Bảng dữ liệu liên quan

**`payment_attempts`** — đọc và có thể cập nhật.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` | `uuid` | PK |
| `ActorId` | `uuid` | NOT NULL — owner scope |
| `Provider` | `varchar(32)` | NOT NULL — phải `PayPal` |
| `ProviderReference` | `varchar(100)` | NOT NULL, UNIQUE — chính là `OrderToken` |
| `Status` | `varchar(40)` | NOT NULL — CHECK 5 giá trị |
| `ProviderTransactionReference` | `varchar(100)` | NULL — capture id khi settlement ghi |
| `ReconciliationNote` | `varchar(500)` | NULL — `"capture_outcome_unknown"` |
| `NextReconciliationAt` | `timestamptz` | NULL |
| `RequiresManualReview` | `boolean` | NOT NULL |

**`orders`** — không đọc trực tiếp trong UC12-04 (việc kiểm tra đơn thuộc settlement).

**`payment_provider_events`** — không ghi trong UC12-04; chỉ settlement ghi.

**`provider_fee_records`** — không đọc/ghi trong UC12-04.

Quan hệ: `payment_attempts.OrderId` là tham chiếu mềm tới `orders.Id`.

### 5. Mapping hành động người dùng và database

#### 5.1. POST /api/payments/paypal/capture

- **Method/đường dẫn:** `POST /api/payments/paypal/capture`
- **Handler:** `PaymentEndpoints.CapturePayPalPayment` → `PayPalAdapter.CapturePaymentAsync`
- **Quyền truy cập:** `RequireAuthorization()`.
- **Request (body):** `{ orderToken: string }` — PayPal order id đã lưu ở `ProviderReference`.
- **Response:** `200 OK` với `{ status, transactionReference }`; `200 { status: "already_paid" }`; `202 Accepted { status: "UnknownPendingReconciliation" }`.
- **Lỗi:** 400 `order_token_required`, 404, 503.

Các bước theo thứ tự:

1. **Kiểm tra provider và actor.**

```csharp
// Tương đương: bước 1
if (!string.Equals(provider.ProviderName, "PayPal", StringComparison.OrdinalIgnoreCase))
    return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
if (user.UserId is not Guid actor || string.IsNullOrWhiteSpace(request.OrderToken))
    return Results.BadRequest(new { error = "order_token_required" });
```

2. **Tra attempt theo owner + provider + token.**

```csharp
// Tương đương: bước 2
var attempt = await db.PaymentAttempts.SingleOrDefaultAsync(
    x => x.ActorId == actor && x.Provider == "PayPal" && x.ProviderReference == request.OrderToken, ct);
if (attempt is null) return Results.NotFound();
if (attempt.Status == PaymentStatus.Paid)
    return Results.Ok(new { status = "already_paid" });
```

3. **Gọi capture.**

```csharp
// Tương đương: bước 3
PaymentProviderCaptureResult capture;
try { capture = await provider.CapturePaymentAsync(attempt.ProviderReference, ct); }
```

4. **Outcome không xác định.**

```csharp
// Tương đương: bước 4
catch (Exception ex) when (ex is HttpRequestException or TimeoutException or OperationCanceledException)
{
    using var persistTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
    await db.Entry(attempt).ReloadAsync(persistTimeout.Token);
    if (attempt.Status == PaymentStatus.Pending)
    {
        attempt.Status = PaymentStatus.UnknownPendingReconciliation;
        attempt.ReconciliationNote = "capture_outcome_unknown";
        attempt.NextReconciliationAt = DateTime.UtcNow;
        try { await db.SaveChangesAsync(persistTimeout.Token); }
        catch (DbUpdateConcurrencyException) { /* Verified webhook won; never overwrite it. */ }
    }
    return Results.Accepted(value: new { status = "UnknownPendingReconciliation" });
}
```

5. **Trả kết quả.**

```csharp
// Tương đương: bước 5
return Results.Ok(new { status = capture.Status.ToString(), transactionReference = capture.TransactionReference });
```

6. **Phía PayPal (`PayPalAdapter.CapturePaymentAsync`).**

```csharp
// Tương đương: bước 6
using var response = await SendAsync(HttpMethod.Post,
    $"/v2/checkout/orders/{Uri.EscapeDataString(providerReference)}/capture",
    new { }, $"capture:{providerReference}", ct);
using var json = await ParseAsync(response, ct);
var status = string.Equals(FindString(json.RootElement, "status"), "COMPLETED", StringComparison.OrdinalIgnoreCase)
    ? PaymentProviderStatus.Succeeded : PaymentProviderStatus.Pending;
var captureId = FindString(json.RootElement, "purchase_units", "0", "payments", "captures", "0", "id");
return new PaymentProviderCaptureResult(captureId, status, json.RootElement.GetRawText());
```

7. **Kết thúc.** Không có lệnh ghi nào khác ngoài nhánh `UnknownPendingReconciliation` ở bước 4.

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

![Sequence UC12-05 — Tiếp nhận và xác minh webhook PayPal](../../diagrams/sequence/by-usecase/seq-UC12-05.png)

*File nguồn: [seq-UC12-05.drawio](../../diagrams/sequence/by-usecase/seq-UC12-05.drawio) — 223 message.*

### 4. Bảng dữ liệu liên quan

**`payment_provider_events`** — ghi cho mỗi event đã xác minh.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` | `uuid` | PK |
| `ProviderEventKey` | `varchar(255)` | NOT NULL, UNIQUE `IX_payment_provider_events_ProviderEventKey` |
| `ProviderReference` | `text` | NOT NULL |
| `EventType` | `varchar(120)` | NULL |
| `PaymentAttemptId` | `uuid` | NULL |
| `ResponseJson` | `text` | NOT NULL |
| `CreatedAt` | `timestamptz` | NOT NULL |

**`payment_attempts`** — đọc, khóa `FOR UPDATE`, cập nhật.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` | `uuid` | PK, điều kiện khóa |
| `ProviderReference` | `varchar(100)` | NOT NULL, UNIQUE — dùng để tìm attempt |
| `ProviderTransactionReference` | `varchar(100)` | NULL — dùng để tìm attempt dự phòng; settlement ghi capture id |
| `Status` | `varchar(40)` | NOT NULL — CHECK 5 giá trị |
| `PaidAt` | `timestamptz` | NULL — settlement đặt `dbNow` |
| `NextReconciliationAt` / `LastReconciledAt` / `ReconciliationNote` / `RequiresManualReview` | | NULL / NULL / NULL / NOT NULL DEFAULT `false` |

**`payment_exceptions`** — tạo/cập nhật khi có `reviewType`.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` | `uuid` | PK |
| `PaymentAttemptId` | `uuid` | NOT NULL, UNIQUE `(PaymentAttemptId, Type)` |
| `Type` | `varchar(80)` | NOT NULL — `PaymentRequiresManualReview` / `ProviderReversedOrRefundedExternally` / `ProviderDispute` |
| `Provider` | `varchar(32)` | NULL — `"PayPal"` |
| `ProviderReference` | `varchar(100)` | NOT NULL |
| `AmountMinor` | `bigint` | NOT NULL, CHECK `>= 0` |
| `ActualAmountMinor` / `ActualCurrency` | `bigint` / `varchar(10)` | NULL, CHECK `>= 0` |
| `Status` | `varchar(40)` | NOT NULL, CHECK ∈ {`Pending`,`Resolved`,`Refunded`} |
| `Reason` | `varchar(1000)` | NULL — `provider_event:{EventType}` |
| `ProviderEventKey` | `varchar(255)` | NULL |
| `RequiresManualReview` | `boolean` | NOT NULL |
| `ReconciliationNote` | `varchar(500)` | NULL — `"provider_event_requires_operator_review"` |

UNIQUE `IX_payment_exceptions_PaymentAttemptId_Type` và
`IX_payment_exceptions_PaymentAttemptId_Type_IdempotencyKey`; index
`IX_payment_exceptions_Type_Status_CreatedAt`.

**`orders`** — đọc và khóa qua `IBookingPaymentState`.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` / `HoldId` / `ActorId` | `uuid` | NOT NULL |
| `Status` | `varchar(32)` | NOT NULL — phải `PendingPayment` để settle |
| `ExpiresAt` | `timestamptz` | NOT NULL — so với `dbNow` |
| `BuyerTotalMinor` / `Currency` | `bigint` / `varchar(10)` | NOT NULL — đối chiếu với attempt |

**`outbox_messages`** — settlement ghi `payment.confirmed` trong cùng transaction.

Quan hệ: `provider_fee_records.PaymentAttemptId → payment_attempts.Id` (FK thật, cascade).
`payment_provider_events.PaymentAttemptId` và `payment_exceptions.PaymentAttemptId` là tham chiếu mềm.

### 5. Mapping hành động người dùng và database

#### 5.1. POST /api/payments/webhooks/paypal

- **Method/đường dẫn:** `POST /api/payments/webhooks/paypal` (tên route `PayPalWebhook`)
- **Handler:** `PaymentEndpoints.PayPalWebhook` → `PayPalAdapter.VerifyWebhookAsync` → `IPaymentSettlementService`
- **Quyền truy cập:** không yêu cầu đăng nhập; rate limit `paypal-webhook-ip`; miễn CSRF.
- **Request (body + header):** body JSON PayPal webhook ≤ 64 KiB; header `PAYPAL-AUTH-ALGO`,
  `PAYPAL-TRANSMISSION-ID`, `PAYPAL-TRANSMISSION-SIG`, `PAYPAL-TRANSMISSION-TIME`, `PAYPAL-CERT-URL`.
- **Response:** 200 với `{ status }` ∈ {`processed`, `late_success_refund_pending`, `duplicate`,
  `acknowledged`, `manual_review`, `stored`, `ignored`, `already_paid`, `capture_pending`};
  400/413/422/500/502/503 theo mục 2.
- **Lỗi:** xem mục 2.

Các bước theo thứ tự:

1. **Giới hạn kích thước.**

```csharp
// Tương đương: bước 1
if (http.Request.ContentLength > 64 * 1024)
    return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

byte[] body;
await using (var buffer = new MemoryStream())
{
    var chunk = new byte[8192];
    while (true)
    {
        var read = await http.Request.Body.ReadAsync(chunk, ct);
        if (read == 0) break;
        if (buffer.Length + read > 64 * 1024)
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        await buffer.WriteAsync(chunk.AsMemory(0, read), ct);
    }
    body = buffer.ToArray();
}
```

2. **Giải mã UTF-8 strict.**

```csharp
// Tương đương: bước 2
try { rawBody = new System.Text.UTF8Encoding(false, true).GetString(body); }
catch (System.Text.DecoderFallbackException)
{
    return Results.BadRequest(new { error = "invalid_paypal_webhook" });
}
```

3. **Kiểm tra envelope và header.**

```csharp
// Tương đương: bước 3
var headers = http.Request.Headers.ToDictionary(x => x.Key, x => x.Value.ToString(), StringComparer.OrdinalIgnoreCase);
if (!IsValidPayPalWebhookEnvelope(rawBody) || !HasValidPayPalWebhookHeaders(headers, options.Value))
    return Results.BadRequest(new { error = "invalid_paypal_webhook" });
```

```csharp
// Tương đương: bước 3a — envelope
root.ValueKind == JsonValueKind.Object
    && id (string, không rỗng)
    && event_type (string, không rỗng)
    && resource là object
```

```csharp
// Tương đương: bước 3b — header
if (string.IsNullOrWhiteSpace(options.WebhookId)) return false;
foreach (var name in ["PAYPAL-AUTH-ALGO", "PAYPAL-TRANSMISSION-ID", "PAYPAL-TRANSMISSION-SIG",
                      "PAYPAL-TRANSMISSION-TIME", "PAYPAL-CERT-URL"])
    if (header thiếu hoặc rỗng) return false;

var cert = headers["PAYPAL-CERT-URL"];
if (!Uri.TryCreate(cert, UriKind.Absolute, out var uri)
    || uri.Scheme != Uri.UriSchemeHttps
    || !string.IsNullOrEmpty(uri.UserInfo)
    || !string.IsNullOrEmpty(uri.Query)
    || !string.IsNullOrEmpty(uri.Fragment)
    || !(uri.Host.Equals("paypal.com", OrdinalIgnoreCase) || uri.Host.EndsWith(".paypal.com", OrdinalIgnoreCase))
    || !uri.AbsolutePath.StartsWith("/v1/notifications/certs/", OrdinalIgnoreCase))
    return false;

return DateTimeOffset.TryParse(headers["PAYPAL-TRANSMISSION-TIME"], InvariantCulture,
           AssumeUniversal | AdjustToUniversal, out var sentAt)
    && (DateTimeOffset.UtcNow - sentAt).Duration() <= TimeSpan.FromMinutes(5);
```

4. **Xác minh chữ ký qua PayPal.**

```csharp
// Tương đương: bước 4a — PayPalAdapter.VerifyWebhookAsync
_ = RequiredOption(_options.WebhookId, "PayPal:WebhookId");
ValidateWebhookHeaders(request.Headers);
using var eventJson = JsonDocument.Parse(request.RawBody);
if (envelope không hợp lệ) throw new InvalidOperationException("PayPal webhook event envelope is invalid.");

var verifyBody = new
{
    auth_algo = Header(headers, "PAYPAL-AUTH-ALGO"),
    cert_url = Header(headers, "PAYPAL-CERT-URL"),
    transmission_id = Header(headers, "PAYPAL-TRANSMISSION-ID"),
    transmission_sig = Header(headers, "PAYPAL-TRANSMISSION-SIG"),
    transmission_time = Header(headers, "PAYPAL-TRANSMISSION-TIME"),
    webhook_id = RequiredOption(_options.WebhookId, "PayPal:WebhookId"),
    webhook_event = eventJson.RootElement
};
using var response = await SendAsync(HttpMethod.Post, "/v1/notifications/verify-webhook-signature", verifyBody, null, ct);
using var verified = await ParseAsync(response, ct);
if (verification_status != "SUCCESS") return null;
```

```csharp
// Tương đương: bước 4b — suy ra reference/transaction/amount
var eventType = eventJson.RootElement.GetProperty("event_type").GetString() ?? "";
var reference = eventType == "CHECKOUT.ORDER.APPROVED"
    ? FindString(resource, "id")
    : FindString(resource, "supplementary_data", "related_ids", "order_id")
        ?? FindString(resource, "disputed_transactions", "0", "seller_transaction_id")
        ?? FindString(resource, "custom_id");
var transaction = eventType == "CHECKOUT.ORDER.APPROVED"
    ? null
    : FindString(resource, "id") ?? FindString(resource, "disputed_transactions", "0", "seller_transaction_id");
```

5. **Điều hướng theo loại event.**

```csharp
// Tương đương: bước 5
if (webhook is null) return Results.BadRequest(new { error = "invalid_paypal_signature" });
if (webhook.ProviderEventKey is null or { Length: 0 } or > 255 || string.IsNullOrWhiteSpace(webhook.EventType))
    return Results.BadRequest(new { error = "invalid_paypal_webhook" });

var attempt = await FindPayPalAttemptAsync(db, webhook, ct);
```

6. **Capture completed.**

```csharp
// Tương đương: bước 6
if (webhook.EventType == "PAYMENT.CAPTURE.COMPLETED")
{
    if (attempt is null)
    {
        await PersistVerifiedPayPalEventAsync(db, webhook, null, null, ct);
        logger.LogError("Verified PayPal capture event {EventKey} has no matching payment attempt ...");
        return Results.StatusCode(StatusCodes.Status500InternalServerError);
    }
    if (webhook.Status != PaymentProviderStatus.Succeeded)
        return Results.BadRequest(new { error = "invalid_paypal_webhook" });

    var result = await settlement.ApplyVerifiedPaymentSuccessAsync(new VerifiedPaymentSuccess(
        attempt.Id, webhook.ProviderReference, $"paypal:{webhook.ProviderEventKey}",
        webhook.TransactionReference, webhook.AmountMinor, webhook.Currency,
        Source: "paypal_webhook", ProviderEventType: webhook.EventType), ct);
    return PayPalSettlementResponse(result);
}
```

7. **Lưu event cho mọi loại còn lại.**

```csharp
// Tương đương: bước 7
var reviewType = PayPalReviewType(webhook.EventType);
await PersistVerifiedPayPalEventAsync(db, webhook, attempt, reviewType, ct);
```

```csharp
// Tương đương: bước 7a — PersistVerifiedPayPalEventAsync
var eventKey = $"paypal:{webhook.ProviderEventKey}";
if (await db.ProviderEvents.AnyAsync(x => x.ProviderEventKey == eventKey, ct)) return false;

db.ProviderEvents.Add(new PaymentProviderEvent
{
    Id = Guid.NewGuid(), ProviderEventKey = eventKey,
    ProviderReference = webhook.ProviderReference,
    EventType = webhook.EventType, PaymentAttemptId = attempt?.Id,
    ResponseJson = JsonSerializer.Serialize(new { eventType, providerReference, transactionReference,
        amountMinor, currency, status }),
    CreatedAt = DateTime.UtcNow
});

if (reviewType is not null && attempt is not null)
{
    var exception = await db.PaymentExceptions.FirstOrDefaultAsync(
        x => x.PaymentAttemptId == attempt.Id && x.Type == reviewType, ct);
    if (exception is null)
    {
        exception = new PaymentException
        {
            Id = Guid.NewGuid(), PaymentAttemptId = attempt.Id, Type = reviewType,
            Provider = "PayPal", ProviderReference = webhook.ProviderReference,
            AmountMinor = attempt.AmountMinor, Status = PaymentExceptionStatus.Pending,
            CreatedAt = DateTime.UtcNow
        };
        db.PaymentExceptions.Add(exception);
    }
    exception.ProviderEventKey = eventKey;
    exception.ActualAmountMinor = webhook.AmountMinor;
    exception.ActualCurrency = webhook.Currency;
    exception.Reason = $"provider_event:{webhook.EventType}";
    exception.RequiresManualReview = true;
    exception.ReconciliationNote = "provider_event_requires_operator_review";
    attempt.RequiresManualReview = true;
}
```

8. **Order approved → capture rồi query.**

```csharp
// Tương đương: bước 8
if (webhook.EventType == "CHECKOUT.ORDER.APPROVED")
{
    if (attempt is null)
    {
        logger.LogError("Verified PayPal approval event {EventKey} has no matching payment attempt ...");
        return Results.StatusCode(StatusCodes.Status500InternalServerError);
    }
    return await CaptureApprovedPayPalOrderAsync(db, provider, settlement, attempt, webhook, logger, ct);
}
```

```csharp
// Tương đương: bước 8a — CaptureApprovedPayPalOrderAsync
if (attempt.Status == PaymentStatus.Paid)
    return Results.Ok(new { status = "already_paid" });

PaymentProviderCaptureResult capture;
try { capture = await provider.CapturePaymentAsync(webhook.ProviderReference, ct); }
catch (Exception ex) when (ex is HttpRequestException or TimeoutException or OperationCanceledException)
{
    await MarkPaymentUnknownAsync(db, attempt.Id, "approved_webhook_capture_outcome_unknown");
    return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
}

if (capture.Status != PaymentProviderStatus.Succeeded)
    return Results.Ok(new { status = "capture_pending" });

PaymentProviderQueryResult query;
try { query = await provider.QueryPaymentAsync(webhook.ProviderReference, ct); }
catch (Exception ex) when (ex is HttpRequestException or TimeoutException or OperationCanceledException)
{
    await MarkPaymentUnknownAsync(db, attempt.Id, "approved_webhook_capture_query_unknown");
    return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
}

if (!string.Equals(query.ProviderReference, webhook.ProviderReference, StringComparison.Ordinal))
{
    await MarkPaymentUnknownAsync(db, attempt.Id, "approved_webhook_provider_reference_mismatch");
    return Results.StatusCode(StatusCodes.Status500InternalServerError);
}
if (query.Status != PaymentProviderStatus.Succeeded)
    return Results.Ok(new { status = "capture_pending" });

var result = await settlement.ApplyVerifiedPaymentSuccessAsync(new VerifiedPaymentSuccess(
    attempt.Id, query.ProviderReference, null, query.TransactionReference,
    query.AmountMinor, query.Currency, Source: "paypal_approved_webhook_capture"), ct);
return PayPalSettlementResponse(result);
```

9. **Nhánh còn lại.**

```csharp
// Tương đương: bước 9
if (reviewType is not null && attempt is not null)
    return Results.Ok(new { status = "manual_review" });

if (attempt is null)
{
    logger.LogError("Verified PayPal webhook event {EventKey} ({EventType}) has no matching payment attempt; it was retained and will be retried.");
    return Results.StatusCode(StatusCodes.Status500InternalServerError);
}

if (reviewType is null)
    logger.LogInformation("Verified PayPal event {EventKey} ({EventType}) was retained without a payment state change.");
return Results.Ok(new { status = "stored" });
```

10. **Định tuyến outcome settlement.**

```csharp
// Tương đương: bước 10 — PayPalSettlementResponse
result.Outcome switch
{
    PaymentSettlementOutcome.Settled                => Results.Ok(new { status = "processed" }),
    PaymentSettlementOutcome.LateSuccessRefundPending => Results.Ok(new { status = "late_success_refund_pending" }),
    PaymentSettlementOutcome.Duplicate              => Results.Ok(new { status = "duplicate" }),
    PaymentSettlementOutcome.AlreadyResolved        => Results.Ok(new { status = "acknowledged" }),
    PaymentSettlementOutcome.AmountMismatch         => Results.BadRequest(new { error = "paypal_amount_mismatch" }),
    PaymentSettlementOutcome.ReferenceMismatch      => Results.BadRequest(new { error = "paypal_reference_mismatch" }),
    PaymentSettlementOutcome.InventoryUnavailable   => Results.StatusCode(StatusCodes.Status500InternalServerError),
    _                                               => Results.Ok(new { status = "ignored" })
};
```

#### 5.2. Settlement — `ApplyVerifiedPaymentSuccessAsync` (phần lõi của UC12-05)

- **Method/đường dẫn:** không phải endpoint; là service dùng chung cho webhook PayPal, provider query và admin refund.
- **Handler:** `PaymentSettlementService.ApplyVerifiedPaymentSuccessAsync`
- **Quyền truy cập:** theo caller (webhook: không cần đăng nhập; các caller khác có `RequireAuthorization` riêng).
- **Request:** `VerifiedPaymentSuccess(attemptId, providerReference, providerEventKey, providerTransactionReference, amountMinor, currency, source, providerEventType)`.
- **Response:** `PaymentSettlementResult(Outcome, ...)`.
- **Lỗi:** trả outcome, không ném — trừ khi có `DbUpdateException`/`NpgsqlException` không retry được.

Các bước theo thứ tự:

1. **Mở transaction và khóa attempt.**

```csharp
// Tương đương: bước 1
var dbNow = await uow.BeginAsync(ct);
uow.Enlist(db);
await LockAsync(uow, """SELECT "Id" FROM "payment_attempts" WHERE "Id" = @id FOR UPDATE""", success.AttemptId, ct);
var attempt = await db.PaymentAttempts.SingleOrDefaultAsync(x => x.Id == success.AttemptId, ct);
if (attempt is null) { await uow.RollbackAsync(ct); return new PaymentSettlementResult(PaymentSettlementOutcome.NotFound, success.AttemptId, Detail: "attempt_not_found"); }
await db.Entry(attempt).ReloadAsync(ct);
```

2. **Đối chiếu provider reference.**

```csharp
// Tương đương: bước 2
if (!string.Equals(attempt.ProviderReference, success.ProviderReference, StringComparison.Ordinal))
{
    await uow.RollbackAsync(ct);
    return new PaymentSettlementResult(PaymentSettlementOutcome.ReferenceMismatch, attempt.Id, Detail: "provider_reference_mismatch");
}
```

3. **Đặt chỗ provider event (chống trùng).**

```csharp
// Tương đương: bước 3
if (!string.IsNullOrWhiteSpace(success.ProviderEventKey))
{
    providerEvent = new PaymentProviderEvent
    {
        Id = Guid.NewGuid(), ProviderEventKey = success.ProviderEventKey!,
        ProviderReference = attempt.ProviderReference, EventType = success.ProviderEventType,
        PaymentAttemptId = attempt.Id, CreatedAt = dbNow
    };
    db.ProviderEvents.Add(providerEvent);
    try { await db.SaveChangesAsync(ct); }
    catch (DbUpdateException)
    {
        await uow.RollbackAsync(ct);
        db.ChangeTracker.Clear();
        return new PaymentSettlementResult(PaymentSettlementOutcome.Duplicate, success.AttemptId, Detail: "duplicate_provider_event");
    }
}
```

4. **Đối chiếu tiền.**

```csharp
// Tương đương: bước 4
var moneyProblem = VerifyMoney(attempt, success.AmountMinor, success.Currency);
if (moneyProblem is not null)
{
    var outcome = moneyProblem.StartsWith("money_unverified", StringComparison.Ordinal)
        ? PaymentSettlementOutcome.MoneyUnverified
        : PaymentSettlementOutcome.AmountMismatch;
    return await RejectAsync(providerEvent, attempt, success, outcome, moneyProblem, dbNow, ct);
}
```

5. **PayPal bắt buộc có capture reference.**

```csharp
// Tương đương: bước 5
var captureReference = success.ProviderTransactionReference ?? attempt.ProviderTransactionReference;
if (IsPayPal(attempt) && string.IsNullOrWhiteSpace(captureReference))
    return await RejectAsync(providerEvent, attempt, success, PaymentSettlementOutcome.CaptureUnverified,
        "capture_reference_missing", dbNow, ct);
```

6. **Attempt đã ở trạng thái cuối → chỉ ACK.**

```csharp
// Tương đương: bước 6
if (attempt.Status is PaymentStatus.Paid or PaymentStatus.Refunded)
{
    await ResolveManualReviewArtifactsAsync(attempt.Id, dbNow, ct);
    attempt.RequiresManualReview = await db.PaymentExceptions.AnyAsync(x =>
        x.PaymentAttemptId == attempt.Id && x.Status == PaymentExceptionStatus.Pending
            && x.Type != PaymentExceptionTypes.PaymentRequiresManualReview
            && x.Type != PaymentExceptionTypes.AmountMismatch
            && x.RequiresManualReview, ct);
    attempt.NextReconciliationAt = null;
    if (!attempt.RequiresManualReview) attempt.ReconciliationNote = null;
    attempt.LastReconciledAt = dbNow;
    return await AcknowledgeAsync(providerEvent, attempt, PaymentSettlementOutcome.AlreadyResolved,
        attempt.Status.ToString(), ct, persistWithoutProviderEvent: true);
}
```

7. **Chặn bởi hồ sơ refund/late-success đang mở.**

```csharp
// Tương đương: bước 7
if (await db.PaymentExceptions.AnyAsync(x => x.PaymentAttemptId == attempt.Id
        && x.Status == PaymentExceptionStatus.Pending
        && (x.Type == PaymentExceptionTypes.LateSuccessRefundPending
            || x.Type == PaymentExceptionTypes.RefundPendingProviderConfirmation), ct))
    return await AcknowledgeAsync(providerEvent, attempt, PaymentSettlementOutcome.AlreadyResolved,
        "open_refund_or_late_success_exception", ct);
```

8. **Khóa đơn và đối chiếu snapshot.**

```csharp
// Tương đương: bước 8
attempt.ProviderTransactionReference = captureReference;

var order = await bookingState.LockOrderForPaymentAsync(attempt.OrderId, ct)
    ?? throw new InvalidOperationException($"Payment attempt {attempt.Id} references a missing order.");
if (attempt.AmountMinor != order.BuyerTotalMinor
    || !string.Equals(attempt.Currency, order.Currency, StringComparison.OrdinalIgnoreCase))
    return await RejectAsync(providerEvent, attempt, success, PaymentSettlementOutcome.AmountMismatch,
        "payment_attempt_order_snapshot_mismatch", dbNow, ct);
```

9. **Kiểm tra suất diễn còn bán và đơn còn hiệu lực.**

```csharp
// Tương đương: bước 9
var showIsSellable = await showAccessibility.IsSubscribableAsync(order.ShowId, ct);

if (!order.IsPendingPayment || order.ExpiresAt <= dbNow || !showIsSellable)
    return await ParkLateSuccessAsync(attempt, order, providerEvent, success, success.Source, dbNow, ct);
```

10. **Khóa hold và kiểm tra chủ sở hữu.**

```csharp
// Tương đương: bước 10
var hold = await bookingState.LockHoldForPaymentAsync(order.HoldId, ct);
if (hold.ActorId != order.ActorId)
    return await ParkLateSuccessAsync(attempt, order, providerEvent, success, "hold_actor_mismatch", dbNow, ct);

var seatIds = hold.Items.Where(x => x.InventoryUnitId.HasValue).Select(x => x.InventoryUnitId!.Value).ToArray();
var buckets = hold.Items.Where(x => x.BucketId.HasValue).GroupBy(x => x.BucketId!.Value)
    .ToDictionary(x => x.Key, x => x.Sum(i => i.Quantity));
```

11. **Bán tồn kho trong savepoint.**

```csharp
// Tương đương: bước 11
var transaction = db.Database.CurrentTransaction
    ?? throw new InvalidOperationException("Payment settlement transaction was not enlisted.");
await transaction.CreateSavepointAsync("before_inventory_sale", ct);
try
{
    await inventory.MarkSoldAsync(order.HoldId, dbNow, seatIds, buckets, ct);
}
catch (InvalidOperationException ex)
{
    await transaction.RollbackToSavepointAsync("before_inventory_sale", ct);
    logger.LogWarning(ex, "Verified payment for order {OrderId} arrived after inventory ownership was lost; parking for refund.", order.OrderId);
    return await ParkLateSuccessAsync(attempt, order, providerEvent, success, "inventory_ownership_lost", dbNow, ct);
}
catch (Exception ex) when (ex is DbUpdateException or NpgsqlException)
{
    await uow.RollbackAsync(ct);
    if (PostgresTransactionRetry.IsRetryable(ex)) throw;
    logger.LogError(ex, "Inventory sell failed for order {OrderId}; attempt {AttemptId} stays Pending for retry/manual review", order.OrderId, attempt.Id);
    return new PaymentSettlementResult(PaymentSettlementOutcome.InventoryUnavailable, attempt.Id, Detail: "inventory_not_owned");
}
await transaction.ReleaseSavepointAsync("before_inventory_sale", ct);
```

12. **Đánh dấu đơn Paid và phát outbox.**

```csharp
// Tương đương: bước 12
await bookingState.MarkPaidAsync(order.OrderId, order.HoldId, dbNow, ct);
attempt.Status = PaymentStatus.Paid;
attempt.PaidAt = dbNow;
attempt.NextReconciliationAt = null;
attempt.RequiresManualReview = false;
attempt.ReconciliationNote = null;
attempt.LastReconciledAt = dbNow;
await ResolveManualReviewArtifactsAsync(attempt.Id, dbNow, ct);
await outbox.WriteAsync("payment", attempt.Id.ToString(), "payment.confirmed",
    new { attemptId = attempt.Id, orderId = order.OrderId }, uow.Connection!, uow.Transaction, ct);

if (providerEvent is not null)
    providerEvent.ResponseJson = JsonSerializer.Serialize(new { status = "processed" }, Json);
await db.SaveChangesAsync(ct);
await uow.CommitAsync(ct);
return new PaymentSettlementResult(PaymentSettlementOutcome.Settled, attempt.Id, Detail: success.Source);
```

13. **Không có bước nào gọi PayPal sau commit.** Toàn bộ side effect ngoài nằm trong transaction (outbox), đúng contract của `PostgresTransactionRetry`.

---

## UC12-06 — Xem kết quả trở về từ cổng và trạng thái máy chủ

### 1. Tóm tắt chức năng

Use case hiển thị cho người mua trạng thái đơn sau khi quay về từ cổng thanh toán. Trang kết quả **không** dùng tham số trên URL của browser làm bằng chứng thanh toán: nó luôn đọc lại trạng thái từ API đơn hàng. Với PayPal, nguồn xác nhận là webhook đã xác minh; với VNPay (hiện không hoạt động) là IPN của server. Cách này bảo đảm một URL bị sửa tay không thể làm hiện `Paid`.

### 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC12-06 |
| Tên | Xem kết quả trở về từ cổng và trạng thái máy chủ |
| Mô tả | Hiển thị trạng thái đơn, số tiền và các bước tiếp theo sau khi người mua quay về từ cổng; trạng thái luôn lấy từ `GET /api/booking/orders/{id}`. |
| Tác nhân | Người mua vé |
| Mức độ ưu tiên | Cao |
| Tiền điều kiện | Người dùng đã đăng nhập và sở hữu đơn. Có `orderId` trong route. |
| Hậu điều kiện | Hiển thị trạng thái hiện hành của đơn. Không ghi dữ liệu. |
| Luồng chính | 1. `OrderStatusCard` nhận `orderId` từ route.<br>2. `refresh()` gọi `bookingApi.getOrder(orderId, signal)` → `GET /api/booking/orders/{id}`.<br>3. Thành công → `phase = "ready"`, lưu `OrderView`.<br>4. Thất bại → `phase = "error"`, lấy thông điệp lỗi.<br>5. Hiển thị mã đơn, nhãn trạng thái (`ORDER_STATUS_LABEL`), số tiền (`formatMinor`).<br>6. Huỷ request khi component unmount hoặc `orderId` đổi (dùng `AbortController`). |
| Luồng thay thế | A1. `phase === "loading"` và chưa có dữ liệu → hiển thị `LoadingState`.<br>A2. Request bị abort do đổi `orderId` → bỏ qua kết quả, không set state.<br>A3. Đơn đã `Paid` khi quay về: hiển thị `Paid`, không tự chuyển hướng sang bước khác ở component này.<br>A4. `isAwaitingVerification` (từ `checkout/checkoutFlow`) xác định nhánh "đang chờ xác nhận" — **Cần xác nhận** điều kiện cụ thể của hàm này vì catalog chỉ neo vào dòng 26 của `OrderStatusCard.tsx`. |
| Luồng ngoại lệ | E1. `getOrder` trả lỗi → `phase = "error"`, hiện `role="alert"` với thông điệp.<br>E2. Chưa đăng nhập → API trả 401, hiển thị lỗi.<br>E3. `orderId` không hợp lệ → API trả 400/404, hiển thị lỗi.<br>E4. Không có endpoint riêng cho UC12-06; lỗi phát sinh đều thuộc UC11-08. |
| Quy tắc nghiệp vụ | R1. Trạng thái hiển thị **luôn** đọc từ `GET /api/booking/orders/{id}`.<br>R2. Query param của browser (`vnp_ResponseCode`, `token`, `PayerID`, …) không phải bằng chứng thanh toán và không bao giờ được dùng để tự đánh `Paid`.<br>R3. Với PayPal, nguồn xác nhận là webhook đã verify (UC12-05); không phải trang return.<br>R4. Không tự suy diễn trạng thái từ việc URL có `token` hay không.<br>R5. `formatMinor` theo `order.currency` để tiền tệ và số tiền luôn khớp nhau. |
| Yêu cầu phi chức năng | P1. Yêu cầu đăng nhập (API đơn hàng là owner-scoped).<br>P2. `AbortController` huỷ request cũ khi `orderId` đổi hoặc component unmount.<br>P3. Không có polling tự động trong component này — **Cần xác nhận** nếu cần làm mới định kỳ, hiện `refresh` chỉ chạy một lần khi mount. |

### 3. Sequence diagram

![Sequence UC12-06 — Xem kết quả trở về từ cổng và trạng thái máy chủ](../../diagrams/sequence/by-usecase/seq-UC12-06.png)

*File nguồn: [seq-UC12-06.drawio](../../diagrams/sequence/by-usecase/seq-UC12-06.drawio) — 13 message.*

### 4. Bảng dữ liệu liên quan

UC12-06 **không đọc/ghi trực tiếp** bảng nào. Dữ liệu đi qua API đơn hàng (UC11-08).

| Nguồn dữ liệu | API | UC liên quan |
|---|---|---|
| Trạng thái và chi tiết đơn | `GET /api/booking/orders/{id}` | UC11-08 |

Bảng liên quan gián tiếp: `orders` (đọc), `order_items` (đọc kèm). Chi tiết cột đã nêu ở
[nhóm 11](nhom-11-giu-chon-dat-don.md).

**Không** đọc: `payment_attempts`, `payment_provider_events`, `payment_exceptions`,
`provider_fee_records`. Đây là chủ ý: client không cần và không được thấy trạng thái nội bộ của cổng.

### 5. Mapping hành động người dùng và database

#### 5.1. Không có endpoint riêng — dùng lại GET /api/booking/orders/{id}

- **Method/đường dẫn:** `GET /api/booking/orders/{id}` (không có route riêng cho UC12-06)
- **Handler:** `OrderStatusCard.refresh` → `bookingApi.getOrder` → `BookingPublicEndpoints.GetOrderAsync` → `BookingQueries.GetOrderAsync`
- **Quyền truy cập:** `RequireAuthorization()` trên nhóm `/api/booking` + rate limit `Read`.
- **Request:** `orderId` từ route.
- **Response:** `OrderView` (mã đơn, trạng thái hiệu lực, số tiền, tiền tệ, các dòng vé, tổng/phí/VAT, snapshot sự kiện/địa điểm).
- **Lỗi:** 400 (GUID sai), 401, 404.

Các bước theo thứ tự:

1. **Đọc đơn theo owner.**

```csharp
// Tương đương: bước 1
var order = await db.Orders
    .AsNoTracking()
    .Include(o => o.Items)
    .FirstOrDefaultAsync(o => o.Id == orderId && o.ActorId == actorId, ct);
return order is null ? null : ToView(order, await ReadDbNowAsync(ct));
```

2. **Tính trạng thái hiệu lực.**

```sql
-- Tương đương: bước 2
SELECT CURRENT_TIMESTAMP AS "Value";
```

3. **Đóng gói `OrderView`.** Trạng thái lấy từ `OrderStatusRules.EffectiveStatus(row.Status, row.ExpiresAt, dbNow)`, không dùng trực tiếp cột `Status` khi đã quá hạn.
4. **Client hiển thị.**

```tsx
// Tương đương: bước 4
const refresh = useCallback((signal?: AbortSignal) => {
  setPhase('loading');
  bookingApi.getOrder(orderId, signal)
    .then((value) => { if (signal?.aborted) return; setOrder(value); setPhase('ready'); })
    .catch((reason: unknown) => {
      if (signal?.aborted) return;
      setError(readError(reason)); setPhase('error');
    });
}, [orderId]);
```

5. **Kết thúc.** Không có lệnh ghi nào.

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
- Những chỗ chưa đủ căn cứ đã được đánh dấu **Cần xác nhận** thay vì suy diễn (UC12-06: điều kiện
  `isAwaitingVerification`, chính sách làm mới định kỳ).