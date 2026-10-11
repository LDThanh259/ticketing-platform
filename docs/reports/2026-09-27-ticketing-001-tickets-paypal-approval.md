# 2026-09-27 — TICKETING-001 phát hành vé từ `payment.confirmed` + khôi phục PayPal approval URL

**Phạm vi:** hai blocker backend còn lại của luồng mua vé. A) buyer mắc kẹt ở PayPal vì không lấy lại được approval URL. B) tiền đã thu đúng mà không có vé vì `payment.confirmed` không có consumer.

**Mức bằng chứng: LOCAL ONLY.** Toàn bộ kết quả dưới đây chạy trên máy dev với `docker compose -f production/docker-compose.yml up -d postgres` (PostgreSQL 16 local, port 5433). **Không** chạy sandbox PayPal, **không** có staging/production evidence, **không** deploy. Không dùng report này để kết luận production-readiness.

**Bổ sung sau:** mục **C — Snapshot ghế trên vé (D9/D10a)** được thêm ngày 2026-10-01 (cũng LOCAL ONLY); các mục A/B giữ nguyên như đã chạy ngày 2026-09-27.

---

## A. Khôi phục PayPal approval URL

### Vấn đề

PayPal chỉ trả `links[rel=approve]` trong response tạo order. Endpoint cũ:

- replay cùng `Idempotency-Key` → `200 {attemptId, redirectUrl: null}` — buyer không mở được PayPal;
- `Idempotency-Key` mới khi còn attempt `Pending` → `409 payment_attempt_active` — buyer bị chặn vĩnh viễn ở checkout (key hiện tại chỉ là `useRef` trong React, reload là sinh key mới).

Không thể dựng lại URL từ `ProviderReference`: token PayPal không suy ra được từ order id của hệ thống.

### Thay đổi

| File | Thay đổi | Vì sao |
|---|---|---|
| `Ticketing.Payment/Domain/PaymentAttempt.cs` | thêm `ProviderApprovalUrl` (string?) | Nguồn sự thật duy nhất để replay; là **secret của buyer** nên không log |
| `Ticketing.Payment/Persistence/PaymentDbContext.cs` | `HasMaxLength(2048)` | URL PayPal dài; tránh `text` không index được |
| `Ticketing.Payment/Persistence/Migrations/20260927103340_AddPaymentAttemptApprovalUrl.cs` | `ALTER TABLE payment_attempts ADD COLUMN "ProviderApprovalUrl" character varying(2048) NULL` | Nullable ⇒ dòng cũ giữ `NULL` = "hệ thống chưa từng lưu URL", không cần backfill giả |
| `Ticketing.Payment/Api/PaymentEndpoints.cs` | `CreatePayPalAttempt` + helper `AttemptResponse` | Xem contract bên dưới |
| `docs/api/openapi.yaml` | thêm path `/api/payments/paypal/attempts`, `PaypalAttemptResult`, `PaymentAttemptStatus`, `PaymentError` | Trước đó OpenAPI **không có** path `/api/payments/*` nào |
| `frontend/src/shared/api.generated.ts` | regenerate | byte-identical khi regenerate lại (generator đã khớp spec) |

### Contract mới

`POST /api/payments/paypal/attempts` — yêu cầu `Idempotency-Key` header, `X-XSRF-TOKEN`, session đăng nhập. **Không** nhận `actorId` từ client; server luôn resolve từ session.

| Tình huống | HTTP | Body |
|---|---|---|
| Tạo mới thành công | `201` | `{attemptId, provider, providerReference, status, redirectUrl}` |
| Replay cùng key, attempt Pending còn hạn, **có** URL | `200` | như trên — **cùng `attemptId`, cùng `redirectUrl`, không gọi provider lần 2** |
| Cùng key nhưng attempt thuộc **provider khác** | `409` | `idempotency_key_provider_mismatch` + `provider` + `retryWithNewIdempotencyKey: true` |
| Key mới, attempt Pending còn hạn của chính buyer | `200` | **cùng attempt, cùng URL** — buyer tiếp tục đúng approval đó (thay cho `409 payment_attempt_active`) |
| Attempt Pending còn hạn **không có** URL | `409` | `{error: "approval_url_unavailable", attemptId, status}` — không bịa URL |
| Attempt `Pending` **còn hạn**, provider **khác** (VD phiên VNPay đang mở) | `409` | `payment_attempt_active` + `provider` — nêu đích danh provider đang chặn; **không** đưa attempt đó vào `AttemptResponse` |
| Attempt `Expired`/`Paid`/`Refunded` | `200` | `redirectUrl: null` + `status` thật |
| Order của người khác / không tồn tại | `404` | không rò `attemptId`/`providerReference` |
| Order không trả được nữa | `409` | `order_not_payable` |
| Provider không xử lý được tiền tệ của order | `409` | `currency_not_supported` + `provider` + `currency`; **không** tạo attempt, **không** gọi provider |
| Lần trước fail khi tạo checkout | `409` | `checkout_creation_failed` + `retryWithNewIdempotencyKey: true` |
| Provider lỗi (network/timeout/HTTP/JSON) | `502` | attempt chuyển `Expired` + `checkout_creation_failed_no_approval_url`; **không** đánh `Paid`; **có log** |

