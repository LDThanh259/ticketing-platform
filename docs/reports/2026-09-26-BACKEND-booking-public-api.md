# BACKEND — Public Booking API (BOOKING-003..007)

Ngày: 2026-09-26 · Branch: `backend-booking-public-api` (từ `develop`) · Commit: `backend: expose public booking endpoints`

## Phạm vi

Hoàn tất Booking API public để luồng buyer journey đã dựng ở frontend gọi được backend thật.
Không sửa frontend, không sửa luồng Payment, không mở rộng endpoint admin-only.
`POST /internal/holds/{holdId}/confirm` giữ nguyên.

## Route đã mount

Mount tại `production/backend/src/Ticketing.Api/Program.cs` → `app.MapBookingPublicEndpoints()`.
Nhóm `/api/booking` bọc `.RequireAuthorization().WithTags("Booking")`.

| Method | Path | Thành công | Handler |
|---|---|---|---|
| POST | `/api/booking/holds` | 201 tạo mới / 200 idempotent replay | `CreateHoldHandler` |
| GET | `/api/booking/holds/{id:guid}` | 200 | `BookingQueries.GetHoldAsync` |
| DELETE | `/api/booking/holds/{id:guid}` | 200 idempotent | `CancelHoldHandler` |
| POST | `/api/booking/orders` | 201 tạo mới / 200 idempotent replay | `CreateOrderHandler` |
| GET | `/api/booking/orders?page=&pageSize=` | 200 | `BookingQueries.ListOrdersAsync` |
| GET | `/api/booking/orders/{id:guid}` | 200 | `BookingQueries.GetOrderAsync` |

File mới: `Api/BookingPublicEndpoints.cs`, `Api/BookingContracts.cs`, `Api/BookingProblem.cs`,
`Application/Commands/BookingIdempotencyStore.cs`, `Application/Commands/CancelHoldHandler.cs`,
`Application/Commands/CreateOrderHandler.cs`, `Application/Queries/BookingQueries.cs`.

## Contract đã chốt

Wire DTO nằm ở `Api/BookingContracts.cs`; mô tả đầy đủ ở
`docs/module-booking/02-ky-thuat.md` § [Public Booking API](F:/Learn/ticketing-platform/docs/module-booking/02-ky-thuat.md) và
`docs/api/openapi.yaml` (`/api/booking/*`).

- **Request tạo hold**: `{ showId, seats:[{inventoryUnitId}], gaItems:[{bucketId,quantity}] }`.
  Không có `selection`/`mode`. Giỏ rỗng, `quantity <= 0`, id rỗng → 400.
  Ghế lặp trong một request → 400 `DUPLICATE_SEAT_IN_REQUEST`; GA cùng bucket được gộp cộng.
- **201 vs 200**: 201 kèm `Location` khi tạo mới; 200 khi idempotent replay. Cùng shape
  `{ holdId, expiresAt, serverTime }`. Replay trả **cùng `holdId` và cùng `expiresAt` thật của
  hold** (đọc lại từ bảng `holds`), không phải `ExpiresAt` 24h của bản ghi idempotency.
- **GET hold**: `{ id, showId, status, effectiveStatus, expiresAt, serverTime, items[] }`.
  `status` = trạng thái lưu trong DB; `effectiveStatus` = `Expired` khi `Active` mà quá deadline,
  cả hai đọc cùng một `SELECT NOW()` nên không lệch nhau. GET không gia hạn hold.
- **DELETE hold** trả 200 `{ holdId, status }` (không phải 204) — frontend đọc body.
- **POST order**: `{ holdId, buyer:{fullName,email,phone}, termsAccepted, termsVersion, acceptedTotal }`
  → `OrderView { orderId, holdId, status, amountMinor, currency, expiresAt, createdAt, items[] }`.
  `amountMinor` là **số nguyên đồng VND** do server tính từ Catalog; `acceptedTotal` chỉ để so
  sánh, không bao giờ tin vào.
