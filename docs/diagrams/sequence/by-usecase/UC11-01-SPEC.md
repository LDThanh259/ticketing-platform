# UC11-01 — Đặc tả use case: Giữ chỗ ghế / vé GA

> **Ngày rà soát source:** 2026-10-29
> **Phạm vi:** `POST /api/booking/holds`, giữ inventory theo ghế đánh số hoặc vé GA.
> **Căn cứ:** source hiện tại là chuẩn chính; [STUDY-GUIDE.md](F:/Learn/ticketing-platform/docs/diagrams/STUDY-GUIDE.md#L16), [sequence diagram](F:/Learn/ticketing-platform/docs/diagrams/sequence/by-usecase/seq-UC11-01.drawio) và [TRACEABILITY.md](F:/Learn/ticketing-platform/docs/diagrams/sequence/TRACEABILITY.md#L5674) dùng để đối chiếu.
> **Giới hạn xác minh:** chỉ đọc source và tài liệu; không sửa source, không chạy test, không gọi API hoặc tạo giao dịch thật.

## 1. Mục đích và phạm vi

Người mua đã đăng nhập chọn một suất diễn (`ShowId`) cùng một hoặc nhiều ghế hoặc vé khu vực đứng (GA). Backend kiểm tra quyền truy cập, giới hạn mua và khả năng bán, rồi giữ inventory tạm thời trong 15 phút. Kết quả là một `Hold` trạng thái `Active` và các dòng inventory mang trạng thái đang giữ.

UC này **chưa tạo order, chưa mở phiên PayPal, chưa capture thanh toán và chưa phát hành ticket**. Các bước đó nằm ở các use case tiếp theo của buyer journey. Backend entry point là `POST /api/booking/holds`; trang sự kiện chỉ khởi tạo yêu cầu từ UI. Endpoint nằm trong group bắt buộc authorization và có write rate limit. [BookingPublicEndpoints.cs:37](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs#L37) · [BookingPublicEndpoints.cs:44](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs#L44)

### Điều kiện và kết quả

| Mục | Mô tả |
|---|---|
| Actor | Buyer đã xác thực. `actorId` lấy từ `ICurrentUserContext.UserId`, không lấy từ JSON body. |
| Trigger backend | `POST /api/booking/holds`, header `Idempotency-Key`, body có `showId` và ít nhất một ghế hoặc mục GA. |
| Tiền điều kiện | Show có thể bán; ghế/bucket thuộc show; hạng vé có thể bán; request đáp ứng giới hạn tổng số vé và min/max theo hạng. |
| Kết quả mới | Server sinh `HoldId`, đặt deadline mặc định `dbNow + 15 phút`, giữ seat/GA và lưu Hold/Items. Response tạo mới là HTTP 201. |
| Kết quả replay | Cùng actor, scope, key và fingerprint đã hoàn tất: trả Hold cũ, HTTP 200; không giữ inventory lần nữa và không gia hạn deadline. |
| Bước tiếp theo | Client dùng `HoldId` để đọc trạng thái, xem quote, rồi đi tiếp sang tạo order/thanh toán ở use case riêng. |

## 2. Phân biệt các ID và thuật ngữ

| Giá trị | Ý nghĩa trong UC11-01 | Nguồn / nơi dùng |
|---|---|---|
| `ShowId` | Một suất diễn cụ thể. Không đồng nghĩa với `TicketTypeId`. | Client gửi trong body; inventory và usage query đều giới hạn theo show. |
| `SeatDefinitionId` | ID của ghế trong cấu hình sơ đồ/map. | Dữ liệu map; dùng lúc provision inventory. |
| `InventoryUnitId` | Dòng inventory của một ghế cụ thể **trong một show**. Đây là ID client gửi khi chọn ghế. | Được server provision từ `SeatDefinitionId`; duy nhất theo cặp `(ShowId, SeatDefinitionId)`. Cùng một ghế vật lý ở hai show có hai unit khác nhau. [InventoryUnit.cs:5](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Domain/InventoryUnit.cs#L5) · [InventoryProvisioningService.cs:12](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/InventoryProvisioningService.cs#L12) · [InventoryDbContext.cs:41](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Infrastructure/Persistence/InventoryDbContext.cs#L41) |
| `BucketId` | Dòng tồn kho theo số lượng của một bucket GA; không phải ghế đánh số. | Client gửi cùng `quantity`; backend đối chiếu bucket/show và cập nhật bucket hold. |
| `TicketTypeId` | Hạng vé gắn với show, ví dụ VIP hoặc Standard. Một show có thể có nhiều `TicketTypeId`; ID này không định danh show hay một ghế. | Không cần client gửi cho API hold. Backend đọc metadata inventory để ánh xạ seat/bucket sang ticket type, rồi đọc Catalog để kiểm tra khả năng bán và min/max. [CreateHoldHandler.cs:165](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateHoldHandler.cs#L165) |
| `actorId` | Người dùng đã đăng nhập tạo hold. | Lấy từ `ICurrentUserContext`; server dùng nó để scope idempotency, giới hạn mua và truy vấn hold/order của chính actor. [BookingPublicEndpoints.cs:65](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs#L65) |
| `HoldId` | ID của lần giữ inventory. | Server sinh bằng `Guid.NewGuid()`; trả về trong response. |
| `Idempotency-Key` | Mã do client tạo để nhận diện lần thao tác cần retry an toàn. | FE gửi trong header; backend hash và scope theo operation/actor. |
| Fingerprint | Dấu vân tay của nội dung request, không phải key và không phải dữ liệu client có quyền chọn trong HTTP body. | Backend canonicalize show, seat IDs và GA bucket/quantity, rồi SHA-256. |

Inventory ghế được sinh khi provision từ map; service dùng `INSERT ... ON CONFLICT DO NOTHING` và unique key theo `(ShowId, SeatDefinitionId)`. GA được provision thành bucket. Đây là dữ liệu chuẩn bị trước use case tạo hold, không được tạo mới bởi request hold. [InventoryProvisioningService.cs:19](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/InventoryProvisioningService.cs#L19) · [InventoryProvisioningService.cs:44](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/InventoryProvisioningService.cs#L44)

## 3. Sơ đồ luồng thực thi

```mermaid
sequenceDiagram
    actor Buyer as Người mua
    participant UI as EventDetailPage
    participant API as POST /api/booking/holds
    participant Retry as PostgresTransactionRetry
    participant Handler as CreateHoldHandler
    participant UoW as CrossModuleUnitOfWork
    participant Idem as BookingIdempotencyStore
    participant Catalog as Catalog readers
    participant Inventory as InventoryReservationService
    participant PG as PostgreSQL

    Buyer->>UI: Chọn show, ghế / số lượng GA
    UI->>UI: Tạo/giữ Idempotency-Key cho payload
    UI->>API: POST + Authorization + Idempotency-Key + body
    API->>API: Validate actor, header và body
    API->>Retry: Chạy toàn bộ thao tác trong DI scope mới
    Retry->>Handler: HandleAsync(request, actorId)
    Handler->>Handler: Reject ghế trùng, gộp GA, tính fingerprint
    Handler->>UoW: BeginAsync; lấy dbNow và mở transaction
    Handler->>Idem: Acquire(scope, actor, key, fingerprint)
    Idem->>PG: Advisory xact lock theo key; đọc/ghi idempotency record
    alt Replay
        Idem-->>Handler: HoldId cũ
        Handler->>PG: Đọc deadline thật của hold
        Handler->>UoW: Rollback transaction đọc
        Handler-->>API: Replay result
    else Key mới
        Handler->>PG: Advisory xact lock theo actor + show; đọc usage
        Handler->>Catalog: Kiểm tra show và ticket type
        Handler->>Inventory: Reserve seat bằng conditional UPDATE
        Handler->>Inventory: Reserve GA bằng CTE / cập nhật bucket
        Inventory->>PG: Ghi inventory trong transaction chung
        Handler->>PG: Ghi Hold + HoldItems + Complete idempotency
        Handler->>UoW: Commit
        Handler-->>API: HoldId + deadline
    end
    API-->>UI: 201 tạo mới hoặc 200 replay
    UI->>API: GET /holds/{id} khi cần trạng thái hiện tại
    API-->>UI: Status + EffectiveStatus + ExpiresAt
```

`Catalog readers` là lời gọi đọc trong ứng dụng qua interface; `CrossModuleUnitOfWork` enlist Booking và Inventory vào cùng transaction PostgreSQL. Catalog reader dùng Catalog context riêng, không được handler enlist vào transaction này. Các bước hiện thực được đăng ký qua DI tại [BookingModuleExtensions.cs:43](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/BookingModuleExtensions.cs#L43), [InventoryModuleExtensions.cs:46](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/InventoryModuleExtensions.cs#L46), [CatalogModuleExtensions.cs:82](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/CatalogModuleExtensions.cs#L82) và [InfrastructureExtensions.cs:53](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Infrastructure/InfrastructureExtensions.cs#L53).

## 4. Bản đồ đường đi và giải thích theo source

### 4.1 Frontend tạo request; HTTP endpoint mới là backend entry point

`EventDetailPage` giữ một instance `IdempotencyKey` trong `useRef`; trước khi gọi API, nó đưa JSON của selection hiện tại vào `forRequest`. Khi request thay đổi, helper sẽ tạo UUID mới. Khi request giống, nó giữ nguyên UUID trong cùng instance component. [EventDetailPage.tsx:90](F:/Learn/ticketing-platform/production/frontend/src/catalog/EventDetailPage.tsx#L90) · [EventDetailPage.tsx:318](F:/Learn/ticketing-platform/production/frontend/src/catalog/EventDetailPage.tsx#L318) · [checkoutFlow.ts:169](F:/Learn/ticketing-platform/production/frontend/src/checkout/checkoutFlow.ts#L169)

```ts
// production/frontend/src/checkout/checkoutFlow.ts:169-179
export class IdempotencyKey {
  private key = '';
  private fingerprint = '';

  forRequest(fingerprint: string): string {
    if (fingerprint !== this.fingerprint) {
      this.fingerprint = fingerprint;
      this.key = crypto.randomUUID();
    }
    return this.key;
  }
}
```

- Dòng 173-178: cùng fingerprint trong một instance trả cùng key; selection đổi thì tạo key mới. FE fingerprint ở đây chỉ là `JSON.stringify(selection.request)`, mục đích là quyết định có tái dùng key trong component hay không.
- `bookingApi.createHold` gửi request JSON và header `Idempotency-Key` đến `/api/booking/holds`. [bookingApi.ts:377](F:/Learn/ticketing-platform/production/frontend/src/shared/bookingApi.ts#L377)
- Key này không được ghi vào `checkoutStorage`: FE chỉ nhớ resource pointer gồm `holdId`, `showId`, `eventId` khi tạo hold thành công. Key biến mất khi component unmount/reload; quay lại màn chọn vé thường có instance và key mới. [EventDetailPage.tsx:323](F:/Learn/ticketing-platform/production/frontend/src/catalog/EventDetailPage.tsx#L323) · [checkoutStorage.ts:59](F:/Learn/ticketing-platform/production/frontend/src/checkout/checkoutStorage.ts#L59)
- Nếu response timeout hoặc mất kết nối mà không biết server đã commit chưa, retry cùng payload phải dùng cùng key. Nếu payload thay đổi thì dùng key mới. Remount sinh key mới **không** chứng minh hold trước thất bại; trước khi tạo một thao tác mới, nên đọc hold đã lưu hoặc dùng `GET /holds/{id}`.

Endpoint khai báo authorization và rate limit; sau đó lấy actor từ context, đọc key, validate body và chuyển sang handler qua retry wrapper. [BookingPublicEndpoints.cs:37](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs#L37) · [BookingPublicEndpoints.cs:61](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs#L61)

```csharp
// production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs:68-76
if (currentUser.UserId is not Guid actor)
{
    return BookingProblem.Unauthorized(http);
}

var key = http.Request.Headers["Idempotency-Key"].ToString();
if (key.Trim().Length < IdempotencyKeyMinLength || key.Length > IdempotencyKeyMaxLength)
{
    return BookingProblem.Validation(http, "Idempotency-Key header must be 1..255 characters.");
}
```

- Dòng 68-71: actor phải có trong authenticated context; API không cho client chọn actor bằng body.
- Dòng 73-76: key bắt buộc và giới hạn 1..255 ký tự. Code kiểm tra độ dài đã `Trim()` nhưng truyền biến `key` gốc vào request; do đó key có khoảng trắng đầu/cuối vẫn được hash như nội dung gốc. FE hiện gửi UUID nên không tạo dạng này.

Endpoint yêu cầu có `showId`, có ít nhất một seat/GA item, GA quantity dương và ID khác Guid rỗng. Sau khi tạo request, endpoint chạy handler qua `ExecuteInFreshScopeAsync`; response mới là 201, replay là 200. [BookingPublicEndpoints.cs:89](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs#L89) · [BookingPublicEndpoints.cs:111](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs#L111) · [BookingPublicEndpoints.cs:118](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs#L118) · [BookingPublicEndpoints.cs:143](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs#L143)

### 4.2 Canonicalize request, mở transaction, kiểm tra idempotency

```csharp
// production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateHoldHandler.cs:42-66
var seatIds = request.Seats.Select(s => s.InventoryUnitId).ToList();
if (seatIds.Distinct().Count() != seatIds.Count)
    return CreateHoldResult.Fail(BookingErrorCode.DuplicateSeatInRequest, "Duplicate seat in request");

var mergedGaItems = request.GaItems
    .GroupBy(g => g.BucketId)
    .Select(g => new GaHoldRequest(g.Key, g.Sum(x => x.Quantity)))
    .Where(g => g.Quantity > 0)
    .OrderBy(g => g.BucketId)
    .ToList();

var fingerprint = request.RequestFingerprint
    ?? BookingIdempotencyStore.ComputeFingerprint(
        IdempotencyScope, request.ShowId, seatIds,
        mergedGaItems.Select(g => new KeyValuePair<Guid, int>(g.BucketId, g.Quantity)));

var dbNow = await uow.BeginAsync(ct);
uow.Enlist(bookingDb);
```

- Ghế trùng bị từ chối trước khi transaction/idempotency bắt đầu. GA trùng cùng bucket được cộng lại; GA quantity không hợp lệ cũng đã bị endpoint chặn.
- Backend fingerprint tính từ scope, show, seat IDs đã distinct/sắp xếp và GA items đã gộp/sắp xếp. SHA-256 được áp dụng lên chuỗi chuẩn hóa. Vì vậy đổi thứ tự phần tử nhưng giữ cùng lựa chọn sẽ không đổi fingerprint. [BookingIdempotencyStore.cs:225](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/BookingIdempotencyStore.cs#L225) · [BookingIdempotencyStore.cs:261](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/BookingIdempotencyStore.cs#L261)
- Frontend JSON fingerprint và backend SHA-256 fingerprint là hai giá trị/thuật toán khác nhau. FE chỉ dùng JSON để phát hiện selection thay đổi; backend tự tính fingerprint tin cậy khi đi qua HTTP endpoint. `CreateHoldRequest` có field fingerprint tùy chọn cho tương thích call site nội bộ/test, nhưng public endpoint không nhận fingerprint từ body. [CreateHoldRequest.cs:12](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateHoldRequest.cs#L12)
- `BeginAsync` mở Npgsql connection và transaction, đọc `SELECT NOW()` làm `dbNow`; `Enlist` gắn Booking `DbContext` vào cùng connection/transaction. Inventory reservation service enlist Inventory context vào cùng UoW khi cần. [CrossModuleUnitOfWork.cs:65](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Infrastructure/Persistence/CrossModuleUnitOfWork.cs#L65) · [CrossModuleUnitOfWork.cs:81](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Infrastructure/Persistence/CrossModuleUnitOfWork.cs#L81) · [InventoryReservationService.cs:309](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationService.cs#L309)

`BookingIdempotencyStore.AcquireAsync` nhận `scope = holds:create`, actor, key và fingerprint. Record được định danh theo `(Scope, ActorId, KeyHash)`; `KeyHash = SHA-256(key)`. Cùng key nhưng actor khác hoặc scope khác là namespace khác. Scope tạo order tách riêng là `orders:create`. [BookingIdempotencyStore.cs:44](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/BookingIdempotencyStore.cs#L44) · [BookingIdempotencyStore.cs:46](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/BookingIdempotencyStore.cs#L46) · [BookingIdempotencyStore.cs:65](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/BookingIdempotencyStore.cs#L65)

| Kết quả acquire | Điều kiện | Hành vi |
|---|---|---|
| `Proceed` | Chưa có record hoặc record cũ đã quá hạn. | Tạo record `Processing`, tiếp tục tạo hold. |
| `Replay` | Cùng key + fingerprint; record `Completed` có resource. | Đọc HoldId/deadline cũ, rollback transaction đọc, trả kết quả cũ. |
| `Conflict` | Cùng key nhưng fingerprint khác. | Không thực hiện yêu cầu mới; trả `IDEMPOTENCY_KEY_REUSED` (HTTP conflict theo error mapping). |
| `InProgress` | Không lấy được lock cùng key hoặc record đang `Processing`. | Rollback; trả `CONCURRENT_MODIFICATION`, cho client retry sau. |

Store giữ record 24 giờ. Khi có request đến sau `ExpiresAt`, record hết hạn bị xóa trong transaction và key được xem như mới. Worker cleanup cũng được đăng ký trong cấu hình PostgreSQL; đó là dọn dữ liệu riêng, không phải thời điểm bắt buộc để record hết hiệu lực. [BookingIdempotencyStore.cs:52](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/BookingIdempotencyStore.cs#L52) · [BookingIdempotencyStore.cs:82](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/BookingIdempotencyStore.cs#L82) · [BookingIdempotencyCleanupWorker.cs:11](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Infrastructure/Workers/BookingIdempotencyCleanupWorker.cs#L11)

**Key khác fingerprint:** key là danh tính của lần thao tác để retry; fingerprint là phép kiểm tra lần retry đó có gửi lại đúng nội dung đã gắn với key hay không. Cùng key + nội dung khác phải conflict; key mới + nội dung giống vẫn là thao tác mới và có thể bị chặn bởi active hold/inventory rules.

**Lưu ý về key gốc:** bảng `booking_idempotency_records` lưu `KeyHash`, nhưng handler hiện cũng gán `request.IdempotencyKey` gốc vào `Hold.IdempotencyKey`. Vì vậy không đúng khi nói key gốc tuyệt đối không được ghi vào database. Cột `Hold.IdempotencyKey` có độ dài tối đa 255. [CreateHoldHandler.cs:264](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateHoldHandler.cs#L264) · [Hold.cs:17](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Domain/Hold.cs#L17) · [20260823121358_InitialBookingSchema.cs:43](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Infrastructure/Persistence/Migrations/20260823121358_InitialBookingSchema.cs#L43)

### 4.3 Hai advisory lock khác nhau; row lock riêng cho inventory

Trong luồng có **hai advisory lock** với key và mục đích khác nhau, cùng dùng transaction PostgreSQL:

1. **Idempotency lock — cùng scope + actor + keyHash.** `pg_try_advisory_xact_lock(...)` không chờ; nếu request khác đang giữ lock, trả `InProgress` sớm. Nó ngăn hai request cùng key cùng đi qua nhánh tạo mới. [BookingIdempotencyStore.cs:67](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/BookingIdempotencyStore.cs#L67) · [BookingIdempotencyStore.cs:72](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/BookingIdempotencyStore.cs#L72)
2. **Actor/show lock — cùng actor + show.** `pg_advisory_xact_lock(...)` chờ transaction trước kết thúc, rồi handler mới aggregate usage. Lock này bảo vệ giới hạn một hold đang hoạt động và tối đa 10 vé của một actor cho một show, kể cả khi hai request dùng key khác nhau. [CreateHoldHandler.cs:355](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateHoldHandler.cs#L355) · [CreateHoldHandler.cs:360](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateHoldHandler.cs#L360) · [CreateHoldHandler.cs:362](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateHoldHandler.cs#L362)

Ngoài advisory locks, PostgreSQL tự giữ row locks khi seat `UPDATE` hoặc GA `FOR UPDATE`/bucket `UPDATE` chạy. Những lock này không thay cho hai advisory lock trên: chúng bảo vệ các dòng inventory cụ thể.

| Lock / cơ chế | Phạm vi khóa | Chờ hay trả ngay? | Cái được bảo vệ | Vòng đời / nơi thấy |
|---|---|---|---|---|
| `pg_try_advisory_xact_lock` | scope + actor + hash của idempotency key | Trả false ngay nếu có transaction khác giữ lock đó | Một lần thao tác cùng key | PostgreSQL advisory lock manager; tự nhả khi transaction kết thúc. |
| `pg_advisory_xact_lock` | actor + show | Chờ transaction trước | Giới hạn mua/active hold cho cùng người và show qua các key khác nhau | PostgreSQL advisory lock manager; tự nhả khi commit/rollback. |
| Seat `UPDATE inventory_units` | Một inventory row tại một thời điểm | Cạnh tranh cập nhật row được PostgreSQL tuần tự hóa | Không giữ trùng cùng seat; điều kiện chỉ nhận Available hoặc Held đã hết hạn | Row lock PostgreSQL trong transaction hiện tại. |
| GA `FOR UPDATE SKIP LOCKED` và `UPDATE inventory_buckets` | Các GA reservation hết hạn được claim và bucket tương ứng | Bỏ qua reservation row đã bị worker/transaction khác claim; bucket update vẫn phải thỏa capacity predicate | Không tính lại phần GA hết hạn nếu transaction chưa chiếm được row; không vượt capacity | Row locks PostgreSQL trong transaction hiện tại. |
| Unique index/check constraint | Dữ liệu bền vững | Không phải advisory lock | Chống trùng inventory key / vượt sức chứa do lỗi hoặc race | Lưu trong schema, tồn tại sau transaction. |

Các advisory transaction locks không phải record khóa bền vững trong bảng ứng dụng; chúng nằm tạm thời trong vùng shared-memory lock manager của PostgreSQL. PostgreSQL hiển thị lock đang hoạt động qua `pg_locks`; advisory locks thuộc database được kết nối và transaction-level lock tự nhả ở cuối transaction. Xem [PostgreSQL: Explicit Locking — Advisory Locks](https://www.postgresql.org/docs/current/explicit-locking.html#ADVISORY-LOCKS) và [PostgreSQL: pg_locks](https://www.postgresql.org/docs/current/view-pg-locks.html). Trong code hiện tại, `MemoryKeyedLockProvider` cũng được đăng ký hạ tầng, nhưng `CreateHoldHandler` không nhận hay gọi provider đó; không nên nhầm nó với khóa của UC này. [InfrastructureExtensions.cs:62](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Infrastructure/InfrastructureExtensions.cs#L62) · [CreateHoldHandler.cs:15](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateHoldHandler.cs#L15)

### 4.4 Kiểm tra usage, show và ticket type

Sau idempotency, handler kiểm tra tổng request không quá 10 vé, rồi gọi `ReadActorShowUsageAsync`. Hàm lấy actor/show advisory lock trước khi query, sau đó tính:

- `ActiveHolds`: số hold còn hạn với `Status = Active`;
- `Tickets`: vé trong hold còn hạn, order `PendingPayment` còn hạn và order `Paid`;
- `HasPendingOrder` cùng ID order/hold để client có thể tiếp tục checkout đang chờ;
- ID hold active mới nhất nếu có.

Query được lọc theo cả `ActorId` và `ShowId`; hold active và pending order dùng chung mốc `dbNow`. Nếu đã có hold hoặc pending order, request mới rollback và trả `ACTIVE_HOLD_EXISTS` hoặc `PENDING_ORDER_EXISTS`; nếu vượt tổng 10 vé sau cộng usage hiện tại, trả `ORDER_QUANTITY_OUT_OF_RANGE`. [CreateHoldHandler.cs:126](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateHoldHandler.cs#L126) · [CreateHoldHandler.cs:135](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateHoldHandler.cs#L135) · [CreateHoldHandler.cs:369](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateHoldHandler.cs#L369)

Tiếp đó Catalog accessibility checker xác nhận show tồn tại và có trạng thái `Scheduled` hoặc `Ongoing`, event ở trạng thái `Published`. Metadata inventory ánh xạ seat/bucket sang `TicketTypeId`; `CatalogTicketTypeReader` đọc ticket type theo lô. Handler xác nhận ticket type đang bán tại `dbNow`, sau đó cộng seat (mỗi ghế 1) và GA quantities theo **từng ticket type** để kiểm tra min/max. Các bucket khác nhau nhưng cùng ticket type được cộng chung. [CatalogShowAccessibilityChecker.cs:14](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Infrastructure/Services/CatalogShowAccessibilityChecker.cs#L14) · [CatalogTicketTypeReader.cs:13](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Infrastructure/Services/CatalogTicketTypeReader.cs#L13) · [CreateHoldHandler.cs:176](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateHoldHandler.cs#L176) · [TicketTypeValidationDto.cs:40](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Core/Contracts/TicketTypeValidationDto.cs#L40)

**Điểm cần kiểm chứng:** phần batch validation chỉ chạy khi `allTicketTypeIds.Length > 0`. Với request GA-only mà không resolve được bucket → ticket type nào, nhánh catalog/min-max có thể bị bỏ qua; bước reserve GA vẫn kiểm tra bucket/show/capacity và có thể trả inventory unavailable. Chưa chạy test/runtime cho trường hợp dữ liệu mapping hỏng này, nên không suy rộng ra kết quả cụ thể của mọi provider/cấu hình. Vị trí guard: [CreateHoldHandler.cs:177](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateHoldHandler.cs#L177) · [CreateHoldHandler.cs:182](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateHoldHandler.cs#L182).

### 4.5 Giữ seat và GA

Với ghế, service sắp xếp ID để các request lock theo thứ tự ổn định, rồi dùng raw Npgsql `UPDATE` trên đúng connection/transaction của UoW. Điều kiện `WHERE` yêu cầu đúng `ShowId`, đúng `Id`, và seat đang `Available` hoặc `Held` nhưng đã hết hạn tại `dbNow`. Mỗi update trả version mới. Nếu số dòng giữ được khác tổng số ghế yêu cầu, handler rollback toàn bộ; không giữ lại một phần selection. [InventoryReservationService.cs:38](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationService.cs#L38) · [InventoryReservationService.cs:42](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationService.cs#L42) · [InventoryReservationService.cs:71](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationService.cs#L71) · [InventoryReservationService.cs:103](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationService.cs#L103)

```sql
-- InventoryReservationService.cs:71-83 (trích đúng điều kiện cập nhật seat)
UPDATE "inventory_units"
SET "Status" = 'Held',
    "ActiveHoldId" = @holdId,
    "HoldExpiresAt" = @expiresAt,
    "Version" = "Version" + 1
WHERE "ShowId" = @showId
  AND "Id" = @id
  AND ("Status" = 'Available'
       OR ("Status" = 'Held' AND "HoldExpiresAt" IS NOT NULL AND "HoldExpiresAt" <= @dbNow))
RETURNING "Id", "Version"
```

Với GA, một CTE chọn các reservation hết hạn và claim bằng `FOR UPDATE SKIP LOCKED`; sau đó cập nhật `HeldQuantity` bucket, đánh dấu reservation cũ `Released`, và insert reservation mới trong cùng statement/transaction. Check constraint của bucket còn làm hàng rào cuối để `HeldQuantity + SoldQuantity <= SellableCapacity`. [InventoryReservationService.cs:127](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationService.cs#L127) · [InventoryReservationService.cs:135](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationService.cs#L135) · [InventoryReservationService.cs:139](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationService.cs#L139) · [InventoryDbContext.cs:47](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Infrastructure/Persistence/InventoryDbContext.cs#L47)

Nếu GA reserve thất bại vì capacity hết, transaction rollback và trả inventory unavailable. Nếu thất bại do reservation hết hạn đang được transaction khác release/claim, handler trả concurrent modification và hướng client retry cùng idempotency key. Nếu seat selection thiếu dù chỉ một chiếc, toàn bộ transaction cũng rollback.

### 4.6 Ghi Hold, complete idempotency, commit và response

Sau khi giữ inventory thành công, handler tạo Hold `Active`, ghi items cho seat và GA, lưu bằng `bookingDb.SaveChangesAsync`, complete idempotency record với resource `HoldId`, rồi commit một lần. Hold, HoldItems, inventory reservation và idempotency record vì vậy cùng commit/rollback trong transaction UoW. [CreateHoldHandler.cs:263](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateHoldHandler.cs#L263) · [CreateHoldHandler.cs:302](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateHoldHandler.cs#L302) · [CreateHoldHandler.cs:305](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateHoldHandler.cs#L305) · [CrossModuleUnitOfWork.cs:91](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Infrastructure/Persistence/CrossModuleUnitOfWork.cs#L91)

Hold TTL là 15 phút; record idempotency retention là 24 giờ. Hai mốc này có ý nghĩa khác nhau. Retry trong 24 giờ có thể replay Hold đã hết hạn và vẫn trả `ExpiresAt` cũ; replay không mở rộng thời hạn. Dùng `GET /api/booking/holds/{id}` để đọc trạng thái hiện tại: response gồm trạng thái đã lưu và `EffectiveStatus` tính theo DB time, nên có thể thấy row `Status = Active` nhưng `EffectiveStatus = Expired` khi worker chưa cập nhật row. [CreateHoldHandler.cs:25](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateHoldHandler.cs#L25) · [BookingIdempotencyStore.cs:52](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/BookingIdempotencyStore.cs#L52) · [BookingQueries.cs:24](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Queries/BookingQueries.cs#L24) · [BookingPublicEndpoints.cs:149](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs#L149)

### 4.7 Notification, retry và ranh giới PayPal

- Seat availability notification được gọi **sau commit** và bọc try/catch best-effort; lỗi notification không biến một Hold đã commit thành lỗi giữ chỗ. [CreateHoldHandler.cs:322](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateHoldHandler.cs#L322) · [InventoryReservationService.cs:643](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationService.cs#L643)
- GA notifier được gọi trong đường reserve GA. Với PostgreSQL implementation, nó dùng `pg_notify` trên transaction hiện hành; PostgreSQL chỉ chuyển notification sau commit. Listener/SignalR là chặng downstream; không đồng nhất lời gọi `pg_notify` với việc client đã nhận realtime event. [AvailabilityNotifier.cs:33](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/AvailabilityNotifier.cs#L33) · [IAvailabilityNotifier.cs:5](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/IAvailabilityNotifier.cs#L5)
- `PostgresTransactionRetry` chạy lại **toàn bộ handler trong DI scope mới** tối đa 3 lần retry sau lần đầu, chỉ với SQLSTATE deadlock `40P01` hoặc serialization failure `40001`. Nó không tự retry mọi timeout/network error. [PostgresTransactionRetry.cs:10](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Infrastructure/Persistence/PostgresTransactionRetry.cs#L10) · [PostgresTransactionRetry.cs:20](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Infrastructure/Persistence/PostgresTransactionRetry.cs#L20) · [PostgresTransactionRetry.cs:60](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Infrastructure/Persistence/PostgresTransactionRetry.cs#L60)
- Retry wrapper ghi rõ delegate không được gọi provider/side effect ngoài trước commit. UC11-01 không gọi PayPal. PostgreSQL transactional notification chỉ phát sau commit; thông báo seat được gọi post-commit. Đây không phải một distributed transaction giữa DB và PayPal.

## 5. So sánh advisory lock với distributed lock

Trong hội thoại, “distributed lock” được dùng theo nghĩa thường gặp: lock qua Redis/etcd hoặc một dịch vụ lock riêng. Advisory lock PostgreSQL có thể phối hợp nhiều instance ứng dụng **nếu tất cả cùng dùng đúng PostgreSQL database và cùng quy ước key**; theo đó nó cũng là một cơ chế phối hợp trong deployment phân tán, nhưng backend lock là PostgreSQL chứ không phải Redis.

| Tiêu chí | Advisory transaction lock trong UC11-01 | Lock service riêng như Redis/etcd |
|---|---|---|
| Nơi giữ lock | PostgreSQL lock manager; lock hiện thời quan sát qua `pg_locks`, không lưu thành row ứng dụng. | Dịch vụ ngoài DB, ví dụ key/lease trong Redis hoặc etcd. |
| Phạm vi phối hợp | Các app instance kết nối đến cùng database; PostgreSQL advisory lock là database-local. | Các process/DB có thể phối hợp qua cùng lock service, nếu thiết kế/config cùng dùng service đó. |
| Hết hạn | Transaction-level tự nhả khi commit/rollback hoặc transaction/session kết thúc; không cần TTL do app gia hạn. | Thường dùng lease/TTL; client cần quản lý gia hạn, timeout và chủ cũ hoạt động lại. |
| Rủi ro thiết kế | Mọi writer liên quan phải dùng cùng DB/key convention; giữ transaction quá lâu làm tăng tranh chấp DB. | Mất lease, network partition, process cũ tiếp tục chạy; hệ thống thường cần fencing token hoặc kiểm tra ownership. |
| Có trong đường giữ chỗ này? | **Có**: hai advisory xact lock và row locks. | Không thấy Redis/etcd lock được `CreateHoldHandler` gọi. `MemoryKeyedLockProvider` được đăng ký nhưng không thay thế lock PostgreSQL trong đường này. |

Tham chiếu về PostgreSQL lock lifetime và phạm vi database: [PostgreSQL Explicit Locking](https://www.postgresql.org/docs/current/explicit-locking.html#ADVISORY-LOCKS) · [PostgreSQL `pg_locks`](https://www.postgresql.org/docs/current/view-pg-locks.html). Ví dụ Redis chính thức cho thấy mô hình khác dùng lock validity time/TTL; tài liệu Redis cũng nêu fencing token và giới hạn khi network partition, nên lock service riêng cần thiết kế expiry/ownership cẩn thận: [Redis Distributed Locks](https://redis.io/docs/latest/develop/clients/patterns/distributed-locks/).

## 6. Dữ liệu được đọc/ghi và chuyển trạng thái

| Dữ liệu | Đọc/ghi | Phạm vi / mục đích |
|---|---|---|
| `booking_idempotency_records` | Raw SQL qua Npgsql: lookup, insert `Processing`, cập nhật `Completed`, xóa record hết retention. | Khóa theo scope, actor và key hash; fingerprint, resourceId, response status, created/expires. |
| `holds`, `hold_items` | Booking EF Core ghi mới; raw query đọc actor/show usage và replay deadline; GET đọc theo `(Id, ActorId)`. | `Hold` gắn actor + show + status + expiry; Items phân biệt seat với GA bucket. |
| `inventory_units` | Raw SQL conditional update. | Lọc đúng show + inventory unit; đặt `Held`, active hold, expiry, tăng version. |
| `inventory_buckets` | Raw SQL CTE cập nhật `HeldQuantity`, version và capacity. | Lọc bucket + show; capacity không vượt sellable stock trừ sold/held. |
| `inventory_bucket_holds` | Raw SQL CTE tạo/release reservation rows. | Theo bucket/hold/quantity/expires; `Released` để sweep và reclaim đúng số lượng. |
| Catalog show/ticket type | Đọc qua Catalog reader/checker; không enlist vào transaction Booking/Inventory. | Xác nhận khả năng bán và min/max tại thời điểm `dbNow`. |
| `orders` | Đọc trong usage aggregate. | PendingPayment còn hạn và Paid được cộng vào mức sử dụng của actor/show; UC11-01 không tạo order. |

| Đối tượng | Trạng thái trước | Sự kiện trong UC11-01 | Trạng thái sau / nơi lưu |
|---|---|---|---|
| Seat inventory | `Available`, hoặc `Held` đã hết hạn | Conditional update thành công | `Held`, `ActiveHoldId = HoldId`, `HoldExpiresAt = dbNow + 15m`, version tăng. |
| GA bucket | `HeldQuantity` hiện tại và reservation có thể còn hiệu lực/hết hạn | Claim reservation hết hạn, trừ quantity cũ, cộng quantity mới | `HeldQuantity` cập nhật; row reservation cũ `Released = true`; insert row mới chưa release. |
| Hold | Chưa có row | Lưu sau reserve thành công | `Active`, có `ShowId`, `ActorId`, `ExpiresAt`, Items. |
| Idempotency record | Chưa có hoặc đã hết retention | Acquire rồi complete trong cùng transaction | `Processing` → `Completed`, có `ResourceId = HoldId`, expiry record 24h. Nếu rollback thì record mới cũng rollback. |
| Order / payment / ticket | Chưa được tạo bởi UC này | Không có thao tác tạo order hoặc gọi payment provider trong handler | Không đổi trong UC11-01; các luồng sau xử lý riêng. |

## 7. Nhánh lỗi và ý nghĩa cho client

| Điều kiện | Kết quả trong handler/API | Dữ liệu đã ghi? |
|---|---|---|
| Chưa đăng nhập/không có actor | HTTP 401 Unauthorized. | Chưa mở transaction. |
| Body JSON, show, ID, GA quantity hoặc key không hợp lệ | HTTP 400 Validation error; endpoint trả lỗi trước handler. | Chưa mở transaction. |
| Ghế lặp trong cùng payload | HTTP 400 `DUPLICATE_SEAT_IN_REQUEST`. Guard chạy trước transaction và trước idempotency. | Không có ghi DB. |
| Cùng key, payload khác | HTTP 409 `IDEMPOTENCY_KEY_REUSED`; không thực hiện reserve mới. | Transaction đọc bị rollback; không tạo Hold. |
| Cùng key đang chạy | HTTP 409 `CONCURRENT_MODIFICATION`; `BookingProblem` thêm `Retry-After: 1`. | Request hiện tại rollback; request đang giữ lock tiếp tục độc lập. |
| Cùng key + fingerprint, đã Completed | Replay cùng HoldId/ExpiresAt cũ, HTTP 200. | Không reserve lại, không gia hạn. |
| Actor đã có hold active/pending order | HTTP 409 `ACTIVE_HOLD_EXISTS` hoặc `PENDING_ORDER_EXISTS`; endpoint có thể kèm IDs hiện có. | Transaction rollback. |
| Tổng ticket vượt giới hạn | HTTP 400 `ORDER_QUANTITY_OUT_OF_RANGE`. | Transaction rollback. |
| Show/ticket type không còn bán | HTTP 409 `TICKET_TYPE_NOT_ACTIVE`. | Transaction rollback. |
| Seat không khả dụng / không thuộc show | HTTP 409 `INVENTORY_UNAVAILABLE`; nếu một seat trong nhiều seat không giữ được, rollback cả lô. | Không giữ lại một phần. |
| GA capacity không đủ | HTTP 409 `INVENTORY_UNAVAILABLE`; transaction rollback. | Không giữ reservation mới; CTE chỉ giải phóng expired rows nếu update bucket thành công. |
| Deadlock/serialization failure | Retry toàn bộ handler trong fresh scope tối đa ba lần; sau khi cạn retry thì exception đi lên. | Mỗi transaction thất bại bị rollback/dispose; không khẳng định kết quả runtime nếu chưa chạy. |
| Notification seat lỗi sau commit | Ghi warning, hold vẫn thành công; availability có thể cần đồng bộ lại. | Hold đã commit. |

Mã lỗi nghiệp vụ được map qua `BookingProblem.Result`; mapping HTTP nằm ở `BookingProblem.Map`, trong đó key reuse/concurrent modification/inventory unavailable là 409, duplicate seat/order quantity là 400; concurrent modification có header Retry-After 1 giây. [BookingProblem.cs:30](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Api/BookingProblem.cs#L30) · [BookingProblem.cs:86](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Api/BookingProblem.cs#L86) · [BookingProblem.cs:111](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Api/BookingProblem.cs#L111)

## 8. Đối chiếu sequence diagram với implementation

`TRACEABILITY.md` ghi UC11-01 có 165 messages và 15 participants, với các interface quan trọng được resolve sang `CatalogTicketTypeReader`, `CrossModuleUnitOfWork`, `InventoryReservationService`, `CatalogShowAccessibilityChecker`. [TRACEABILITY.md:5674](F:/Learn/ticketing-platform/docs/diagrams/sequence/TRACEABILITY.md#L5674) · [TRACEABILITY.md:5680](F:/Learn/ticketing-platform/docs/diagrams/sequence/TRACEABILITY.md#L5680)

| Nhóm bước trong sequence | Implementation thực tế | Đối chiếu |
|---|---|---|
| Buyer chọn vé trên `EventDetailPage` | UI dựng payload, tạo/tái dùng key và gọi `bookingApi.createHold`. | UI là điểm khởi phát hành vi người dùng; backend entry point thực sự là HTTP POST. |
| Authorization + `BookingPublicEndpoints` | Endpoint group yêu cầu auth và write rate limit; actor lấy từ context; key/body được validate. | Khớp. Rate limit là kiểm soát tần suất request, không phải inventory lock. |
| `PostgresTransactionRetry` | Retry wrapper tạo scope/handler mới cho cả transaction khi gặp deadlock/serialization failure. | Sequence có thể giản lược vòng retry; đây là wrapper thật trước handler. |
| `CreateHoldHandler` | Validate/normalize, idempotency, actor/show usage, sellability, reserve inventory, lưu Hold và complete record. | Đây là orchestration chính; các nhánh replay/conflict/error không chạy hết các participant phía sau. |
| `CrossModuleUnitOfWork` + PostgreSQL | Một connection/transaction chung cho Booking và Inventory; raw Npgsql lẫn EF Core đều dùng transaction này. | Không nên hiểu diagram thành mỗi module commit riêng. Catalog reader không enlist cùng transaction. |
| `BookingIdempotencyStore` | Raw SQL; advisory lock + record trong `booking_idempotency_records`. | Khớp về chức năng; chi tiết hash/fingerprint và 24h cần đọc source. |
| `InventoryReservationService` | Raw SQL seat conditional UPDATE; GA CTE claim/release/insert; lock hàng do PostgreSQL giữ. | Khớp về reserve; seat notify post-commit, còn GA `pg_notify` nằm trong transaction nhưng chỉ giao sau commit. |
| `CreateHoldResult` / `DbSet` / PostgreSQL và EF/Npgsql | Result là DTO/record trả về; `DbSet` là API của EF context; PostgreSQL, Npgsql và EF là tech/runtime boundary. | Các tên này không phải service độc lập hay actor nghiệp vụ. Diagram gộp implementation để dễ nhìn; không phải mọi participant đều là process riêng. |
| Response | Endpoint trả 201 mới / 200 replay; client có thể GET hold hiện tại. | Khớp; replay response không đồng nghĩa hold vẫn còn hạn. |
| PayPal / tạo order | Không xuất hiện trong handler CreateHold. | Nếu biểu diễn ở sequence UC11-01 như side effect trực tiếp thì cần tách sang use case order/payment kế tiếp. |

## 9. Ví dụ xuyên suốt và cách tự kiểm chứng

Ví dụ dưới đây dùng ID giả, không phải dữ liệu môi trường:

```http
POST <BASE_URL>/api/booking/holds
Authorization: Bearer <ACCESS_TOKEN>
Idempotency-Key: <UUID-CHO-THAO-TAC-TAO-HOLD>
Content-Type: application/json

{
  "showId": "<SHOW_ID>",
  "seats": [{ "inventoryUnitId": "<INVENTORY_UNIT_ID>" }],
  "gaItems": [{ "bucketId": "<BUCKET_ID>", "quantity": 2 }]
}
```

1. Server lấy actor từ token/context; client không gửi actor ID.
2. Server canonicalize `ShowId + seat + GA quantity`; hash key; bắt đầu transaction.
3. Nếu key mới: chiếm key lock, actor/show lock; kiểm tra giới hạn, show/ticket type; giữ seat và GA; lưu hold + record; commit.
4. Response mới: HTTP 201, `HoldId`, `ExpiresAt`, `ServerTime`. Client retry cùng payload/key nhận HTTP 200 và HoldId/expiry cũ.
5. Nếu muốn đổi ghế/show/GA quantity, client dùng key mới. Cùng key mà đổi nội dung trả conflict. Khác key nhưng actor đã có hold active vẫn có thể bị `ACTIVE_HOLD_EXISTS`.
6. Nếu retry sau 16 phút nhưng trong thời gian retention 24h, replay vẫn có thể trả hold hết hạn. Đọc `GET <BASE_URL>/api/booking/holds/<HOLD_ID>` để kiểm tra `Status`, `EffectiveStatus` và `ExpiresAt` hiện tại.

Các test liên quan có sẵn trong source nhưng **chưa được chạy trong lần rà soát này**:

- Cùng idempotency key replay cùng Hold: [CreateHoldHandlerTests.cs:404](F:/Learn/ticketing-platform/production/tests/Ticketing.InventoryBooking.Tests/CreateHoldHandlerTests.cs#L404).
- Cùng key nhưng fingerprint khác: [CreateHoldHandlerTests.cs:465](F:/Learn/ticketing-platform/production/tests/Ticketing.InventoryBooking.Tests/CreateHoldHandlerTests.cs#L465).
- Hai request đồng thời cùng key: [CreateHoldHandlerTests.cs:516](F:/Learn/ticketing-platform/production/tests/Ticketing.InventoryBooking.Tests/CreateHoldHandlerTests.cs#L516).
- Nhiều seat nhưng một ghế unavailable phải không giữ ghế nào: [InventoryReservationServiceTests.cs:121](F:/Learn/ticketing-platform/production/tests/Ticketing.InventoryBooking.Tests/InventoryReservationServiceTests.cs#L121).
- Frontend key behavior: [checkoutFlow.test.ts:182](F:/Learn/ticketing-platform/production/frontend/src/checkout/checkoutFlow.test.ts#L182).

## 10. Quy tắc cần nhớ và điểm còn cần kiểm chứng

1. `InventoryUnitId` = seat inventory row trong một show; `SeatDefinitionId` = ghế cấu hình; `TicketTypeId` = hạng vé; `BucketId` = tồn kho GA; `ShowId` = suất diễn.
2. Idempotency key trả lời “đây có phải lần retry của cùng một thao tác không”; fingerprint trả lời “payload có còn giống thao tác đã gắn key không”.
3. Trong FE, key chỉ sống trong component; giống request giữ key, request đổi tạo key mới, remount/reload thường sinh key mới. Timeout chưa chứng minh lần trước thất bại.
4. Hold sống 15 phút; record idempotency sống 24 giờ. Replay không gia hạn hold. Hãy GET resource để biết trạng thái hiện tại.
5. Luồng giữ chỗ dùng hai advisory transaction locks (key và actor/show), cộng row locks trên inventory; lock nằm trong PostgreSQL lock manager, không phải record khóa bền vững trong app table.
6. Booking, HoldItems, inventory changes và idempotency completion được commit/rollback chung; Catalog checks là reads riêng, không enlist trong transaction đó.
7. Hold không đồng nghĩa order hoặc payment thành công. UC11-01 không gọi PayPal và không phát hành ticket.

**Chưa được xác minh runtime:** hành vi chính xác dưới tải concurrent trên provider/cấu hình đang chạy; listener/realtime delivery; trạng thái sau khi worker hết hạn xử lý; dữ liệu GA sai mapping ở nhánh batch validation; các migration đã áp dụng ở môi trường đích. Để xác nhận, cần chạy đúng test suite PostgreSQL theo `scripts/test.ps1` và kiểm tra deployment/config/database tương ứng; tài liệu này không tuyên bố các bước đó đã được thực hiện.