Mọi nhánh "trả attempt cũ" đi qua `AttemptResponse` nên hành vi nhất quán, kể cả race khi INSERT thua (catch `DbUpdateException` → thử lại cùng-key, rồi `PendingAttemptResponseAsync` — **cùng quy tắc** với nhánh thường).

**Lọc provider (sửa sau review):** `IX_payment_attempts_OrderId_Pending` là UNIQUE trên `OrderId` lọc `Status='Pending'` ⇒ mỗi order chỉ có **tối đáy một** attempt Pending, bất kể provider. Vì vậy `PendingAttemptResponseAsync` chỉ cần **một** truy vấn và rẽ 2 nhánh: attempt PayPal của chính buyer còn hạn → trả approval đã lưu; mọi trường hợp còn lại (provider khác, đã hết hạn, actor khác) → `409 payment_attempt_active` kèm `provider`. Trước đó nhánh resume lọc theo `ActorId` nhưng **không** lọc `Provider`, nên attempt VNPay đi thẳng vào `AttemptResponse` và buyer nhận `approval_url_unavailable` — sai nguyên nhân và che mất việc phiên VNPay vẫn đang mở. **Ràng buộc replay theo provider (sửa sau review):** UNIQUE `(ActorId, OrderId, IdempotencyKey)` **không** phân biệt provider, nên một key chỉ dùng được cho một provider — nhưng cả hai route ban đầu tra replay bằng `(actor, order, key)` và không kiểm `Provider`. Hậu quả: route PayPal render attempt VNPay như của mình (lộ `attemptId`/`status` của provider khác + báo nhầm `approval_url_unavailable`); route VNPay tệ hơn — dựng URL bằng `vnpay.CreateUrl` từ `ProviderReference` của attempt PayPal và **trả cho buyer một link chết kèm token provider khác**. Nay cả hai route dùng `IsProviderMismatch` và trả `409 idempotency_key_provider_mismatch` (kèm `provider` và `retryWithNewIdempotencyKey: true` — gửi lại y hệt key vẫn hỏng, client phải sinh key mới). Ràng buộc này chỉ chặn **khác provider**: replay cùng provider vẫn chạy bình thường.

**Endpoint VNPay (`POST /api/payments/attempts`)** cũng trả kèm `provider` cho `payment_attempt_active` để hai chiều PayPal↔VNPay nhất quán.

### PayPal không hỗ trợ VND — guard tiền tệ (phát hiện qua 502 thật trên `localhost:3000`)

Buyer gọi `POST /api/payments/paypal/attempts` cho đơn VND nhận `502` envelope `code: 1502 "Bad gateway or upstream connection failure."`. Hai điều đã kiểm, không phải suy đoán:

1. **Body đó không phải của endpoint.** `CreatePayPalAttempt` trả `Results.StatusCode(502)` với body **rỗng**; `app.UseStatusCodePages` (`Program.cs:298`) viết đè mọi 4xx/5xx rỗng thành ProblemDetails. `ERR_1502` chỉ là message chung cho mã 1502, **không phải chẩn đoán** — nó nói "lỗi kết nối upstream" trong khi nguyên nhân không liên quan kết nối. Đây là lý do log không có gì để nhìn.
2. **Nguyên nhân thật — PayPal từ chối VND.** DB cho thấy đúng 2 attempt `Expired` / `checkout_creation_failed_no_approval_url` (nhánh lỗi provider chạy đúng, đơn vẫn `PendingPayment`). `PayPalAdapter.FormatAmount` là `(amountMinor / 100m).ToString("0.00")`, nên order `AmountMinor=10000, Currency=VND` đi ra thành `{"currency_code":"VND","value":"100.00"}`. Đã **loại trừ** network (DNS + TLS OK, 0.37s) và credential (`grant_type=client_credentials` trả token thật), rồi probe `POST /v2/checkout/orders` trên sandbox (được user cho phép, 1 order, không capture) — PayPal trả:

   ```
   HTTP 422 UNPROCESSABLE_ENTITY
   issue: CURRENCY_NOT_SUPPORTED   debug_id: ca41aa84b7a9a
   ```

Đây là lỗi **CẤU HÌNH tất định**: retry không bao giờ thành công. Trước đó nó đi qua nhánh `502` trông như lỗi tạm thời, mời người dùng "thử lại sau" — mỗi lần bấm lại lại đốt một idempotency key và tạo một dòng attempt rác (đúng 2 dòng rác trong DB của bạn chính là bằng chứng).