- **GET orders**: envelope phẳng `{ items, totalCount, page, pageSize }`, sort `createdAt desc, id desc`,
  `page < 1 → 1`, `pageSize <= 0 → 20`, còn lại clamp `1..100`. Không bọc `ApiResponse<T>`, không
  dùng `PagedResult<T>` (DTO đó tên field là `pageNumber`).

  > **Lệch envelope duy nhất so với `hop-dong-chung.md`, và có chủ ý.** Đã kiểm tra code thật:
  > `hop-dong-chung.md` nói *"Controller **phần lớn** dùng `ApiResponse<T>`"* — đúng với các
  > module Controller (Catalog/Media/Identity/Notification/MapDefinition). Nhưng lớp minimal API
  > mới hơn không dùng: `PaymentEndpoints.cs:82` trả `Results.Ok(new { items, total, page, pageSize })`
  > phẳng, `InventoryEndpoints.cs` và `BookingInternalEndpoints.cs` (chính module này) tương tự.
  > Booking nằm trong cùng lớp đó nên theo cùng cách. `hop-dong-chung.md:13` cho phép lệch khi
  > tài liệu từng endpoint ghi rõ và có kiểm thử — mục này là nơi ghi rõ, 44 test khoá hình dạng.
  > Frontend chịu được cả hai: `apiClient.v2.ts:109` chỉ unwrap `data` **khi** body có key `data`.
  > Thống nhất toàn hệ thống về `ApiResponse<T>` nên là một đợt riêng có contract test, không gộp
  > vào task này.
- **Ranh giới PII**: `OrderView` cố tình **không** có `showId`, `paidAt`, `actorId`, idempotency key,
  buyer PII, thông tin payment instrument hay gateway. Test kiểm bằng cách assert các khoá đó
  không xuất hiện trong raw response.

## Auth, owner scope, idempotency

- Actor lấy từ `ICurrentUserContext` (session `ticketing_session` → claim `sub`), **không bao giờ**
  từ body. DTO không khai báo field actor; client gửi thêm `actorId`/`userId`/`buyer` bị bỏ qua.
- Owner scope nằm trong điều kiện SQL (`WHERE Id = @id AND ActorId = @actor`), kể cả câu
  `SELECT ... FOR UPDATE` — không khóa được row của người khác. "Không tồn tại" và "thuộc actor
  khác" trả **cùng một 404** với cùng `message`/`detail`/`errorCode`.
- `Idempotency-Key` bắt buộc (1..255 ký tự) cho hai POST. Khóa = SHA-256 của
  `operation + actorId + keyHash`, unique `(Scope, ActorId, KeyHash)`. Fingerprint **canonical**:
  ghế distinct đã sort, GA đã gộp/sort — cùng lựa chọn gửi lại với thứ tự khác vẫn replay.
- Serialize bằng `pg_try_advisory_xact_lock` không blocking: attempt thứ hai nhận
  `CONCURRENT_MODIFICATION` + `Retry-After: 1`; retry **cùng key**. Bản ghi `Processing` nằm
  cùng transaction nên không bao giờ commit ở trạng thái treo.
- Retention 24h: bản ghi `ExpiresAt <= now()` bị xoá trong chính transaction đang xử lý trước
  khi quyết định replay/conflict, giải phóng unique `(Scope, ActorId, KeyHash)` để client tái
  dùng được key của chính mình. So sánh dùng `dbNow` của DB.
- Scope tách riêng: `holds:create` (giữ nguyên giá trị cũ để không phá dữ liệu idempotency đang có)
  và `orders:create`. Retention 24h.

## Phân biệt "thất bại chắc chắn" và "kết quả chưa rõ"

Cả hai đều là HTTP 409 nhưng ngữ nghĩa khác hẳn — đây là điều kiện để client không hiểu nhầm
một attempt chưa có kết quả thành thất bại chắc chắn:

| errorCode | Nghĩa | Client |
|---|---|---|
| `INVENTORY_UNAVAILABLE` (5004) | Chắc chắn thất bại, all-or-nothing, không giữ sót ghế | Sửa lựa chọn / key mới |
| `HOLD_EXPIRED` (5002) | Chắc chắn thất bại | Tạo hold mới |
| `PRICE_CHANGED` (5003) | Chắc chắn thất bại, Problem Details mang `amountMinor`+`currency` mới | Hiển thị lại tổng, khách xác nhận, gọi lại |
| `ORDER_ALREADY_CREATED` (5010) | Hold đã có order sống | Mở order đã có |
| `HOLD_NOT_ACTIVE` (5011) | Hold `Cancelled`/`Expired` | Tạo hold mới |
| `IDEMPOTENCY_KEY_REUSED` (5005) | Cùng key, payload khác | Key mới cho payload mới |
| `CONCURRENT_MODIFICATION` (5006) | **Kết quả chưa rõ** — attempt trước cùng key còn chạy | Retry lại **cùng key** |

`errorCode` là extension member dạng string; `problem.code` giữ nguyên là **số** `BusinessErrorCodes`
vì `ProblemDetailsAssert` trong repo áp động này cho toàn hệ thống.

## Ma trận trạng thái DELETE hold

Đây là quyết định cần nói rõ vì tài liệu audit cũ ghi "Cancelled/Expired thì trả hiện trạng"
mà không nói có release hay không:

| Tình huống | HTTP | `status` | Release inventory |
|---|---|---|---|
| Không tồn tại / thuộc actor khác | 404 | — | không |
| `Converted`, hoặc đã có order `PendingPayment`/`Paid`/`LateSuccessRefundPending` | 409 `ORDER_ALREADY_CREATED` | — | không |
| Đã `Cancelled` (hủy lặp) | 200 | `Cancelled` | **không** — chống double-release |
| Quá deadline | 200 | `Expired` | **không** — `HoldExpiryWorker`/`GaHoldExpiryWorker` sở hữu release theo `HoldExpiresAt`/`ExpiresAt`; release thêm ở đây là bán quá số |
| `Active` còn hạn | 200 | `Cancelled` | có, đúng một lần |

Cả hai câu release (ghế và GA) đều mang điều kiện idempotent ở tầng SQL nên chạy lại cũng
không update được dòng nào lần hai.

## Ranh giới Payment và thứ tự khoá

- `CreateOrderHandler` **không** inject `IPaymentProvider`/`IPaymentSettlementService`; không
  route nào trong Booking gọi PayPal/VNPay. Order dừng ở `PendingPayment`.
- Tạo order **không** chuyển hold sang `Converted`: transition đó thuộc
  `PaymentSettlementService` (module Payment), vốn khoá `orders` → `holds`, gọi `MarkSold` và
  phát vé trong cùng transaction. Nếu Booking tự chuyển `Converted` sẽ đè lên nguồn sự thật đó.
- Thứ tự khoá của Booking: **hold → units/buckets theo `Id` tăng dần**, trùng với `CreateHold`
  và `PaymentSettlementService` nên không có vòng chờ.

## Đối chiếu tài liệu ↔ code thật

Đã sửa trong `docs/api/openapi.yaml` và `docs/module-booking/02-ky-thuat.md`:

| Nguồn | Sai lệch | Xử lý |
|---|---|---|
| `CreateHoldRequest.selection.mode` | Handler thật nhận `showId` + `seats` + `gaItems`; không có `selection`, không có `ticketTypeId` | openapi viết lại theo handler |
| `Hold.status` enum (`active/released/...`) | Không có `released`; enum thật là `Active/Converted/Expired/Cancelled` | openapi dùng đúng enum thật |
| `Order` (`orderCode`, `total`, `paymentFailed`) | Không có cột nào trong bảng `orders` | thay bằng `OrderView` |
| `DELETE /holds/{id}` → 204 | FE đọc body | đổi thành 200 + `CancelHoldResponse` |
| `pageNumber` (mục BOOKING-007) | Endpoint dùng `page` | ví dụ đã sửa, envelope chốt `{items,totalCount,page,pageSize}` |
| `Problem.code` khai báo `type: string` | `ApiProblem` phát **số** | đổi sang `type: integer` |
| Problem Details ví dụ dùng `traceId` | `ApiProblem` phát `correlationId` | đồng bộ `correlationId` |
| `type` ví dụ `https://httpstatuses.com/409` | Đúng, giữ nguyên | — |
| `/orders/{orderId}/payment-attempts` | Route này **không tồn tại**; Payment thật là `POST /api/payments/attempts` | xoá khỏi openapi, ghi chú hướng sang module Payment |
| Booking `OrderView` bằng `PagedResult<T>`? | `PagedResult` tên field `pageNumber`, lệch FE | Booking dùng `OrderPageResponse` phẳng; ghi chú ở mục schema `PagedResult` |
| `hop-dong-chung.md:5` "Controller phần lớn dùng `ApiResponse<T>`" | Lớp minimal API (Payment/Inventory/Booking-internal) đã trả phẳng từ trước | Booking giữ phẳng cho nhất quán với lớp của nó; lý do + bằng chứng ở mục GET orders |
| `booking_idempotency_records` UNIQUE | Report cũ `2026-09-06-van-hanh-002-booking-migration.md:20` nói snapshot không có unique index | Đã kiểm `BookingDbContext.cs:110` **và** `20260823121358_InitialBookingSchema.Designer.cs:133` — unique `(Scope,ActorId,KeyHash)` có thật; report cũ đã lỗi thời |
| Audit "chưa có public adapter enum→BusinessErrorCodes" | Đã có `Api/BookingProblem.cs` | trạng thái BOOKING-003..007 → ĐÃ TRIỂN KHAI |

