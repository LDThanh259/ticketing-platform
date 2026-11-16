# Booking — kỹ thuật

> Đây là đặc tả kỹ thuật và kết quả audit tĩnh cho mã nguồn `production/`. Chữ ký có nhãn “đề xuất” chưa tồn tại. Các ví dụ là contract mục tiêu, không phải log runtime đã thu thập.

## Kiến trúc module

Mục tiêu kỹ thuật: Giữ chỗ 15 phút, chuyển hold thành đơn với giá máy chủ và quyền sở hữu. Dependency chung: Inventory, ICatalogTicketTypeReader, Identity, CrossModuleUnitOfWork; Payment/Ticketing sẽ sử dụng order.

~~~mermaid
flowchart LR
  Caller["Actor / module gọi"] --> Entry["API, UI hoặc worker Booking"]
  Entry --> UseCase["Use case theo từng feature ID"]
  UseCase --> State["Persistence / external adapter"]
  UseCase --> Dependency["Module và hạ tầng phụ thuộc"]
~~~

### Thành phần và luồng dữ liệu

| Thành phần production | Vai trò |
|---|---|
| [CreateHoldHandler.cs](../../production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateHoldHandler.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [BookingModuleExtensions.cs](../../production/backend/src/Modules/Ticketing.Booking/BookingModuleExtensions.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [Order.cs](../../production/backend/src/Modules/Ticketing.Booking/Domain/Order.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [BookingInternalEndpoints.cs](../../production/backend/src/Modules/Ticketing.Booking/Api/BookingInternalEndpoints.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [BookingPublicEndpoints.cs](../../production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs) | Mount 6 route public `/api/booking/*` (BOOKING-003..007). |
| [BookingContracts.cs](../../production/backend/src/Modules/Ticketing.Booking/Api/BookingContracts.cs) | DTO request/response public; nơi chốt ranh giới PII. |
| [BookingProblem.cs](../../production/backend/src/Modules/Ticketing.Booking/Api/BookingProblem.cs) | Adapter `BookingErrorCode` → HTTP + `BusinessErrorCodes` + `errorCode` string. |
| [BookingIdempotencyStore.cs](../../production/backend/src/Modules/Ticketing.Booking/Application/Commands/BookingIdempotencyStore.cs) | Idempotency dùng chung cho tất cả public write (ADR-008). |
| [CancelHoldHandler.cs](../../production/backend/src/Modules/Ticketing.Booking/Application/Commands/CancelHoldHandler.cs) | Hủy hold idempotent, release inventory đúng một lần. |
| [CreateOrderHandler.cs](../../production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateOrderHandler.cs) | Checkout hold → order, giá máy chủ. |
| [BookingQueries.cs](../../production/backend/src/Modules/Ticketing.Booking/Application/Queries/BookingQueries.cs) | Read-side: đọc hold, list order, chi tiết order. |

Luồng chuẩn đi từ actor/caller qua endpoint, component hoặc worker; application/service áp quy tắc và scope; persistence/external adapter thực hiện tác dụng phụ; response hoặc event được trả/phát sau ranh giới transaction. Những feature “chưa triển khai” chỉ sử dụng sơ đồ này làm pattern đích.

### Schema dữ liệu dùng chung

| Bảng hiện hữu | Entity | PK | Index/check/FK |
|---|---|---|---|
| [holds](../00-tong-quan/schema-du-lieu-production.md#table-holds) | Hold | Id | ExpiresAt PARTIAL |
| [hold_items](../00-tong-quan/schema-du-lieu-production.md#table-hold_items) | HoldItem | Id | HoldId, BucketId UNIQUE PARTIAL; chk_hold_item_target; HoldId → Hold ON DELETE CASCADE |
| [booking_idempotency_records](../00-tong-quan/schema-du-lieu-production.md#table-booking_idempotency_records) | IdempotencyRecord | Id | Scope, ActorId, KeyHash UNIQUE |
| [orders](../00-tong-quan/schema-du-lieu-production.md#table-orders) | Order | Id | HoldId UNIQUE; HoldId → Hold ON DELETE RESTRICT |
| [order_items](../00-tong-quan/schema-du-lieu-production.md#table-order_items) | OrderItem | Id | OrderId; OrderId → Order ON DELETE CASCADE |

Chi tiết từng cột, kiểu, bắt buộc/default và nguồn snapshot nằm tại [schema dữ liệu production](../00-tong-quan/schema-du-lieu-production.md). Quan hệ sang module khác thường là UUID mềm và phải được kiểm tra ở application layer.

### Dependency và cấu hình

- Thư viện/service/module: Inventory, ICatalogTicketTypeReader, Identity, CrossModuleUnitOfWork; Payment/Ticketing sẽ sử dụng order.
- Biến môi trường/cấu hình: ConnectionStrings__Default, Inventory__HoldTtlMinutes.
- Secret phải đến từ secret manager hoặc environment tại runtime, không ghi trong repo/log.


## Quy ước

Envelope, Problem Details, tiền tệ, thời gian, transaction và mã lỗi chung: [Hợp đồng chung](../00-tong-quan/hop-dong-chung.md). Nghiệp vụ: [01-nghiep-vu.md](01-nghiep-vu.md). Triển khai: [03-trien-khai.md](03-trien-khai.md).

<a id="BOOKING-PUBLIC-API"></a>
## Public Booking API — contract đã mount (BOOKING-003..007)

> **Đây là nguồn chuẩn cho mọi client.** Các mục BOOKING-001..008 bên dưới là audit tĩnh
> sinh tự động từ một snapshot cũ; chỗ nào mâu thuẫn với mục này thì mục này thắng.
> OpenAPI tương ứng: [docs/api/openapi.yaml](../api/openapi.yaml) (path `/booking/*`,
> `servers: /` — phần còn lại của file vẫn là baseline `/api/v1` của MVP, chưa đồng bộ).

Mount tại `Program.cs` → `app.MapBookingPublicEndpoints()`; nhóm `/api/booking` bọc
`.RequireAuthorization()`. Không route nào nằm trong allow-list admin-only và
`POST /internal/holds/{holdId}/confirm` **không** thay đổi.

Guest checkout đang tắt trong MVP. `RequireAuthorization()` trên toàn bộ group là
chủ đích cho đến khi owner chốt default guest và phương thức xác minh; chưa có
feature toggle để bật guest.

### Bảng route

| Method | Path | 200/201 | Lỗi nghiệp vụ |
|---|---|---|---|
| POST | `/api/booking/holds` | 201 `CreateHoldResponse` (tạo mới) / 200 (idempotent replay) | 400, 401, 409 |
| GET | `/api/booking/holds/{id}` | 200 `HoldResponse` | 401, 404 |
| DELETE | `/api/booking/holds/{id}` | 200 `CancelHoldResponse` (idempotent) | 401, 404, 409 |
| POST | `/api/booking/orders` | 201 `OrderView` (tạo mới) / 200 (idempotent replay) | 400, 401, 404, 409 |
| GET | `/api/booking/orders?page=&pageSize=` | 200 `OrderPageResponse` | 401 |
| GET | `/api/booking/orders/{id}` | 200 `OrderView` | 401, 404 |

`{id}` là route constraint `:guid` — UUID sai định dạng không tới handler (404 từ router).

### Actor và owner scope

- Actor **luôn** lấy từ `ICurrentUserContext` (session `ticketing_session` → claims `sub`).
  Request DTO không khai báo field actor/user; client gửi thêm `actorId`/`userId`/`buyer`
  vào body sẽ bị `System.Text.Json` bỏ qua (test `CreateHold_ActorComesFromSession_BodyCannotOverrideIt`).
- Owner scope nằm **trong điều kiện SQL** (`WHERE Id = @id AND ActorId = @actor`), không
  lọc sau khi đã đọc. `SELECT ... FOR UPDATE` của `CreateOrderHandler`/`CancelHoldHandler`
  cũng mang điều kiện `ActorId` — không khóa được row của người khác.
- "Không tồn tại" và "thuộc actor khác" trả **cùng một 404** với cùng `message`/`detail`/
  `errorCode` (`NOT_FOUND`); test so sánh từng field để chống rò sự tồn tại.

### Idempotency

- Header bắt buộc `Idempotency-Key` (1..255 ký tự) cho `POST /holds` và `POST /orders`;
  thiếu/sai độ dài → 400 `VALIDATION_ERROR`.
- Key lưu dạng SHA-256; scope = `operation + actorId + keyHash` — key của actor này không
  bao giờ đụng actor khác. Unique index `(Scope, ActorId, KeyHash)`.
- **Fingerprint do server canonicalize** ([BookingIdempotencyStore](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/BookingIdempotencyStore.cs)):
  scope + `showId` + ghế distinct đã sort + GA đã gộp/sort. Cùng lựa chọn gửi lại với thứ
  thứ tự khác vẫn replay đúng hold cũ.
- Serialise bằng `pg_try_advisory_xact_lock` **không blocking**: request thứ hai nhận
  `CONCURRENT_MODIFICATION` ngay, bản ghi `Processing` nằm cùng transaction nên không bao
  giờ commit ở trạng thái đó. Khi request đầu đã commit, retry thấy `Completed` → replay.
- **Thứ tự kiểm tra trong `CreateHoldHandler`**: idempotency acquire chạy **trước** mọi điều kiện
  phụ thuộc thời gian (show còn bán, `IsActive`, cửa sổ `SalesStartAt`/`SalesEndAt`,
  `MinPerOrder`/`MaxPerOrder`). Nếu attempt đầu đã tạo hold nhưng client mất response, retry
  cùng key **phải** replay được hold đó. Nếu kiểm tra trạng thái bán trước, thì khi show bị huỷ
  hoặc hết cửa sổ bán giữa hai lần gọi, retry trả 409 và client không bao giờ biết inventory
  đã bị giữ. Các nhánh fail sau acquire đều rollback nên bản ghi `Processing` không bị commit.
  Chỉ validate thuần tuý từ request (ghế trùng, gộp GA) và fingerprint được tính trước.
- Retention 24h. Bản ghi có `ExpiresAt <= now()` bị **xoá trong chính transaction đang xử lý**
  trước khi quyết định replay/conflict, nên key được giải phóng khỏi unique
  `(Scope, ActorId, KeyHash)` và client tái dùng được key của chính mình. Nếu không xoá, key bị
  chiếm vĩnh viễn và một key đã quá hạn vẫn replay hoặc trả `IDEMPOTENCY_KEY_REUSED` mãi mãi.
  So sánh dùng `dbNow` của DB, không dùng đồng hồ ứng dụng.
- Replay trả **cùng hold/order identity và cùng `expiresAt`** — `expiresAt`
  đọc lại từ bảng `holds`, không dùng `ExpiresAt` của bản ghi idempotency (đó là mốc hết hạn
  retention, dùng nhầm sẽ trả +24h thay vì +15 phút).

| `errorCode` | HTTP | `code` | Nghĩa | Client nên làm gì |
|---|---:|---:|---|---|
| `INVENTORY_UNAVAILABLE` | 409 | 5004 | Kết quả **chắc chắn**: không hold nào được tạo, không giữ sót ghế | Sửa lựa chọn / dùng key mới |
| `HOLD_EXPIRED` | 409 | 5002 | Hold đã quá deadline | Tạo hold mới |
| `PRICE_CHANGED` | 409 | 5003 | Tổng server khác `acceptedTotal`; Problem Details có `amountMinor`+`currency` mới | Hiển thị lại tổng, khách xác nhận, gọi lại |
| `ORDER_ALREADY_CREATED` | 409 | 5010 | Hold đã có order, hoặc hold `Converted` | Mở order đã có |
| `HOLD_NOT_ACTIVE` | 409 | 5011 | Hold `Cancelled`/`Expired` | Tạo hold mới |
| `IDEMPOTENCY_KEY_REUSED` | 409 | 5005 | Cùng key, payload khác | Dùng key mới cho payload mới |
| `CONCURRENT_MODIFICATION` | 409 | 5006 | Attempt trước cùng key **còn đang chạy** → kết quả chưa rõ | Retry lại **cùng key** (kèm `Retry-After`) |
| `TICKET_TYPE_NOT_ACTIVE` | 409 | 5009 | Ticket type không còn bán / không định giá được | Báo khách chọn vé khác |
| `FEE_EXCEEDS_TICKET_SUBTOTAL` | 409 | 5014 | Phí organizer và VAT vượt subtotal; order không được tạo vì payout chưa hỗ trợ thu hoặc bù trừ khoản nợ | Báo organizer điều chỉnh chính sách phí |
| `DUPLICATE_SEAT_IN_REQUEST` | 400 | 5007 | Ghế lặp trong một request | Sửa payload |
| `ORDER_QUANTITY_OUT_OF_RANGE` | 400 | 5008 | Ngoài `MinPerOrder`/`MaxPerOrder` | Sửa số lượng |
| `VALIDATION_ERROR` | 400 | 1001 | Body/header sai hình dạng | Sửa payload |
| `AUTH_REQUIRED` | 401 | 1002 | Không có session | Đăng nhập |
| `NOT_FOUND` | 404 | 1004 | Không tồn tại **hoặc** thuộc actor khác | Không phân biệt được |

> Phân biệt quan trọng: `INVENTORY_UNAVAILABLE` là thất bại **chắc chắn**; `CONCURRENT_MODIFICATION`
> là kết quả **chưa rõ** và phải retry cùng key. Cùng HTTP 409 nhưng ngữ nghĩa khác hẳn.

### DTO

**Request tạo hold** — `{ showId, seats:[{inventoryUnitId}], gaItems:[{bucketId,quantity}] }`.
`seats`+`gaItems` phải có ít nhất 1 phần tử; `quantity > 0`; id phải là UUID khác `Guid.Empty`;
ghế lặp → 400 `DUPLICATE_SEAT_IN_REQUEST` (GA trùng bucket được **gộp cộng**).

**`CreateHoldResponse`** — `{ holdId, expiresAt, serverTime }`, cả 3 luôn có, ISO-8601 UTC.
`serverTime` là `NOW()` của DB tại lần xử lý (kể cả lúc replay) — FE đếm ngược bằng
`expiresAt - serverTime`, không dùng đồng hồ máy.

**`HoldResponse`** (GET) — `{ id, showId, status, effectiveStatus, expiresAt, serverTime, items:[{inventoryUnitId?, bucketId?, quantity}] }`.
`status` là trạng thái lưu trong DB; `effectiveStatus` = `Expired` nếu `status=Active` mà
`expiresAt <= now()`, ngược lại bằng `status`. Cả hai đọc cùng một `SELECT NOW()` nên
không thể lệch nhau. **GET không gia hạn hold.**

**`CancelHoldResponse`** (DELETE) — `{ holdId, status }`. Ma trận trạng thái đã chốt:

| Tình huống | HTTP | `status` | Có release inventory? |
|---|---|---|---|
| Không tồn tại / thuộc actor khác | 404 | — | không |
| `Converted`, hoặc đã có order `PendingPayment`/`Paid`/`LateSuccessRefundPending` | 409 `ORDER_ALREADY_CREATED` | — | không |
| Đã `Cancelled` (hủy lặp) | 200 | `Cancelled` | **không** — đây là chống double-release |
| Quá deadline | 200 | `Expired` | **không** — `HoldExpiryWorker`/`GaHoldExpiryWorker` sở hữu release theo `HoldExpiresAt`/`ExpiresAt`; release thêm ở đây là bán quá số |
| `Active` còn hạn | 200 | `Cancelled` | có, đúng một lần |

Release chạy trong **cùng** transaction của Booking: `UPDATE inventory_units ... WHERE
ActiveHoldId=@holdId AND Status='Held'` và CTE đánh dấu `inventory_bucket_holds.Released`
rồi decrement `HeldQuantity` gộp theo bucket. Cả hai có điều kiện idempotent nên chạy
lại ở tầng DB không update được dòng nào.

**Request tạo order** — `{ holdId, buyer:{fullName,email,phone}, termsAccepted, termsVersion, acceptedTotal }`.
Validate phía server: `termsAccepted == true`; `fullName` 1..200 sau trim; `email` 3..254 và
đúng hình dạng; `phone` 8..20; `termsVersion` 1..64; `acceptedTotal >= 0`. Sai bất kỳ cái nào
→ 400 `VALIDATION_ERROR`, không ghi order.

**`OrderView`** — dùng chung cho POST `/orders`, GET `/orders/{id}` và phần tử của
GET `/orders` (một shape duy nhất, không suy biến thể):

| Trường | Kiểu | Ghi chú |
|---|---|---|
| `orderId` | uuid | khóa chính |
| `holdId` | uuid | hold nguồn (UNIQUE) |
| `status` | enum | `PendingPayment` \| `Paid` \| `Expired` \| `Cancelled` \| `LateSuccessRefundPending` |
| `amountMinor` | int64 | tổng server tính, VND đồng, không phân lẻ |
| `currency` | string | `VND` |
| `expiresAt` | date-time | kế thừa deadline của hold — checkout **không** gia hạn TTL |
| `createdAt` | date-time | dùng cho sort và hiển thị |
| `items[]` | `{ ticketTypeId, quantity, unitPriceMinor }[]` | snapshot giá lúc checkout, gom theo `ticketTypeId`, sắp ổn định |

Field **không** được trả: buyer PII (`fullName`/`email`/`phone`/`buyer`/`termsVersion`),
`actorId`, `idempotencyKey`, payment instrument, gateway reference/secret/token/signature,
mọi dữ liệu nội bộ ngoài contract. Bảng `orders` lưu buyer snapshot và consent để đối soát
nội bộ; `order_items` không lưu buyer PII. Chính sách lưu giữ/xóa dữ liệu vẫn là gate riêng.

**`OrderPageResponse`** — `{ items, totalCount, page, pageSize }` phẳng, **không** bọc
`ApiResponse<T>`, **không** dùng `PagedResult<T>` của `Ticketing.Core` (đó là `pageNumber`).
Owner scope lọc trước, đếm sau; `page` `<1` → 1; `pageSize` `<=0` → 20, còn lại clamp `1..100`.
Sort `CreatedAt DESC, Id DESC` (Id là PK nên tie-break luôn ổn định).
Offset tính bằng `long` và **bỏ qua query** khi `offset >= totalCount`: `(page-1) * pageSize`
với `page = int.MaxValue`, `pageSize = 100` tràn `int`, cho offset âm và PostgreSQL trả 500.
`page` vượt khỏi `int` bị model binding chặn 400 trước khi vào handler.

> **Vì sao không bọc `ApiResponse<T>`** — đây là chỗ duy nhất Booking cố ý lệch khỏi
> [hop-dong-chung.md](../00-tong-quan/hop-dong-chung.md), nên ghi lại lý do và bằng chứng:
>
> 1. `hop-dong-chung.md` nói *"Controller **phần lớn** dùng `ApiResponse<T>`"* — đúng là các
>    module Controller (Catalog, Media, Identity, Notification, MapDefinition). Nhưng các module
>    minimal API mới hơn **không** dùng nó: `PaymentEndpoints.cs:82` trả
>    `Results.Ok(new { items, total, page, pageSize })` phẳng, `InventoryEndpoints.cs` và
>    `BookingInternalEndpoints.cs` (chính module này) cũng vậy. Booking đi cùng lớp minimal API
>    đó nên theo cùng cách.
> 2. `hop-dong-chung.md:13` cho phép lệch envelope nếu **tài liệu từng endpoint ghi rõ** và có
>    kiểm thử — mục này là nơi ghi rõ, và 50 integration test khoá hình dạng response.
> 3. Frontend chịu được cả hai: `apiClient.v2.ts:109` chỉ unwrap `data` **khi** response có key
>    `data`, nên body phẳng đi thẳng qua; `production/frontend/src/shared/bookingApi.ts` đọc
>    `{items,totalCount,page,pageSize}` ở top-level.
>
> Nếu sau này muốn thống nhất toàn hệ thống về `ApiResponse<T>` thì phải là một đợt riêng,
> sửa đồng thời cả Controller lẫn minimal API và có contract test — không gộp vô task này.

### Tiền

`amountMinor` là **số nguyên đồng VND** (`int64`), không có phần lẻ. `TicketType.Price` ở
Catalog là `numeric(18,2)`, nên `unitPriceMinor = round(price)` theo `MidpointRounding.AwayFromZero`
— đây là **quyết định chuyển đổi tường minh** mà [hop-dong-chung.md](../00-tong-quan/hop-dong-chung.md)
yêu cầu phải nêu rõ (thay vì reject phần lẻ). Phép nhân/cộng dùng `checked` để chặn tràn số.
`acceptedTotal` của client **không phải** giá cuối — nó chỉ dùng để phát hiện giá đổi.

### Ranh giới Payment

`CreateOrderHandler` **không** inject và **không** gọi `IPaymentProvider`/`IPaymentSettlementService`.
Nó recheck show và loại vé sau khi khóa hold, tạo order ở `PendingPayment`, và **không** chuyển
hold sang `Converted`: transition đó thuộc `PaymentSettlementService` (module Payment), vốn khóa
`payment_attempts → orders → holds → inventory units/buckets` rồi gọi `MarkSold` và phát vé trong
cùng transaction. `CreateOrderHandler` khóa hold trước khi INSERT order (chưa có row order để
khóa); unique `orders.HoldId` chặn order thứ hai cho cùng hold.

### Thứ tự khoá

Thứ tự phụ thuộc luồng:

- `PaymentSettlementService`: `payment_attempts → orders → holds → inventory_units/inventory_buckets`.
- `CancelHoldHandler`: `orders` (nếu đã có) → `holds` → inventory rows theo `Id` tăng dần.
- `CreateOrderHandler`: `holds` → INSERT `orders`; không khóa một order row đã tồn tại.
- `OrderExpiryWorker`: khóa từng batch order quá hạn bằng `FOR UPDATE SKIP LOCKED`, chỉ đổi
  `PendingPayment → Expired`, không khóa hold hay inventory. Settlement coi order đã `Expired`
  như order quá hạn và đưa thanh toán đến muộn vào nhánh refund, không phát vé.

Mọi luồng sửa cả order và hold phải lấy order trước hold. Luồng tạo order là ngoại lệ an toàn vì
chỉ khóa hold khi chưa tồn tại order; luồng hết hạn chỉ khóa order, không chờ hold.

### Buyer snapshot và bằng chứng chấp thuận điều khoản

`POST /orders` validate `buyer` + `termsAccepted` + `termsVersion` rồi **ghi xuống `orders`**
trong CÙNG transaction tạo order và order items. Mốc `termsAcceptedAt` lấy từ `dbNow` (`NOW()`
của DB) chứ không từ `DateTime.UtcNow` của tiến trình — không tin clock client và không lệch với
`CreatedAt`. `termsAccepted` chỉ ghi `true`; handler chặn trước khi tạo order nếu không phải
`true`, nên cột không bao giờ nhận `false`.

`CHECK chk_order_buyer_consent` chỉ cho hai trạng thái: cả 6 cột NULL (dòng lịch sử, tức
"chưa ghi nhận") hoặc đủ cả buyer + consent với `TermsAccepted IS TRUE`. Cấm nửa vời và cấm
`FALSE`. Vế consent phải viết `IS TRUE` chứ không phải `= TRUE`: PostgreSQL coi CHECK là thỏa
khi kết quả **không phải FALSE**, mà NULL thì không phải FALSE — nên với `= TRUE`, một dòng đủ
buyer + version + timestamp nhưng consent NULL sẽ cho biểu thức NULL và **lọt qua**, tức
consent chưa xác nhận vẫn ghi được nếu có đường ghi khác ngoài handler. Cột nullable là
**quyết định có chủ đích**: order đã tồn tại không có buyer/consent, và `NULL` nghĩa là "hệ
thống chưa ghi nhận" chứ không phải "khách từ chối". Đặt `NOT NULL` + default (`''`/`false`) sẽ
bịa dữ liệu cho dữ liệu lịch sử và làm sai nghĩa khi đọc lại.

Replay cùng `Idempotency-Key` trả về đúng order cũ và **không ghi đè** snapshot bằng dữ liệu
retry; retry khác payload dưới cùng key bị chặn 409 `IDEMPOTENCY_KEY_REUSED` bởi fingerprint
đã gồm cả buyer lẫn `termsVersion`.

**Không được trả lại PII/consent.** Cả 6 trường vắng mặt trong `OrderView`, mọi response GET
order/list, hold response, error detail và log. Task này cố ý **không** mở endpoint đọc PII.
Xem `docs/api/openapi.yaml` (`CreateOrderRequest` input-only, `OrderView` phải vắng các
trường này) và test `BookingBuyerConsentTests.AssertNoBuyerPii`.

**Lưu giữ/xoá PII — chưa đóng.** Repo chưa định nghĩa chính sách thời hạn lưu PII, quyền
truy cập nội bộ, hay nghĩa vụ xoá theo quy định pháp luật (NĐ/PDPD) cho dữ liệu mua hàng.
Vì vậy ở đây **không** tuyên bố đã tuân thủ: mới chỉ ghi lại dữ liệu và bằng chứng chấp thuận
đúng chỗ, còn thời hạn lưu, quyền đọc và nghĩa vụ xoá là gate còn mở (xem report).

### Rate limit public Booking API

Cả 6 route gắn policy. Route ghi (POST `/holds`, POST `/orders`, DELETE `/holds/{id}`) dùng
ngân sách **write**; route đọc (GET) dùng **read**. Ngưỡng đọc từ cấu hình
`Booking:RateLimit`, không hard-code trong endpoint:

| Khóa | Mặc định | Ý nghĩa |
|---|---|---|
| `WritePermitPerActor` | 20/phút | người mua thật không tạo hơn vài hold/order mỗi phút |
| `WritePermitPerIp` | 120/phút | một IP có thể phục vụ nhiều tài khoản (quán vé, POS, NAT) |
| `ReadPermitPerActor` | 120/phút | lưới danh sách sự kiện gọi nhiều GET liên tiếp |
| `ReadPermitPerIp` | 600/phút | rộng hơn vì nhiều người dùng chung IP |
| `Window` | 1 phút | |

Mỗi request bị **trấn hai ngân sách** — một theo actor, một theo IP — và phải vượt cả hai.
Nhờ vậy tài khoản đổi IP không lách được ngưỡng actor, và một IP gánh nhiều tài khoản vẫn bị
chặn ở ngưỡng IP. `QueueLimit = 0`: vượt ngưỡng là 429 ngay, không xếp hàng. Rejection ghi
đè `OnRejected` để 429 có đúng Problem Details của repo (`code` 1429) kèm `Retry-After`
lấy từ lease thật, và **body giống hệt nhau** dù vượt ngưỡng actor hay IP — nên 429 không
tiết lộ việc tài nguyên có tồn tại hay không (limiter chạy trước handler).

Actor lấy qua `ICurrentUserContext` (claims/session) — không đọc từ body hay header tùy ý, nên
client không tự chọn được partition key để né quota.

**Khoá bộ đếm phải có cả policy.** Bộ đếm được tạo ở lần truy cập *đầu tiên*, nên khoá chỉ
gồm `actor`/`ip` khiến **thứ tự request quyết định ngưỡng**: một GET đến trước tạo bộ đếm
mang ngưỡng đọc (120/phút), các POST sau đó âm thầm được 120 thay vì 20; chiều ngược lại thì
GET bị giới hạn 20. Khoá thật là `{policy}|a:{actor}` và `{policy}|i:{ip}` — đọc và ghi là hai
ngân sách tách bạch, có test theo cả hai thứ tự (`GetFirst_ThenPosts...`, `PostsFirst_ThenGets...`).

**Vòng đời partition.** `PartitionedRateLimiter` của ASP.NET Core giữ một `Dictionary` các
partition và chỉ dọn khi `RateLimiter.IdleDuration` hết hạn; trả `null` nghĩa là **không bao
giờ** được dọn. Vì khoá partition ghép `actor + ip` nên cardinality có thể rất cao (đổi IP liên
tục), nên `TwoBudgetLimiter` báo idle theo **số lease đang giữ**: còn lease thì `null`, hết
lease thì hết hạn sau một window không hoạt động. Không hỏi lại limiter con vì
`FixedWindowRateLimiter.IdleDuration` trả `null` sau khi từng cấp permit — không dùng làm tín
hiệu được. Bộ đếm thật nằm ở `BudgetRegistry` (`MemoryCache` có `SizeLimit` và sliding
expiration) nên dọn partition chỉ hủy object bọc, **không làm mất số đếm**.

**Bộ đếm phải được tạo nguyên tử.** `MemoryCache.GetOrCreate` **không** atomic: đo được 16
luồng gọi đồng thời cùng một key thì factory chạy **16 lần**, tức 16 `FixedWindowRateLimiter`
riêng cho cùng một actor/IP — mỗi cái một bộ đếm, nên burst đầu lọt gấp số luồng. Registry
dùng `ConcurrentDictionary.GetOrAdd` thay thế: factory vẫn có thể chạy nhiều lần nhưng mọi
luồng đều nhận **cùng một** instance, instance thua bị `Dispose` ngay.

**Không dispose khi loại entry.** Nếu kho tự quét và `Dispose` limiter, một entry vừa bị loại
vẫn có thể đang được một partition đã tạo từ trước dùng — request đó gặp
`ObjectDisposedException` và thành 500. Nhánh trần cứng nguy hiểm hơn: nó loại theo thứ tự
rảnh nhất **không kiểm tra lại** sau khi gỡ, nên loại được cả bộ đếm đang chạy.

Cách tránh ở đây là **không còn gì để dispose**: `FixedWindowRateLimiter` với
`AutoReplenishment = true` tạo timer nạp permit và timer giữ limiter sống mãi, nên mới sinh
ra nhu cầu dispose. Bộ đếm fixed-window tự viết (`FixedWindowBudget`) không có timer: sang
window mới thì tự đầy lại khi có request chạm tới. Không timer ⇒ không rò, và loại entry khỏi
kho chỉ là bỏ tham chiếu, luôn an toàn với request đang chạy.

**Bộ đếm được tra cứu ở mỗi lần acquire**, không giữ tham chiếu cố định từ lúc tạo partition.
Nếu partition giữ tham chiếu cũ, sau khi kho gỡ entry thì partition đó dùng một bộ đếm tách
rời với các partition mới của cùng actor/IP — ngân sách bị chia đôi.

**Chỉ loại bộ đếm đã hết hạn, kể cả khi chạm trần.** Loại một bộ đếm còn sống nghĩa là request
kế tiếp tạo bộ đếm mới với quota mới — tức **đúng lúc tải cao và kho đông nhất thì giới hạn
lại bị nới**. Đánh đổi đó tệ hơn nhiều so với việc kho phình thêm một chút, nên
`MaxTrackedBudgets` là trần **mềm**: nó chỉ quyết định quét bao lâu một lần (vượt trần thì quét
nhanh hơn), không quyết định loại entry nào. Ràng buộc bộ nhớ thực tế vẫn có: số entry tăng theo
tốc độ key mới × 2 window, mỗi entry chỉ vài chục byte.

**Tra cứu bằng vòng lặp, không dùng indexer.** Sau khi `TryAdd` thất bại vì một luồng khác vừa
thêm cùng key, key đó có thể biến mất trước khi ta đọc lại (sweep của luồng đó gỡ nó) —
`_entries[key]` sẽ ném `KeyNotFoundException` và biến một request thành 500. Lặp lại tra cứu
là cách đúng: trạng thái luôn được đọc lại từ dictionary.

**Chỉ một sweep chạy tại một thời điểm, và gỡ đúng entry đã kiểm tra.** Throttle kiểu
check-rồi-ghi mốc (`if (now < _nextSweepAt) return;` rồi mới `Exchange`) **không** phải mutex —
hai luồng đều có thể vượt qua rồi cùng quét. Với hai sweep song song, cả hai có thể đã thấy cùng
một entry hết hạn; sweep thứ hai gỡ nhầm entry **mới** vừa được tạo thay thế tại cùng key rồi
thêm lại entry cũ — lần thêm lại thất bại vì key đã có người mới. Kết quả là **hai ngân sách
cùng sống cho một key** và quota bị chia đôi.

Vì vậy sweep dùng cờ `Interlocked.CompareExchange` làm mutex, và gỡ bằng
`ICollection<KeyValuePair<…>>.Remove(pair)` — so khớp **cả key và value**, nên không bao giờ
gỡ nhầm entry khác. Thêm nữa, `Entry` có trạng thái *retired*: `TryTouch` trả false cho
entry đã bị đánh dấu hết hạn, nên `Get` bỏ qua nó thay vì giữ một bộ đếm đang bị gỡ; và bước
kiểm tra hết hạn nằm trong **cùng khoá** với `Touch` nên không thể gỡ một entry vừa được chạm.

**Không hoàn permit.** `FixedWindowRateLimiter` không trả lại permit khi lease bị dispose (đã
kiểm chứng: acquire hết quota rồi dispose, lần acquire sau vẫn bị từ chối). Một request bị IP
từ chối vẫn tiêu hao một permit của actor, và API `RateLimiter` không có cách "xem trước rồi
mới trừ" (`RateLimiterStatistics` là số liệu thống kê, đọc rồi hành động vẫn là race). Hệ quả là
giới hạn **chặt hơn**, không lỏng hơn — không tạo đường lách. Hành vi này được ghim bằng test
`IpRejection_ConsumesAnActorPermit...`.

**Rate limiter chạy TRƯỚC authorization.** Nếu `UseRateLimiter()` đứng sau `UseAuthorization()`
thì request không có session bị trả 401 trước khi policy của endpoint kịp chạy — kẻ gọi ẩn
danh gõi bao nhiêu lần cũng không bị trừ ngân sách IP. Đã đo: với limiter đứng sau, **10/10**
request ẩn danh đều 401 và không request nào bị tính quota. Đánh đổi có chủ đích: request ẩn
danh hết quota nhận 429 thay vì 401. `SessionAuthenticationMiddleware` đã chạy trước nên
partition key theo actor vẫn lấy được từ claims; request ẩn danh rơi về `actor:anon:{ip}`,
tức chỉ còn một chiều IP — đúng như mong muốn.

**Forwarded headers.** `ForwardedHeadersOptions` mặc định *tin mọi proxy* (`KnownProxies`/
`KnownNetworks` rỗng = trust anything), nên để nguyên thì client tự gửi `X-Forwarded-For` sẽ
đổi được `RemoteIpAddress` và lách mọi ngưỡng theo IP. Vì vậy `X-Forwarded-For` chỉ được xử lý
khi có **ít nhất một** proxy/CIDR parse hợp lệ trong `ReverseProxy:KnownProxies` /
`KnownNetworks`; cấu hình rỗng hoặc toàn mục hỏng thì bỏ qua header đó và dùng IP socket thật
(quyết định dựa trên số địa *parse được*, không phải độ dài mảng — nếu không, một mục rỗng sẽ
âm thầm quay về "tin tất cả"). `X-Forwarded-Proto` giữ nguyên như cũ để không phá
scheme/redirect sau TLS termination. `UseForwardedHeaders` phải chạy **trước** `UseRateLimiter`
vì partition key đọc `RemoteIpAddress`.

**Hạn chế đã biết:** limiter sống trong tiến trình. Scale ra N replica thì ngưỡng thực tế
nhân N. Giới hạn toàn cục cần store dùng chung (Redis) — repo chưa có.

### Điểm mâu thuẫn đã phát hiện và xử lý

| Nguồn | Sai lệch | Xử lý |
|---|---|---|
| `docs/api/openapi.yaml` `CreateHoldRequest.selection.mode` | Handler thật nhận `showId` + `seats` + `gaItems`; không có `selection`, không có `ticketTypeId` | openapi đã viết lại theo handler |
| `docs/api/openapi.yaml` `Hold.status` enum | Có `released`, không có `HoldStatus` thật | openapi dùng đúng `Active\|Converted\|Expired\|Cancelled` |
| `docs/api/openapi.yaml` `Order` (`orderCode`, `total`, `paymentFailed`) | Không có cột này trong `orders` | openapi dùng `OrderView` |
| `docs/api/openapi.yaml` `DELETE /holds/{id}` → 204 | FE đọc body; chung contract yêu cầu DELETE trả 200/204 nhất quán | đã đổi thành 200 + `CancelHoldResponse` |
| `docs/module-booking/02-ky-thuat.md` mục BOOKING-007 ví dụ `pageNumber` | Endpoint dùng `page` | ví dụ đã sửa, envelope chốt là `{items,totalCount,page,pageSize}` |
| Các mục audit ghi `traceId` trong Problem Details | `ApiProblem` thật ghi `correlationId` | mục này + openapi dùng `correlationId`; `traceId` trong các mục audit là boilerplate |
| Mục audit "chưa có public adapter enum→BusinessErrorCodes" | Đã có [BookingProblem.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Api/BookingProblem.cs) | số 5003..5011 cấp mới trong `BusinessErrorCodes` |

<a id="BOOKING-001"></a>
## BOOKING-001 — Tạo hold cho ghế và GA

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| INTERNAL_ERROR | 500 | Lỗi nội bộ | Lỗi không dự kiến; log correlationId và không lộ exception |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [CreateHoldHandler.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateHoldHandler.cs:35) — `public async Task<CreateHoldResult> HandleAsync( CreateHoldRequest request, Guid actorId, CancellationToken ct)` |
| Chữ ký | `public async Task<CreateHoldResult> HandleAsync( CreateHoldRequest request, Guid actorId, CancellationToken ct)` |
| Schema liên quan | [CreateHoldRequest](#schema-createholdrequest), [CreateHoldResult](#schema-createholdresult) |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Nhận ShowId, danh sách inventory unit và bucket với actor máy chủ.
2. Từ chối giỏ rỗng, số lượng không dương, ghế trùng và bucket không thuộc show.
3. Gom số lượng theo TicketTypeId, so MinPerOrder/MaxPerOrder và cửa sổ bán bằng giờ DB.
4. Bắt đầu transaction chung Booking/Inventory; kiểm tra idempotency.
5. Giữ ghế theo thứ tự ID ổn định và GA bằng conditional update.
6. Nếu thiếu bất kỳ item nào rollback toàn bộ; nếu đủ ghi Hold/Items và idempotency rồi commit.
7. Trả HoldId và ExpiresAt chính xác; realtime không được làm biến kết quả commit thành thất bại.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- HandleAsync bỏ qty<=0 sau gộp, không chặn giỏ rỗng; đọc gaTicketTypeIds bằng indexer không kiểm tra thiếu; số ghế kiểm tra trên toàn giỏ và bỏ MinPerOrder.
  → **Cập nhật**: `POST /api/booking/holds` đã mount (xem [Public Booking API](#BOOKING-PUBLIC-API)) và đã chặn giỏ rỗng + `quantity <= 0` ở tầng API. Các ghi chú còn lại của audit vẫn đúng với handler.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateHoldHandler.cs`; cần trace caller/callee trong acceptance.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Validate từng quantity trước cộng bằng checked arithmetic; resolve đủ tất cả bucket; đếm vé theo hạng gồm seats+GA; kiểm tra saleStart/saleEnd và show/event đang bán. Giữ chữ ký HandleAsync; thêm test giỏ rỗng, bucket lạ, min>1, hai hạng với max khác nhau và rollback partial.

<a id="BOOKING-002"></a>
## BOOKING-002 — Replay và xung đột idempotency hold

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| CONFLICT | 409 | Xung đột trạng thái | Phiên bản, trạng thái, idempotency hoặc tài nguyên cạnh tranh không cho phép |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [CreateHoldHandler.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateHoldHandler.cs:214) — `private async Task<CreateHoldResult?> CheckOrInsertIdempotencyAsync( Guid actorId, string keyHash, string? requestFingerprint, DateTime dbNow, CancellationToken ct)` |
| Chữ ký | `private async Task<CreateHoldResult?> CheckOrInsertIdempotencyAsync( Guid actorId, string keyHash, string? requestFingerprint, DateTime dbNow, CancellationToken ct)` |
| Schema liên quan | [CreateHoldResult](#schema-createholdresult) |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Canonicalize payload tại server và tạo fingerprint.
2. Khóa advisory transaction theo scope/actor/key.
3. Cùng key khác payload trả conflict.
4. Bản ghi completed đọc hold tương ứng và trả đúng phản hồi đã lưu.
5. Hết retention thì xử lý theo policy tái sử dụng key, không trả hold cũ như mới.
6. Kết thúc transaction cả nhánh replay và conflict.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Replay dùng existing.ExpiresAt là retention 24h; RequestFingerprint optional nhưng DB NOT NULL; không xử lý retention hết hạn.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateHoldHandler.cs`; cần trace caller/callee trong acceptance.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Lưu response snapshot gồm HoldId và HoldExpiresAt khi complete hoặc đọc holds; server tự tạo fingerprint SHA-256 từ payload chuẩn; kiểm tra retention trước replay; reject retry expired hold bằng 409; test replay sau đổi Catalog và sau hold expiry.

<a id="BOOKING-003"></a>
## BOOKING-003 — API tạo hold công khai

### Ví dụ contract tĩnh

Request POST /api/booking/holds:

~~~json
{
  "showId": "11111111-1111-4111-8111-111111111111",
  "seats": [],
  "gaItems": [],
  "idempotencyKey": "Mẫu minh họa",
  "requestFingerprint": "Mẫu minh họa"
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
| RATE_LIMITED | 429 | Vượt giới hạn | Actor/IP vượt quota đã cấu hình |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | ĐÃ TRIỂN KHAI — xem [Public Booking API](#BOOKING-PUBLIC-API) |
| HTTP/event/job | POST /api/booking/holds |
| Auth | Đề xuất: authenticated và owner/tenant scope trừ khi đặc tả nghiệp vụ nói public. |
| Điểm vào | [BookingModuleExtensions.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/BookingModuleExtensions.cs:1) — `Task<IResult> CreateHoldAsync(CreateHoldRequest request, ICurrentUserContext actor, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `Task<IResult> CreateHoldAsync(CreateHoldRequest request, ICurrentUserContext actor, CancellationToken ct)` — đề xuất |
| Schema liên quan | [CreateHoldRequest](#schema-createholdrequest) |

### Request

showId:uuid bắt buộc; seats:array<{inventoryUnitId:uuid}> bắt buộc có thể rỗng; gaItems:array<{bucketId:uuid,quantity:int32}> bắt buộc có thể rỗng; tổng items>=1; header Idempotency-Key bắt buộc.

### Response

201/200 {holdId:uuid,expiresAt:UTC,serverTime:UTC}; lỗi 400/401/403/409/429.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Nhận request đã xác thực hoặc guest theo policy rõ ràng.
2. Resolve actor không nhận actorId từ body.
3. Validate header Idempotency-Key 1..255 và body.
4. Gọi CreateHoldHandler một lần.
5. Ánh xạ lỗi về Problem Details và trả 201/replay 200.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- DI có CreateHoldHandler nhưng chỉ mount internal confirm; không có controller public tạo hold.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Booking/BookingModuleExtensions.cs`; cần trace caller/callee trong acceptance.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Tạo POST /api/booking/holds; giữ server fingerprint, chống CSRF cho cookie, quota đề xuất 20 request/phút/actor; trả 409 nếu tồn kho không đủ; không mở guest checkout trước có actor guest bền vững.

<a id="BOOKING-004"></a>
## BOOKING-004 — Đọc hold của chính actor

### Ví dụ contract tĩnh

Request GET /api/booking/holds/{id}: không có request body.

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
| CONFLICT | 409 | Xung đột trạng thái | Phiên bản, trạng thái, idempotency hoặc tài nguyên cạnh tranh không cho phép |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | ĐÃ TRIỂN KHAI — xem [Public Booking API](#BOOKING-PUBLIC-API) |
| HTTP/event/job | GET /api/booking/holds/{id} |
| Auth | Đề xuất: authenticated và owner/tenant scope trừ khi đặc tả nghiệp vụ nói public. |
| Điểm vào | [BookingModuleExtensions.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/BookingModuleExtensions.cs:1) — `Task<HoldView?> GetHoldAsync(Guid id, Guid actorId, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `Task<HoldView?> GetHoldAsync(Guid id, Guid actorId, CancellationToken ct)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

id:uuid route, actorId:uuid từ session.

### Response

200 {id,showId,status,effectiveStatus,expiresAt,serverTime,items:[{inventoryUnitId?,bucketId?,quantity}]}; 401/404.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác thực actor.
2. Tìm HoldId trong phạm vi ActorId.
3. So ExpiresAt với giờ DB để tính hiệu lực.
4. Trả items và deadline, không gia hạn.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Không có API đọc hold; UI chưa có contract phục hồi giỏ.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Booking/BookingModuleExtensions.cs`; cần trace caller/callee trong acceptance.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Tạo GET /api/booking/holds/{id}; chỉ owner, khác owner trả 404; trả 200 với effectiveStatus=Expired cho hold hết hạn; dùng snapshot inventory chỉ để hiển thị.

<a id="BOOKING-005"></a>
## BOOKING-005 — Hủy hold chủ động

### Ví dụ contract tĩnh

Request DELETE /api/booking/holds/{id}: không có request body.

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
| CONFLICT | 409 | Xung đột trạng thái | Phiên bản, trạng thái, idempotency hoặc tài nguyên cạnh tranh không cho phép |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | ĐÃ TRIỂN KHAI — xem [Public Booking API](#BOOKING-PUBLIC-API) |
| HTTP/event/job | DELETE /api/booking/holds/{id} |
| Auth | Đề xuất: authenticated và owner/tenant scope trừ khi đặc tả nghiệp vụ nói public. |
| Điểm vào | [BookingModuleExtensions.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/BookingModuleExtensions.cs:1) — `Task<CancelHoldResult> CancelHoldAsync(Guid id, Guid actorId, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `Task<CancelHoldResult> CancelHoldAsync(Guid id, Guid actorId, CancellationToken ct)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

id:uuid route; actor từ session.

### Response

200 {holdId,status}; 401/404/409.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác thực chủ sở hữu.
2. Khóa hold Active.
3. Nếu Converted thì conflict; Cancelled/Expired thì trả hiện trạng.
4. Release seats đang thuộc hold và GA allocation chưa released trong một transaction.
5. Đặt hold Cancelled và commit.
6. Phát thay đổi tồn kho.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- → **Cập nhật**: `DELETE /api/booking/holds/{id}` đã mount và idempotent (xem [Public Booking API](#BOOKING-PUBLIC-API)). Ma trận trạng thái thực tế khác audit: hold quá deadline trả 200 `Expired` **không** release (worker expiry sở hữu), và hold đã có order sống trả 409 chứ không phải chỉ `Converted`.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Booking/BookingModuleExtensions.cs`; cần trace caller/callee trong acceptance.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Thêm cancel idempotent theo hold; không release inventory đã Sold hoặc được tái giữ bởi hold khác; cùng lock order với confirm/expiry.

<a id="BOOKING-006"></a>
## BOOKING-006 — Checkout và tạo order từ hold

### Ví dụ contract tĩnh

Request POST /api/booking/orders:

~~~json
{
  "holdId": "11111111-1111-1111-1111-111111111111",
  "buyer": "example",
  "termsAccepted": "example",
  "termsVersion": "example",
  "acceptedTotal": 1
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
| CONFLICT | 409 | Xung đột trạng thái | Phiên bản, trạng thái, idempotency hoặc tài nguyên cạnh tranh không cho phép |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | ĐÃ TRIỂN KHAI — xem [Public Booking API](#BOOKING-PUBLIC-API) |
| HTTP/event/job | POST /api/booking/orders |
| Auth | Đề xuất: authenticated và owner/tenant scope trừ khi đặc tả nghiệp vụ nói public. |
| Điểm vào | [Order.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Domain/Order.cs:1) — `Task<OrderView> ConvertHoldToOrderAsync(Guid holdId, BuyerDetails buyer, string termsVersion, Guid actorId, string idempotencyKey, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `Task<OrderView> ConvertHoldToOrderAsync(Guid holdId, BuyerDetails buyer, string termsVersion, Guid actorId, string idempotencyKey, CancellationToken ct)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

holdId:uuid; buyer.fullName:string 1..200; buyer.email:string 3..254 email; buyer.phone:string 8..20; termsAccepted:true; termsVersion:string 1..64; acceptedTotal:int64>=0.

### Response

201 hoặc replay 200 {orderId,holdId,status:'PendingPayment',amountMinor:int64,currency:'VND',expiresAt,items}; 400/401/404/409 PRICE_CHANGED hoặc HOLD_EXPIRED.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Khóa hold còn hiệu lực thuộc actor.
2. Validate tên,email,điện thoại và đồng ý điều khoản.
3. Đọc giá hiện hành từng TicketType từ Catalog.
4. Snapshot đơn giá VND số nguyên và tổng quantity*unitPrice.
5. Unique HoldId bảo đảm một order; ghi order/items PendingPayment cùng transaction.
6. Trả order và deadline bằng deadline hold, không kéo dài TTL.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Chỉ có entity/DbContext orders và order_items; không có command tạo order/checkout.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Booking/Domain/Order.cs`; cần trace caller/callee trong acceptance.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Tạo handler với server pricing; giá đổi yêu cầu khách xác nhận lại trước tạo; thêm buyer fields, acceptance version/time và price snapshot; định nghĩa tiền VND integer đồng, không dùng decimal fraction. Lưu idempotency response atomic.

<a id="BOOKING-007"></a>
## BOOKING-007 — Lịch sử và chi tiết đơn của khách

### Ví dụ contract tĩnh

Request GET /api/booking/orders và GET /api/booking/orders/{id}: không có request body.

Response thành công minh họa — envelope **phẳng** (không bọc `ApiResponse<T>`; cũng không dùng
`PagedResult<T>` vì DTO đó đặt tên là `pageNumber` còn endpoint dùng `page`):

~~~json
{
  "items": [],
  "totalCount": 1,
  "page": 1,
  "pageSize": 20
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
| Trạng thái | ĐÃ TRIỂN KHAI — xem [Public Booking API](#BOOKING-PUBLIC-API) |
| HTTP/event/job | GET /api/booking/orders và GET /api/booking/orders/{id} |
| Auth | Đề xuất: authenticated và owner/tenant scope trừ khi đặc tả nghiệp vụ nói public. |
| Điểm vào | [Order.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Domain/Order.cs:1) — `Task<PagedResult<OrderView>> GetOrdersAsync(Guid actorId, int page, int pageSize, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `Task<PagedResult<OrderView>> GetOrdersAsync(Guid actorId, int page, int pageSize, CancellationToken ct)` — đề xuất |
| Schema liên quan | [PagedResult](#schema-pagedresult) |

### Request

page:int>=1 mặc định1; pageSize:int1..100 mặc định20; id uuid cho detail.

### Response

200 {items,totalCount,page,pageSize}; detail200 OrderView; 401/404.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác thực actor.
2. Lọc mọi query bởi ActorId trước search/paging.
3. Sắp CreatedAt và Id giảm dần.
4. Trả danh sách hoặc chi tiết với payment summary, không chứa gateway secret.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Entity Order tồn tại nhưng chưa có query/API.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Booking/Domain/Order.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Tạo GET /api/booking/orders?page=1&pageSize=20 và /{id}; pageSize 1..100; không cho đoán ID đọc đơn người khác; order status chỉ đọc từ DB.

<a id="BOOKING-008"></a>
## BOOKING-008 — Xác nhận hold nội bộ

### Ví dụ contract tĩnh

Request POST /internal/holds/{holdId:guid}/confirm:

~~~json
{
  "holdId": "11111111-1111-1111-1111-111111111111"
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
| CONFLICT | 409 | Xung đột trạng thái | Phiên bản, trạng thái, idempotency hoặc tài nguyên cạnh tranh không cho phép |
| RATE_LIMITED | 429 | Vượt giới hạn | Actor/IP vượt quota đã cấu hình |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | POST /internal/holds/{holdId:guid}/confirm |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [BookingInternalEndpoints.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Api/BookingInternalEndpoints.cs:34) — `public static IEndpointRouteBuilder MapBookingInternalEndpoints(this IEndpointRouteBuilder app)` |
| Chữ ký | `public static IEndpointRouteBuilder MapBookingInternalEndpoints(this IEndpointRouteBuilder app)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

holdId:uuid route; không body; user có role admin.

### Response

200 {holdId,status:'Converted',confirmedAt};401 {error:'unauthenticated'};404 hold_not_found;409 hold_not_active hoặc hold_expired;403/429 middleware.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác minh policy Admin và mạng nội bộ.
2. Mở UoW, đọc hold/items.
3. Nếu không Active hoặc đã hết hạn rollback và trả409.
4. Chuyển inventory thuộc hold thành Sold, hold thành Converted.
5. Commit và ghi kết quả audit.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Endpoint có nhưng không tạo Order/Payment; MarkSoldAsync chưa chuyển counter GA; đọc Active và cập nhật chưa có lock hold tường minh chống confirm song song.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Booking/Api/BookingInternalEndpoints.cs`; cần trace caller/callee trong acceptance.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Không dùng endpoint này như bằng chứng đã thanh toán; khóa hold khi đọc, kiểm tra chính xác số inventory còn thuộc hold; hoàn thiện GA conversion trong cùng transaction; audit bền vững, test confirm/expiry và confirm/confirm. Kiểm chứng hai policy rate limit thực sự cùng có hiệu lực.

## Phụ lục schema DTO/model

<a id="schema-createholdrequest"></a>
### CreateHoldRequest

Nguồn: [production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateHoldRequest.cs:14](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateHoldRequest.cs:14). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `showId` | `Guid` | required | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `seats` | `IReadOnlyList<SeatHoldRequest>` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `gaItems` | `IReadOnlyList<GaHoldRequest>` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `idempotencyKey` | `string?` | nullable; default `null` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `requestFingerprint` | `string?` | nullable; default `null` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-createholdresult"></a>
### CreateHoldResult

Nguồn: [production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateHoldRequest.cs:22](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateHoldRequest.cs:22). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `success` | `bool` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `holdId` | `Guid?` | nullable; default `null` | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `expiresAt` | `DateTime?` | nullable; default `null` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `errorCode` | `BookingErrorCode?` | nullable; default `null` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `errorMessage` | `string?` | nullable; default `null` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `idempotentReplay` | `bool` | không có required explicit; default `false` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-pagedresult"></a>
### PagedResult

> **Booking public API không dùng DTO này.** `GET /api/booking/orders` trả
> `OrderPageResponse` phẳng `{items,totalCount,page,pageSize}` để khớp
> `production/frontend/src/shared/bookingApi.ts`. `PagedResult<T>` vẫn là kiểu dùng
> chung của `Ticketing.Core` cho các module khác; đừng dùng nó làm mẫu cho Booking.

Nguồn: [production/backend/src/Ticketing.Core/Models/Paging/PagedResult.cs:6](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Core/Models/Paging/PagedResult.cs:6). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `items` | `IReadOnlyList<T>` | không có required explicit; default `Array.Empty<T>()` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `totalCount` | `long` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `pageNumber` | `int` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `pageSize` | `int` | không có required explicit | Mặc định20; giới hạn đích1..100. |