Sửa:
- `IPaymentProvider.SupportsCurrency(string)` — thuộc tính của **từng cổng**, đặt trên interface chứ không hardcode trong endpoint. `PayPalAdapter` khai báo danh sách loại tiền tệ PayPal dùng được (không có VND); `VnpayAdapter` không implement `IPaymentProvider` nên không đổi.
- Endpoint chặn **trước khi tạo attempt**, trả `409 { error: "currency_not_supported", provider, currency }`. Cố ý **không** gửi `retryWithNewIdempotencyKey`: key mới cũng hỏng y hệt, bảo client đừng xoay vô ích.
- Nhánh `502` giờ `logger.LogWarning` (category `PayPal.CreateAttempt`) kèm `AttemptId`, `OrderId`, `ActorId`, `AmountMinor`, `Currency`, `ex.Message`. **Không** log `RedirectUrl`/`ProviderApprovalUrl` — đó là secret của buyer. `ex.Message` của `PayPalAdapter` chỉ chứa mã HTTP (`"PayPal returned 422."`) hoặc tên property thiếu.

Chưa xử lý (cần quyết định sản phẩm, xem mục Gate): frontend vẫn **hiện** nút PayPal cho đơn VND và chỉ báo lỗi sau khi bấm. Về mặt hệ thống đã an toàn — không mất tiền, không tạo rác — nhưng nên ẩn nút khi `order.currency` không thuộc danh sách provider hỗ trợ.

### Frontend dùng thế nào

`bookingApi.ts`: `PaypalAttemptResult.redirectUrl: string | null`; thêm `PaymentErrorName` và `retryWithNewKey(error)`.
`CheckoutPage.tsx`:
- có `redirectUrl` → điều hướng, kể cả khi server replay attempt cũ ⇒ buyer vẫn vào **đúng** phiên PayPal đang dang dở;
- `redirectUrl === null` → hiện thông báo theo `status` thật, **không** điều hướng tới URL bịa;
- 409 `approval_url_unavailable` → thông báo riêng;
- 409 `payment_attempt_active` + `provider` → **gọi tên đích danh** provider đang giữ phiên ("Đơn này đang có một phiên thanh toán VNPay chưa hoàn tất…"), thay vì thông báo chung. Provider không nhận diện được (client mới hơn server) thì rơi về thông báo chung — không đoán;
- 409 `idempotency_key_provider_mismatch` → nói rõ key đã thuộc provider nào; cờ `retryWithNewIdempotencyKey` khiến khoá được xoay tự động nên lần bấm lại tạo được phiên mới;
- 409 `currency_not_supported` → nói cổng nào không hỗ trợ tiền tệ của đơn và mời chọn cổng khác. Cố ý **không** xoay khoá (server không gửi cờ retry): bấm lại chỉ dùng lại đúng khoá đó và chắc chắn hỏng y hệt;
- 409 `checkout_creation_failed` + cờ `retryWithNewIdempotencyKey` → rotate key để lần bấm sau tạo được phiên mới (trước đó key `useRef` bị kẹt vĩnh viễn).

Sửa thêm `apiClient.v2.ts`: khi body lỗi là `{error: "...", <field khác>}`, client trước đó chỉ giữ lại chuỗi `error` và **vứt mất** field anh em → cờ `retryWithNewIdempotencyKey` không bao giờ tới được UI. Nay giữ nguyên object.

---

## B. Phát hành vé từ `payment.confirmed`

### Thay đổi

| File | Thay đổi | Vì sao |
|---|---|---|
| `Ticketing.Ticketing/Domain/Ticket.cs` | `Ticket` + `OrderItemLink` | `OrderItemLink` chỉ để sinh **FK thật** sang `order_items`, không tạo bảng riêng |
| `Ticketing.Ticketing/Domain/TicketStatus.cs` | chỉ `Issued` | `Revoked`/`CheckedIn` thuộc TICKETING-003/Admission, chưa triển khai |
| `Ticketing.Ticketing/Persistence/TicketingDbContext.cs` + `TicketingDbContextFactory.cs` | DbContext + migration | Thay placeholder |
| `Ticketing.Ticketing/Persistence/Migrations/20260927103809_InitialTicketingSchema.cs` | tạo bảng `tickets` | Xem DDL bên dưới |
| `Ticketing.Ticketing/Application/TicketIssuer.cs` | `ITicketIssuer.IssueForPaidOrderAsync` | Nguồn sự thật = DB, không phải payload |
| `Ticketing.Ticketing/Application/PaymentConfirmedConsumer.cs` | consumer thật | Đăng ký tại composition root |
| `Ticketing.Ticketing/Application/TicketQueries.cs` | keyset pagination | Buyer đọc vé của chính mình |
| `Ticketing.Ticketing/Api/TicketingEndpoints.cs` | `GET /api/v1/me/tickets` | Khớp sẵn path `/me/tickets` trong `openapi.yaml` (server `/api/v1`) — **không** tạo route thay thế |
| `Ticketing.Ticketing/TicketingModuleExtensions.cs` | đăng ký DbContext + issuer + consumer + queries | Composition root |
| `Ticketing.Api/Program.cs` | `MapTicketingEndpoints()` + `TicketingDbContext.Database.MigrateAsync()` **sau** Payment | `tickets` có FK sang `order_items` ⇒ Ticketing phải migrate sau Booking |
| `Ticketing.Ticketing/Ticketing.Ticketing.csproj` | + ref `Ticketing.Booking`, + Npgsql/InMemory/Design | Trước đó project không có package EF nào |