## Mã lỗi mới

Bổ sung vào `BusinessErrorCodes.cs` (dải booking 5000+) và `BusinessErrorMessages.resx`:

`5003 PriceChanged`, `5004 InventoryUnavailable`, `5005 IdempotencyKeyReused`,
`5006 ConcurrentModification`, `5007 DuplicateSeatInRequest`, `5008 OrderQuantityOutOfRange`,
`5009 TicketTypeNotActive`, `5010 OrderAlreadyCreated`, `5011 HoldNotActive`.

`ApiProblem` được mở rộng **một cách chắc chắn tương thích ngược**: thêm tham số tùy chọn
`IReadOnlyDictionary<string,object?>? extensions` vào `Result` (giá trị mặc định null nên mọi
call site cũ giữ nguyên byte-identical) cùng `Problem(...)` trả `IResult`. Các khoá reserved
(`type/title/status/code/message/correlationId`) không bao giờ bị ghi đè.

## Test đã chạy

Tất cả chạy trên PostgreSQL thật (`TICKETING_TEST_DB`, `localhost:5433`), không mock handler.

**Integration mới — `BookingPublicApiTests` (50 case, xanh hết):**
`production/tests/Ticketing.InventoryBooking.Tests/BookingPublicApiTests.cs` trên
`BookingPublicApiFixture` (TestServer + DB `ticketing_booking_api_test` migrate thật, reset
trước mỗi test).

- POST hold: tạo mới 201 + `Location`; replay cùng key/request trả 200 cùng `holdId` **và cùng
  `expiresAt`**; cùng lựa chọn nhưng đảo thứ tự ghế vẫn replay; cùng key khác request → 409
  `IDEMPOTENCY_KEY_REUSED` và ghế thứ hai vẫn `Available`; hai request đồng thời cùng key →
  đúng **một** hold trong DB; inventory unavailable → 409 `INVENTORY_UNAVAILABLE`, all-or-nothing,
  không giữ sót; thiếu `Idempotency-Key` → 400; giỏ rỗng → 400; không session → 401.
- Actor: body gửi kèm `actorId`/`userId`/`buyer` không đổi được actor, hold lưu đúng actor
  session, response không chứa actor của người khác.
- GET hold: owner 200 đủ `id/showId/status/effectiveStatus/expiresAt/serverTime/items`; hold quá
  deadline → `status=Active` nhưng `effectiveStatus=Expired`; GET không đổi `ExpiresAt`; actor
  khác và hold không tồn tại trả 404 **giống hệt nhau** ở `message`/`detail`/`errorCode`.
- DELETE hold: release đúng một lần; hủy lặp 3 lần vẫn 200 `Cancelled` và chỉ 1 bucket-hold row
  được release; quá deadline → 200 `Expired` **không** release (tồn kho vẫn `Held`); actor khác
  → 404 và hold vẫn `Active`; đã có order → 409 `ORDER_ALREADY_CREATED`.