### DDL thực tế (đã verify trên PostgreSQL 16)

```
tickets(Id uuid PK, OrderItemId uuid NOT NULL, Ordinal int NOT NULL, ShowId uuid NOT NULL,
        ActorId uuid NOT NULL, Status varchar(32) NOT NULL, TokenVersion int NOT NULL,
        CreatedAt timestamptz NOT NULL)
  FK_tickets_order_items_OrderItemId  FOREIGN KEY (OrderItemId) REFERENCES order_items(Id) ON DELETE RESTRICT
  chk_ticket_ordinal                  CHECK (Ordinal > 0)
  IX_tickets_OrderItemId_Ordinal      UNIQUE (OrderItemId, Ordinal)   ← chống vé trùng
  IX_tickets_ActorId_CreatedAt        (ActorId, CreatedAt)
  IX_tickets_ShowId                   (ShowId)
```

Khớp đúng hợp đồng `docs/00-tong-quan/hop-dong-chung.md:48`.

### Consumer

- **Event:** `payment.confirmed`, producer `PaymentSettlementService`, payload `new { attemptId, orderId }` (ghi trong **cùng transaction** với transition `order → Paid`).
- **Tên consumer:** `ticketing:payment-confirmed`.
- **Quy tắc:** chỉ phát khi DB xác nhận `order.Status == Paid && PaidAt != null`; lấy `ShowId` từ `hold`, `ActorId` từ `order`, số vé từ `order_items.Quantity`. **Không** tin amount/actor/item từ frontend hay provider.
- **Identity:** `Id` = UUIDv5-SHA256 ổn định từ `(orderItemId, ordinal)` ⇒ replay trả về đúng vé cũ, không sinh vé mới. `Ordinal` đánh số **trong từng order item** (khớp unique key).

### Ba lớp chống vé trùng

1. **Deterministic id** — `(orderItemId, ordinal)` → cùng `Id`.
2. **UNIQUE `(OrderItemId, Ordinal)`** ở DB — ràng buộc thật, không phải check ở tầng application.
3. **`SELECT ... FOR UPDATE` trên `orders`** — serialize hai consumer/replica chạy song song; kèm đọc `(OrderItemId, Ordinal)` đã có rồi để chỉ insert phần thiếu.

Ngoài ra consumer chỉ chạy khi `Status == Paid`; lỗi dữ liệu (order không tồn tại / không Paid / thiếu hold / thiếu item / `Quantity <= 0`) → `OutboxPermanentException` (**quarantine**), lỗi hạ tầng → nổi lên để `OutboxWorker` backoff-retry. Không nuốt exception, không đánh dấu event thành công khi phát hành chưa xong.

### Đọc vé

`GET /api/v1/me/tickets?limit&cursor` → `{items, nextCursor, hasMore}`. Owner scope nằm trong điều kiện SQL; cursor là id vé đã trả, anchor cũng scope theo actor; cursor rác/của người khác → **trang rỗng, không 404** (không rò sự tồn tại). `tickets` và `order_items` khác `DbContext` nên EF không dịch được cross-context join ⇒ đọc trang vé trước (bounded `limit+1`) rồi lấy `orderId` bằng **một** truy vấn `IN`; không N+1.

### Sửa hợp đồng OpenAPI (cần review)

`Ticket` schema cũ khai báo `ticketCode` và `eventId` — **bảng `tickets` không có hai cột đó** (mã vé/QR ký thuộc TICKETING-002). Đã sửa thành `{ticketId, orderId, orderItemId, ordinal, showId, status, tokenVersion, createdAt}` với `TicketStatus = [Issued]`. Đây là **thay đổi contract so với tài liệu cũ**, cần người review xác nhận; chưa có client nào dùng `ticketCode`/`eventId`.

---

## C. Snapshot ghế trên vé (D9/D10a) — bổ sung 2026-10-01

**Mức bằng chứng: LOCAL ONLY.** Toàn bộ mục C chạy trên PostgreSQL 16 local (`production/docker-compose.yml`, `postgres:16-alpine`, port 5433) với các DB scratch riêng của test (`ticketing_ticketing_test`, DB của `BookingPublicApiFixture`). **Không** có staging/production, **không** rehearsal migration/rollback trên DB dùng chung, **không** deploy. Không dùng mục này để kết luận production-readiness.

**Quyết định đã chốt:** D9 (vé reserved snapshot `InventoryUnitId`/`SeatLabel`/`SectionId`/`MapVersionId`, vé GA để `NULL`, ghế **không** nằm trong QR) và D10a (Booking giữ allocation bền vững, chụp metadata lúc tạo order; Ticketing chỉ đọc allocation qua contract Booking rồi chép). Giá trị/ngày/nhóm duyệt nằm ở [decision backlog](../product/decision-backlog.md); phần này chỉ ghi bằng chứng triển khai, **không** mở lại quyết định.

### Schema (migration additive)

| Migration | Module | Nội dung |
|---|---|---|
| `20260930163229_AddTicketSeatSnapshot` | Ticketing | thêm 4 cột nullable trên `tickets` + UNIQUE `(ShowId, InventoryUnitId)` có filter `"InventoryUnitId" IS NOT NULL` (`ux_tickets_ShowId_InventoryUnitId`) — một ghế không thể nằm trên hai vé của cùng show |
| `20261001155110_AddOrderItemSeatAllocation` | Booking | `hold_items.SelectionOrdinal` (thứ tự khách chọn, dòng GA để `NULL`) + bảng `order_item_seat_allocations(id, order_item_id, ticket_ordinal, inventory_unit_id, seat_label, section_id, map_version_id)`, CHECK `ticket_ordinal > 0`, UNIQUE `(order_item_id, ticket_ordinal)`, UNIQUE `inventory_unit_id`, FK `order_item_id` ON DELETE CASCADE |

Cột nullable nên **vé đã phát hành trước đó giữ `NULL`** (= chưa có snapshot), không cần backfill. Allocation trỏ `order_items` chứ không trỏ `hold_items` nên sống sót sau khi hold hết hạn/bị reclaim.

### Ghi snapshot

1. `CreateHoldHandler` gán `SelectionOrdinal` theo đúng thứ tự khách chọn ghế — đây là nguồn duy nhất để sau này gán ghế cho từng vé; **không** bao giờ suy ghế bằng cách sắp xếp id.
2. `CreateOrderHandler` ghi `OrderItemSeatAllocation` **trong cùng transaction** tạo order, `TicketOrdinal` theo `SelectionOrdinal`. Metadata ghế chỉ lấy qua contract ổn định: `IInventoryItemMetadataReader` (Inventory) + `ICatalogShowMapReader` / `ICatalogTicketTypeReader` (Catalog) — **không** đọc DbContext nội bộ của module khác.
3. **Dừng trước khi ghi order** (không tạo order thiếu snapshot rồi mới dừng lúc phát hành) khi: ghế reserved không xác định được `SectionId`, show không có map version, hold cũ không có `SelectionOrdinal`, hoặc số allocation của một dòng lệch `Quantity`.
4. `TicketIssuer` đọc allocation qua `IOrderSeatAllocationReader` rồi chép 4 cột; **không** tra `Show.MapVersionId` hiện tại (show có thể đã bỏ/đổi map sau khi mua). Vé GA giữ cả bốn cột `NULL`. Allocation lệch số vé ⇒ `OutboxPermanentException` ⇒ dừng issuance, không phát vé thiếu snapshot.

### Test (đã chạy local, xanh — không rerun trong đợt đối chiếu này)

- `BookingSeatAllocationTests` (`Ticketing.InventoryBooking.Tests`, PostgreSQL thật): allocation bám thứ tự khách chọn (yêu cầu ngược thứ tự seat/id); allocation còn nguyên sau khi xóa hết `hold_items`; không lấy ghế của hold khác; GA không có dòng allocation; order hỗn hợp chỉ cấp ghế cho hạng ghế; UNIQUE `inventory_unit_id` chặn một ghế thuộc hai dòng; từ chối checkout khi hold không có `SelectionOrdinal`; allocation mang `SectionId`/`MapVersionId` đúng giá trị contract trả về; từ chối tạo order khi show không có map version và khi ghế reserved không có section — cả hai khẳng định **không còn order lẫn allocation nào** được ghi.
- `TicketIssuancePostgresTests`: vé reserved chép đúng snapshot lúc mua (kể cả `MapVersionId`), phát hành lại không tạo vé thêm và không đổi snapshot; vé GA để cả bốn cột `NULL`; số allocation lệch số vé ⇒ `OutboxPermanentException` và **không** có vé nào được ghi.