- POST order: 201 với giá server tính (`unitPriceMinor` từng hạng đúng); 6 ca validation buyer/terms
  → 400 và **không** ghi order; đổi giá giữa chừng → 409 `PRICE_CHANGED` kèm `amountMinor` mới và
  không ghi order; hold hết hạn → 409 `HOLD_EXPIRED`; hold của người khác → 404 không ghi order;
  replay → 200 cùng `orderId`, đúng 1 order; cùng key khác request → 409; hai request đồng thời
  cùng hold → đúng 1 order; order dừng ở `PendingPayment` với `PaidAt = null`.
- GET orders: `totalCount` chỉ đếm trong scope actor (actor B không thấy order của actor A và
  ngược lại); clamp biên `page`/`pageSize`; sort mới nhất trước, ổn định; page ngoài cuối trả
  envelope rỗng ổn định.
- GET order detail: owner đọc được; order của người khác và order không tồn tại trả 404 **giống
  hệt nhau** và không rò `orderId` của người khác.
- Rò dữ liệu: hold và order response không chứa `actorId`/`userId`/`idempotencyKey`/`fullName`/
  `email`/`phone`/`buyer`/`card`/`gateway`/`token`/`signature`/`secret`/`providerReference`/`termsVersion`.
- Thứ tự idempotency và offset phân trang: xem mục "Sửa lỗi phát hiện được ngoài phạm vi mount".- Hết hạn idempotency: bản ghi quá 24h bị bỏ qua và **xoá** (key tái sử dụng được, tạo hold/order
  mới thay vì replay/conflict); bản ghi còn 23h vẫn replay như cũ. Hai test này được kiểm chứng là
  **fail trước fix** rồi mới xanh sau fix.

**Toàn bộ backend (xanh hết):**

| Project | Kết quả |
|---|---|
| Ticketing.Api.Tests | 395 pass |
| Ticketing.Catalog.Tests | 116 pass |
| Ticketing.InventoryBooking.Tests | 155 pass (gồm 50 case mới) |
| Ticketing.Media.Tests | 107 pass |
| Ticketing.MapDefinition.Tests | 65 pass |
| **Tổng** | **838 pass, 0 fail** |

`git diff --check` — pass.

## Migration và cấu hình

- **Không cần migration mới.** Bảng `holds`, `hold_items`, `orders`, `order_items`,
  `booking_idempotency_records` và index UNIQUE `(Scope, ActorId, KeyHash)` đã có từ
  `20260823121358_InitialBookingSchema`.
- **Không cần biến môi trường mới.** Dùng `TICKETING_TEST_DB` cho test DB; các binding cấu hình
  của Booking/Inventory đã có sẵn.
- Điểm vào DI mới đăng ký trong `BookingModuleExtensions`: `BookingIdempotencyStore`,
  `CancelHoldHandler`, `CreateOrderHandler`, `BookingQueries`. `CreateHoldHandler` đổi
  constructor (thêm `BookingIdempotencyStore`) — cập nhật 3 chỗ dựng trong
  `CreateHoldHandlerTests.cs`; production không có chỗ dựng thủ công nào khác.

## Sửa lỗi phát hiện được ngoài phạm vi mount

Ba lỗi tìm thấy khi đối chiếu và kiểm thử; cả ba đều có test chứng minh **fail trước fix**.

**1. Replay trả sai `ExpiresAt`.** `CreateHoldHandler` lấy `ExpiresAt` từ bản ghi idempotency
(mốc retention 24h) thay vì deadline thật của hold (~15 phút) — client đếm ngược sẽ thấy thời
hạn giả. Đã sửa: replay đọc lại `holds.ExpiresAt` trong transaction đang mở, trước khi rollback.
(`CreateHold_Replica_200_SameHoldAndSameExpiresAt`)