### Chưa làm và rủi ro còn lại

- **Read/check-in chưa đọc ghế.** `GET /api/v1/me/tickets` và schema `Ticket` trong `docs/api/openapi.yaml` **không** có trường ghế; `TicketQueries` không đụng tới 4 cột mới. Đưa ghế vào contract đọc/check-in là **Prompt 9** (D1 đã chốt route/idempotency nhưng phần đọc chưa có, còn chờ D4/D6/D8/D11). Không được coi là đã hiển thị ghế ở check-in.
- **Vé reserved mất allocation không bị chặn.** Issuer dừng khi số allocation **> 0** nhưng lệch số vé; một dòng order **không có dòng allocation nào** được coi là vé GA — đúng câu chốt D10a rằng "số allocation == `Quantity` là đủ để biết dòng đó là reserved hay GA", và issuer không được tự tra Catalog để phân biệt. Hệ quả cần nêu ở Prompt 9: check-in không được suy "ghế" chỉ từ cột ghế `NULL`.
- **`Down` của cả hai migration là destructive**: xóa bảng `order_item_seat_allocations` và 4 cột trên `tickets` ⇒ mất dữ liệu snapshot thật. Ưu tiên **rollback binary giữ schema** hoặc roll-forward; chỉ chạy `database update 0` trên DB scratch rỗng.
- **Chưa** rehearsal migration/rollback trên DB dùng chung, **chưa** kiểm tra tương thích N-1, **chưa** staging.

---

## Test đã chạy

### Backend — `.\scripts\test.ps1` (một process mỗi suite)

| Suite | Kết quả |
|---|---|
| Ticketing.Catalog.Tests | 116 passed |
| Ticketing.MapDefinition.Tests | 65 passed |
| Ticketing.Media.Tests | 107 passed |
| **Ticketing.Api.Tests** | **467 passed** (413 baseline + **54 mới**) |
| Ticketing.InventoryBooking.Tests | 179 passed |
| **Tổng** | **934 passed, 0 failed, 0 skipped** |

Không có failure nào ở baseline. **0 skipped** ⇒ 17 test PostgreSQL (ghi trong `TicketIssuancePostgresTests` / `PaymentConfirmedConsumerTests`) **thực sự chạy**, không phải skip.

**Mới — PayPal (`PayPalApprovalUrlTests`, 24 test, HTTP + provider double):** lần đầu trả URL và lưu DB; replay cùng key trả đúng `attemptId`/URL, `CheckoutCalls == 1`, đúng 1 dòng DB; key mới khi Pending → `200` cùng attempt/URL, amount không đổi, không gọi provider; buyer khác → `404`, không có `redirectUrl`/`attemptId`/`providerReference`; buyer khác capture bằng token của chủ order → `404`, attempt không bị đụng; Pending không URL (cả key cũ lẫn key mới) → `409 approval_url_unavailable`, order vẫn `PendingPayment`, không `Paid`; attempt `Expired`/`Paid`/`Refunded` → `200` `redirectUrl: null`, không gọi provider; provider lỗi → `502`, attempt `Expired`, không `Paid`; **attempt VNPay đang hạn** → `409 payment_attempt_active` + `provider: "VNPay"` (không phải `approval_url_unavailable`), không gọi PayPal, không tạo attempt; **attempt VNPay đã hết hạn** vẫn chặn với cùng thông điệp; **attempt PayPal mang `ActorId` khác** không bao giờ được trả làm approval của buyer này; **cùng key đã dùng cho VNPay** → `409 idempotency_key_provider_mismatch` + `provider: "VNPay"`, không lộ `attemptId`/`redirectUrl`/`providerReference`; **cùng key đã dùng cho PayPal, gọi route VNPay** → `409` tương tự, **không** nhận URL VNPay dựng từ reference của PayPal; **key mới sau khi bị chặn** tạo được phiên PayPal thật (`201`) — chặn không kẹt vĩnh viễn buyer; **cùng key cùng provider** vẫn replay `200` bình thường (ràng buộc không nuốt mất replay hợp lệ); **VND** → `409 currency_not_supported` + `provider`/`currency`, `CheckoutCalls == 0`, **0 dòng attempt**, **không** có cờ `retryWithNewIdempotencyKey`, order vẫn `PendingPayment`/`PaidAt = null`; **USD** vẫn tạo checkout bình thường (`201`) — guard không chặn nhầm; adapter tự khai báo không hỗ trợ VND và vẫn hỗ trợ USD (case-insensitive); **đăng ký production** dựng lại `AddPaymentModule` thật và resolve ra đúng `PayPalAdapter` — test endpoint dùng double nên không tự đi qua adapter, test này khép kín khoảng trống composition.

> Test đã được kiểm chứng là **bắt đúng lỗi**, không chỉ xanh: vô hiệu hoá `IsProviderMismatch` ⇒ 3 test provider-mismatch FAIL; vô hiệu hoá `SupportsCurrency` ⇒ `PayPalAdapter_DoesNotClaimToSupportVnd` FAIL. Cả hai đã bỏ lại và pass.

**Mới — phát hành vé (PostgreSQL thật):** chỉ `Paid` phát hành; số vé = tổng `quantity`, ordinal `1..n` trong từng item; `PendingPayment`/`Expired`/`Cancelled`/`LateSuccessRefundPending` → không vé + `OutboxPermanentException`; order không tồn tại → permanent; `Quantity <= 0` → permanent; replay → `Created == 0`, đúng `Id` cũ; phát hành dở rồi chạy lại → hoàn tất mà không trùng; **hai issuer chạy song song** (2 connection, 2 transaction) → đúng 5 vé, 0 trùng; raw SQL insert trùng `(order_item_id, ordinal)` → `PostgresException` (chứng minh constraint, không đi qua application); FK chặn vé trỏ `order_item` không tồn tại; `TicketId` deterministic; read path: cursor keyset trên Npgsql, mỗi vé đúng 1 lần, không lọt vé người khác; cursor rác → trang rỗng.

**Mới — consumer:** payload JSON hỏng / `null` / thiếu `orderId` / `orderId` null-rổng → `OutboxPermanentException`; payload hợp lệ → gọi issuer đúng `orderId`; lỗi issuer nổi lên (không nuốt). Tích hợp `RoutingOutboxPublisher` thật: inbox chết **sau khi vé đã commit** ⇒ message không bị coi là processed, vé không mất, retry lại không sinh vé trùng, giao lại lần ba bị inbox chặn.

> **Bug thật do test phát hiện:** consumer ban đầu deserialize bằng `JsonSerializer.Deserialize` mặc định — **case-sensitive**. Outbox serialize payload nguyên xi nên JSON ra camelCase (`orderId`), còn record dùng PascalCase (`OrderId`) ⇒ **mọi message thật sẽ bị quarantine và không vé nào được phát hành**. Đã sửa bằng `PropertyNameCaseInsensitive = true` + test `ValidPayload_DelegatesToTheIssuer`.

**Mới — đọc vé (HTTP, InMemory):** chưa đăng nhập → `401`; buyer thấy đúng vé của mình; client tự truyền `actorId` của người khác → bị bỏ qua, chỉ thấy vé mình; tài khoản trống → `{items: []}`; `limit=1` + cursor duyệt hết 3 vé không lặp/mất; cursor rác/của người khác → `200` trang rỗng.

### Frontend

- `npm run typecheck` — sạch.
- `npx vitest run` — **296 passed / 3 failed**. 3 lỗi **có sẵn từ trước phiên này**, nằm ở `src/catalog/EventDetailPage.test.tsx` (map render), **không phải do thay đổi này**: đã chứng minh bằng cách revert `apiClient.v2.ts` + `apiTypes.ts` về `HEAD` → vẫn đúng 3 lỗi đó. File nằm trong khối việc chưa commit của người khác, không sửa.
- `CheckoutPage.test.tsx` — 25/25 pass (8 test mới: PayPal replay, `approval_url_unavailable`, rotate key, nhắc tên provider đang chặn, fallback provider lạ, key đã thuộc provider khác + hồi phục, và `currency_not_supported` không xoay khoá).
- `scripts/check-openapi-client.ps1` — **ĐỎ, nhưng đã đỏ từ baseline**: script so `api.generated.ts` với `HEAD`, mà file này vốn đã dirty chưa commit trước phiên này. Đã xác minh **generator ổn định**: regenerate hai lần cho file **giống hệt nhau** (SHA-256 không đổi). Gate sẽ xanh khi commit.

### Migration

Trên PostgreSQL 16 local, DB sạch `ticketing_migrate_check`:
- `has-pending-model-changes` PASS cho cả Ticketing, Booking, Payment.
- Apply toàn bộ migration PASS ("EF migrations applied"); `\d tickets` xác nhận đúng PK/FK/UNIQUE/CHECK/index nêu trên; `payment_attempts.ProviderApprovalUrl varchar(2048) NULL`.
- **Rehearsal rollback:** `database update 0` cho cả hai migration mới — `tickets` bị drop, cột approval bị drop, không lỗi. Apply lại PASS (4 index + 1 cột). DB scratch đã drop sau đó.

**Chưa** rehearsal trên DB có dữ liệu thật, **chưa** N-1 compatibility, **chưa** canary.

---

## Phân loại bằng chứng