**2. Idempotency chạy SAU các điều kiện phụ thuộc thời gian (P1).** Thứ tự cũ kiểm tra
"show còn bán / ticket type còn active / cửa sổ bán" **trước** khi tra bản ghi idempotency.
Kịch bản hỏng: attempt đầu đã tạo hold và giữ inventory thật, client mất response; show bị huỷ
hoặc hết cửa sổ bán; retry cùng key trả 409 `TICKET_TYPE_NOT_ACTIVE` — client **không bao giờ
biết ghế đã bị giữ**, dễ sinh thêm hold thứ hai hoặc báo lỗi trong khi tồn kho bị khoá âm thầm.
Đã sửa: `AcquireAsync` chạy ngay sau khi mở transaction, trước **mọi** điều kiện theo thời gian;
fingerprint chỉ phụ thuộc request nên tính sẵn trước. Các nhánh fail phía sau đều rollback để
bản ghi `Processing` không commit. (`CreateHold_RetryAfterSalesStateChanged_StillReplays` — đã
xác nhận FAIL trên code cũ; `CreateHold_SalesStateClosed_NewKeyStillRejected` bảo vệ việc key
**mới** vẫn bị chặn khi ngừng bán, để fix không biến kiểm tra trạng thái bán thành vô hiệu.)

**3. Tràn `int` khi tính offset phân trang (P2).** `(page-1) * pageSize` với `page = int.MaxValue`
và `pageSize = 100` tràn `int`, tạo offset âm và PostgreSQL trả 500. Đã sửa: tính offset bằng
`long`, clamp khi ép về `int`, và bỏ qua query khi `offset >= totalCount` (vừa an toàn vừa nhẹ).
(`ListOrders_HugePage_DoesNotOverflow_500` — đã xác nhận FAIL khi bỏ cả hai lớp bảo vệ.)

Bốn lỗi thứ tư nữa đã xử lý ở các commit trước: key idempotency quá retention 24h không được
xoá nên chiếm unique index vĩnh viễn (`d80aa5b`).

## Giới hạn và gate chưa đạt

- **Chưa chạy E2E.** Không có bằng chứng luồng đầy đủ từ UI. `production/tests/README.md`
  vẫn ghi "Add integration tests with PostgreSQL containers" là việc chưa làm.
- **Chưa có bằng chứng thanh toán sandbox.** Không route nào của Booking chạm PayPal/VNPay và
  task này không sửa Payment, nên **không** có kết luận nào về payment flow.
- **Chưa smoke qua reverse proxy/nginx**, chưa canary. `03-trien-khai.md` vẫn ghi gate go-live
  chưa đạt.
- **Migration chưa áp dụng có kiểm soát trên môi trường đích**; mới chỉ chạy qua
  `EnsureCreated` trên DB test.
- **Buyer chưa được lưu.** Bảng `orders` không có cột buyer; `buyer`/`termsAccepted`/
  `termsVersion` chỉ được validate rồi bỏ. Khách mua vé giờ không có dữ liệu liên hệ trên hệ
  thống — đây là **gate nghiệp vụ chưa đóng**, cần migration mới và một task riêng. Đã ghi rõ
  trong `02-ky-thuat.md` để không ai hiểu nhầm là đã lưu.
- **`OrderView` không có `showId`.** Khớp với FE hiện tại nhưng nếu UI sau này cần hiển thị
  suất diễn thì phải mở lại contract.
- **Chưa rate limit** trên các route public mới (openapi cũ có `429` cho createHold — đã bỏ vì
  code không implement).
- **Lỗi có sẵn ở module khác, ảnh hưởng luồng GA (ngoài phạm vi task, không sửa):**
  `docs/module-inventory/02-ky-thuat.md:321` ghi `MarkSoldAsync` chỉ đánh
  `inventory_bucket_holds.Released = TRUE` mà **không** chuyển `HeldQuantity → SoldQuantity`, và
  confirm GA vẫn trả thành công. Nghĩa là order GA tạo qua endpoint này sẽ không đóng bộ đếm GA.
  Cần một task riêng cho Inventory; task này không đụng vào luồng Payment/Inventory.
- **Còn chỗ trùng lặp nhỏ:** `CreateHoldHandler` và `CreateOrderHandler` đều tự viết vòng
  idempotency quanh store dùng chung. Chấp nhận được ở phạm vi hiện tại, nhưng nếu thêm endpoint
  ghi thứ ba thì nên bọc thành filter/middleware.