| Loại | Trạng thái |
|---|---|
| **Local (mới, chạy hôm nay)** | 934 test backend (17 Postgres thật), 296/3 test frontend, typecheck, migration up/down trên PostgreSQL 16 local |
| **Local (bổ sung 2026-10-01 — mục C)** | Migration Booking `20261001155110` + Ticketing `20260930163229` chạy qua fixture PostgreSQL thật; `BookingSeatAllocationTests` + `TicketIssuancePostgresTests` xanh; `dotnet build Ticketing.Api` 0 error. Vẫn là **LOCAL**, không phải staging |
| **Sandbox PayPal lịch sử** | Báo cáo 2026-09-17; **không** chạy lại trong phiên này. Bằng chứng PayPal mới ở trên là với provider double, không phải PayPal thật |
| **Sandbox mới** | **Không có** |
| **Staging / production** | **Không có** |

### Bằng chứng PayPal sandbox mới (2026-09-27, được user cho phép)

Đây là lần chạy PayPal sandbox đầu tiên trong phiên này, chỉ để chẩn đoán 502: **1** lệnh `POST /v2/checkout/orders` với đúng payload adapter gửi cho đơn VND, trả `422 CURRENCY_NOT_SUPPORTED` (`debug_id: ca41aa84b7a9a`). **Không** capture, **không** charge, **không** có payment nào. Cùng lúc đó có một OAuth `client_credentials` (token ngắn hạn) để xác nhận credential. Ngoài ra không có giao dịch PayPal nào khác — luồng mua hàng end-to-end vẫn **chưa** được chạy trên PayPal thật.

---

## Gate còn lại

**Không** kết luận production-ready. Unit/integration test local + bằng chứng sandbox lịch sử **không đủ** để đóng go-live. Còn thiếu:

1. **`payment.refunded` chưa có consumer** ⇒ **chưa thu hồi được vé khi hoàn tiền**. Đây là hệ quả trực tiếp của việc đã phát hành vé: buyer được vé nhưng chưa có đường vô hiệu hoá nó. Gate: TICKETING-003 (revoke/void, phân biệt vé đã check-in, thu hồi qua hàng đợi operator) — **nằm ngoài phạm vi task này**.
2. **`payment.late_success_refund_pending` chưa có consumer** ⇒ chưa có thông báo vận hành có SLA/alert.
3. **TICKETING-002** — chưa có QR/token ký (có `TokenVersion` trong schema nhưng chưa dùng), chưa có trang xem vé cho buyer ngoài API.
4. **Admission/check-in** — chưa có; Admission phải đọc trạng thái vé ở DB.
5. **PayPal approval URL đã hết hạn** — khoảng trống còn lại: nếu tiến trình chết sau khi PayPal tạo order nhưng trước khi lưu reference + URL, attempt `Pending` không có URL ⇒ `409 approval_url_unavailable`. Chưa tự phục hồi được (PayPal không có API lấy lại approval link cũ). Đã ghi rõ trong OpenAPI.
6. **Staging** — chưa có: webhook PayPal thật end-to-end, migration/rollback trên DB dùng chung, smoke 2 replica, quan sát outbox backlog/quarantine.
7. **`docs/api/openapi.yaml`** — thay đổi `Ticket` schema (bỏ `ticketCode`/`eventId`) cần người review xác nhận.
8. **PayPal chưa dùng được với VND — cần quyết định sản phẩm.** Guard đã chặn an toàn ở server (409 rõ ràng, không tạo rác), nhưng:
   - Frontend **vẫn hiện nút PayPal** cho đơn VND và chỉ báo lỗi sau khi bấm. Nên ẩn nút khi `order.currency` không thuộc danh sách provider hỗ trợ — cần một nguồn danh sách capability dùng chung giữa FE/BE, chưa có.
   - `FormatAmount` giả định mọi tiền tệ có 2 chữ số thập phân. Đúng cho PayPal (VND không nằm trong danh sách), nhưng nếu sau này bật tiền tệ 0 chữ số (JPY, KRW đã có trong danh sách PayPal) thì code sẽ sai âm thầm. Cần bảng số chữ số thập phân theo từng tiền tệ trước khi mở rộng.
   - Toàn hệ thống khai báo `const: VND` trong OpenAPI, nên **hiện tại PayPal không thể thành công với bất kỳ đơn nào**. Nếu PayPal chỉ dùng cho sự kiện USD thì cần tách rõ phạm vi đó.
9. **Snapshot ghế (mục C) mới chỉ có evidence LOCAL.** Write-side đã xong và xanh trên PostgreSQL 16 local, nhưng còn thiếu: rehearsal migration/rollback trên DB dùng chung, tương thích N-1, staging evidence, và phần **đọc** ghế ở check-in (Prompt 9 — D1 đã chốt contract nhưng phần đọc chưa có). `Down` của hai migration seat snapshot là destructive nên rollback phải ưu tiên binary/roll-forward.
