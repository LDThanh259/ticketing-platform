# Đặc tả backend — Nhóm 11: Giữ chỗ, báo giá và tạo đơn

Tài liệu thuộc gói đặc tả use case cốt lõi của báo cáo ĐATN. Danh mục UC chuẩn:
[10-core-usecase-catalog.md](../10-core-usecase-catalog.md). Chỉ dùng sequence có sẵn, không vẽ lại.

Phạm vi: 4 UC cốt lõi của nhóm 11 theo catalog đã đóng băng — giữ chỗ (UC11-01), báo giá (UC11-03),
tạo đơn (UC11-05) và bước nhập thông tin/chấp thuận điều khoản nằm trong luồng tạo đơn (UC11-10).
Việc tra cứu trạng thái đơn được xem là bước đọc lại của UC11-03 và UC11-05 nên không đặc tả riêng.

Toàn bộ nhóm dùng chung: `MapGroup("/api/booking").RequireAuthorization()`, actor lấy từ
`ICurrentUserContext` (body **không bao giờ** mang actor), rate limit theo `BookingRateLimitPolicies`
(Write cho route ghi, Read cho route đọc), và `PostgresTransactionRetry.ExecuteInFreshScopeAsync`
cho các handler ghi.

## Sơ đồ use case của nhóm

![Use case diagram nhóm 11 — Giữ chỗ và đặt đơn](uc-11-1-giu-chon-dat-don.png)

*Nguồn: trang `11.1 · Giữ chỗ và đặt đơn` (trang 17/42) trong [uc-full-he-thong.drawio](../../diagrams/usecase/uc-full-he-thong.drawio).*

---

## UC11-01 — Giữ chỗ ghế / vé GA

### 1. Tóm tắt chức năng

Use case cho phép người mua vé giữ tạm thời một tập ghế đã chọn hoặc một số lượng vé không đánh số của một suất diễn. Hệ thống mở một transaction dùng chung cho cả module Inventory và Booking, kiểm tra điều kiện bán, giữ ghế và giữ sức chứa GA theo kiểu all-or-nothing, rồi ghi bản ghi hold cùng bản ghi idempotency trong cùng transaction đó. Thời hạn giữ mặc định 15 phút; request dùng lại đúng `Idempotency-Key` sẽ nhận lại hold cũ thay vì tạo hold mới.

### 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC11-01 |
| Tên | Giữ chỗ ghế / vé GA |
| Mô tả | Giữ tạm thời ghế hoặc sức chứa vé không đánh số của một suất diễn trong thời hạn mặc định, có kiểm tra trùng idempotency, giới hạn số vé và điều kiện bán. |
| Tác nhân | Người mua vé |
| Mức độ ưu tiên | Cao |
| Tiền điều kiện | Người dùng đã đăng nhập. Suất diễn tồn tại, trạng thái `Scheduled`/`Ongoing`, sự kiện mẹ `Published`. Hạng vé tương ứng còn trong thời gian bán. |
| Hậu điều kiện | Tạo mới bản ghi `holds` + `hold_items`; ghế chuyển sang `Held` kèm `HoldExpiresAt`; bucket GA tăng `HeldQuantity` và sinh `inventory_bucket_holds`. Mọi thay đổi nằm trong một transaction. |
| Luồng chính | 1. Client gửi `POST /api/booking/holds` kèm header `Idempotency-Key` (1..255 ký tự).<br>2. Endpoint kiểm tra actor, độ dài idempotency key, JSON hợp lệ, `showId` khác rỗng.<br>3. Chặn request không có ghế và không có GA.<br>4. Chặn `quantity <= 0` và UUID rỗng.<br>5. Handler: từ chối trùng `inventoryUnitId` trong cùng request.<br>6. Gộp các dòng GA cùng `BucketId` (cộng dồn số lượng), sắp theo `BucketId`.<br>7. Máy chủ tự tính fingerprint từ `scope`, `showId`, danh sách ghế đã sắp và danh sách bucket×số lượng.<br>8. Mở transaction (`dbNow` lấy từ database), enlist `BookingDbContext`.<br>9. Kiểm tra idempotency theo `(scope="holds:create", actorId, keyHash)`.<br>10. Chặn tổng số vé vượt `MaxTicketsPerActorPerShow = 10`.<br>11. Khoá advisory theo `(actor, show)` rồi đọc mức sử dụng hiện tại; chặn nếu đã có hold còn hiệu lực hoặc đã có đơn chờ thanh toán.<br>12. Kiểm tra `IsSubscribableAsync` của suất diễn.<br>13. Map ghế → `TicketTypeId` và bucket → `TicketTypeId`; chặn nếu ghế không thuộc suất diễn.<br>14. Kiểm tra từng hạng vé còn bán tại `dbNow` và số lượng nằm trong `[MinPerOrder, MaxPerOrder]`.<br>15. Tính `expiresAt = dbNow + 15 phút`.<br>16. Giữ ghế all-or-nothing; thất bại → rollback toàn bộ.<br>17. Giữ sức chứa GA theo từng bucket; thất bại → rollback.<br>18. Ghi `Hold` + `HoldItem` (ghế có `SelectionOrdinal` theo thứ tự khách chọn).<br>19. Chuyển bản ghi idempotency sang `Completed` cùng transaction.<br>20. Commit.<br>21. Sau commit, gửi thông báo realtime kiểu best-effort (ngoài transaction, lỗi chỉ ghi log).<br>22. Trả `201 Created` kèm `Location`, hoặc `200 OK` nếu là idempotent replay. |
| Luồng thay thế | A1. Cùng `Idempotency-Key`, cùng nội dung, đã `Completed`: trả lại `holdId` và `expiresAt` thật của hold (200).<br>A2. Cùng key nhưng nội dung khác: từ chối `IdempotencyKeyReused`.<br>A3. Cùng key đang được xử lý: từ chối `ConcurrentModification` kèm gợi ý thử lại.<br>A4. GA nhiều dòng cùng bucket: gộp lại rồi mới giữ, một lần cho mỗi bucket.<br>A5. Giữ ghế thành công nhưng giữ GA thất bại: rollback toàn bộ, không giữ sót ghế.<br>A6. Giữ GA thất bại với `Retryable = true`: trả `ConcurrentModification` để client thử lại cùng key.<br>A7. Đã có đơn `PendingPayment` còn hạn cho suất diễn này: trả `PendingOrderExists` kèm `existingOrderId`/`existingOrderHoldId`. |
| Luồng ngoại lệ | E1. Thiếu/không hợp lệ `Idempotency-Key` → 400.<br>E2. Body không phải JSON hợp lệ, `showId` rỗng, không có ghế/GA, `quantity <= 0`, UUID rỗng → 400.<br>E3. Trùng ghế trong request → `DuplicateSeatInRequest`.<br>E4. Vượt 10 vé hoặc vượt `MaxPerOrder`/`MinPerOrder` → `OrderQuantityOutOfRange`.<br>E5. Suất diễn không đủ điều kiện hoặc hạng vé đã đóng bán → `TicketTypeNotActive`.<br>E6. Ghế không có trong tồn kho của suất diễn, hoặc hết ghế/sức chứa → `InventoryUnavailable`.<br>E7. Chưa đăng nhập → 401.<br>E8. Deadlock/serialization failure: retry tối đa 3 lần trong scope mới rồi ném ra ngoài. |
| Quy tắc nghiệp vụ | R1. Hold mặc định sống 15 phút kể từ `dbNow`, không gia hạn khi đọc.<br>R2. Một actor chỉ được 1 hold còn hiệu lực cho mỗi suất diễn.<br>R3. Tổng số vé (đang giữ + đơn `PendingPayment` còn hạn + đơn `Paid`) của một actor cho một suất diễn không vượt 10.<br>R4. Idempotency theo `(scope, actorId, hash(key))`, giữ 24 giờ; bản ghi không bao giờ commit ở trạng thái `Processing`.<br>R5. Fingerprint do máy chủ chuẩn hoá: thứ tự ghế và thứ tự bucket không ảnh hưởng kết quả.<br>R6. Ghế và GA là hai đường all-or-nothing; không có trạng thái giữ một phần.<br>R7. Mọi thay đổi tồn kho và hold nằm trong cùng một transaction với bản ghi idempotency.<br>R8. Thông báo realtime chỉ gửi sau commit và không được biến request thành lỗi. |
| Yêu cầu phi chức năng | P1. Rate limit `Write` theo actor và theo IP; request phải vượt cả hai ngân sách.<br>P2. Ghế được ghi `SelectionOrdinal` theo đúng thứ tự khách chọn — nguồn duy nhất để gán ghế cho vé về sau; không sắp xếp theo id.<br>P3. Bản ghi idempotency quá 24 giờ bị xoá ngay trong transaction rồi coi như key chưa dùng.<br>P4. Không gọi payment gateway trong use case này. |

### 3. Sequence diagram

Người mua vé gửi `POST /api/booking/holds` kèm header `Idempotency-Key`; `CreateHoldHandler` mở
transaction dùng chung cho Inventory và Booking rồi tra bản ghi idempotency theo
`Scope = 'holds:create'`, `ActorId`, `KeyHash`. Bản ghi `Completed` còn `ResourceId` làm luồng trả lại
hold cũ với `200 OK`, bản ghi `Processing` bị từ chối bằng `ConcurrentModification`. Ở nhánh chính,
handler lấy advisory lock `(actor, show)` để đọc mức sử dụng, kiểm tra điều kiện bán, rồi giữ ghế và giữ
sức chứa GA theo từng bucket; mọi thất bại đều rollback toàn bộ transaction. Sau commit, `holds` và
`hold_items` đã ghi, bản ghi idempotency chuyển `Completed`, thông báo realtime chỉ gửi ngoài
transaction.

![Sequence UC11-01 — Giữ chỗ ghế / vé GA](../../diagrams/sequence/by-usecase/seq-UC11-01.png)

*File nguồn: [seq-UC11-01.drawio](../../diagrams/sequence/by-usecase/seq-UC11-01.drawio) — 165 message.*

### 4. Dữ liệu sử dụng

UC11-01 ghi vào ba bảng, đọc thêm tồn kho. **`holds`** lưu một dòng cho mỗi lần giữ chỗ
thành công: `Id` là PK, `ShowId` và `ActorId` đều `NOT NULL` và có index riêng (`IX_holds_ShowId`,
`IX_holds_ActorId_ShowId`), `Status` `varchar(32)` `NOT NULL` nhận giá trị `Active` khi tạo,
`ExpiresAt` `timestamptz` `NOT NULL` với index partial `IX_holds_ExpiresAt`, `IdempotencyKey`
`varchar(255)` cho phép `NULL`, `CreatedAt` `NOT NULL`; index partial
`IX_holds_ActorId_ShowId_ExpiresAt` trên điều kiện `Status = 'Active'` phục vụ truy vấn mức sử dụng.
**`hold_items`** lưu từng dòng ghế hoặc GA: `Id` là PK, `HoldId` `NOT NULL` với FK thật tới
`holds(Id)` và `ON DELETE CASCADE`, `InventoryUnitId` hoặc `BucketId` là hai khoá đích tuỳ chọn,
`Quantity` `integer` `NOT NULL`, `SelectionOrdinal` `integer` cho phép `NULL` và ghi thứ tự khách
chọn ghế. CHECK `chk_hold_item_target` buộc đúng một trong `InventoryUnitId`/`BucketId` khác `NULL`;
UNIQUE `IX_hold_items_HoldId_SelectionOrdinal` (partial khi `SelectionOrdinal IS NOT NULL`) và UNIQUE
`IX_hold_items_HoldId_BucketId` (partial khi `BucketId IS NOT NULL`) chống trùng ghế và trùng bucket
trong cùng một hold.
**`booking_idempotency_records`** ghi một bản ghi cho mỗi lần thử: `Id` là PK, `Scope`
`varchar(100)` `NOT NULL` nhận `holds:create`, `ActorId` `NOT NULL`, `KeyHash` `varchar(64)`
`NOT NULL` chứa SHA-256 dạng hex của idempotency key, `RequestFingerprint` `varchar(128)` `NOT NULL`,
`Status` `varchar(32)` `NOT NULL` đi từ `Processing` tới `Completed`, `ResourceId` và
`ResponseStatus` cho phép `NULL` (`holdId` và `201`), `CreatedAt` cùng `ExpiresAt`
`NOT NULL` với `ExpiresAt = CreatedAt + 24 giờ`; UNIQUE
`IX_booking_idempotency_records_Scope_ActorId_KeyHash` trên `(Scope, ActorId, KeyHash)` bảo đảm mỗi
key chỉ có một bản ghi, index `IX_booking_idempotency_records_ExpiresAt` phục vụ dọn bản ghi hết hạn, và
không bản ghi nào được commit ở trạng thái `Processing`.
**`inventory_units`**, **`inventory_buckets`** và **`inventory_bucket_holds`** bị ghi trong cùng
transaction (giữ ghế, tăng `HeldQuantity`, sinh bản ghi giữ chỗ GA); cấu trúc cột đã nêu ở
UC07-03 nên không lặp lại. Quan hệ: chỉ `hold_items.HoldId → holds.Id` là FK thật; `holds.ShowId`,
`hold_items.InventoryUnitId` và `hold_items.BucketId` là tham chiếu mềm, tính toàn vẹn do tầng ứng dụng
bảo đảm.

### 5. API và phân quyền

UC11-01 chỉ có một endpoint duy nhất là `POST /api/booking/holds`, do
`BookingPublicEndpoints.CreateHoldAsync` tiếp nhận rồi chuyển cho `CreateHoldHandler.HandleAsync`,
chạy qua `PostgresTransactionRetry.ExecuteInFreshScopeAsync` với operation `booking.create_hold`.
Endpoint nằm trong nhóm `MapGroup("/api/booking").RequireAuthorization()` nên đòi hỏi đăng nhập
— `ICurrentUserContext` không có `UserId` thì trả `401` — và bị `RequireRateLimiting` với
`BookingRateLimitPolicies.Write` giới hạn theo cả actor và IP, request phải vượt cả hai ngân sách.
Actor không bao giờ đọc từ body. Header `Idempotency-Key` bắt buộc dài 1..255 ký tự; body gồm
`showId`, `seats[].inventoryUnitId` và `gaItems[].bucketId` kèm `gaItems[].quantity`.

Cơ chế chống lặp dựa trên `pg_try_advisory_xact_lock` với khoá `holds:create:{actorId}:{keyHash}`
(thử, không chờ) kết hợp UNIQUE `(Scope, ActorId, KeyHash)`: bản ghi `Completed` còn `ResourceId` cho
phép trả `200 OK` với `holdId` và `expiresAt`, khác fingerprint trả `IdempotencyKeyReused`, bản ghi
`Processing` trả `ConcurrentModification`, bản ghi quá 24 giờ bị xoá rồi coi như key
chưa dùng. Trước khi giữ chỗ, handler còn lấy `pg_advisory_xact_lock` theo
`booking-hold:{actorId:N}:{showId:N}` để đọc mức sử dụng; use case không dùng `FOR UPDATE` vì hold
chưa tồn tại nên chưa có dòng nào để khoá. Lỗi gồm `400` (idempotency key sai, JSON sai, `showId`
rỗng, thiếu cả ghế và GA, `quantity <= 0`, UUID rỗng), `401`, và theo `BookingErrorCode` là
`DuplicateSeatInRequest`, `IdempotencyKeyReused`, `ConcurrentModification`, `OrderQuantityOutOfRange`,
`ActiveHoldExists`, `PendingOrderExists`, `TicketTypeNotActive`, `InventoryUnavailable`. Thành công
trả `201 Created` kèm `Location: /api/booking/holds/{holdId}`; `40P01` và `40001` được retry tối đa
3 lần ở scope mới, mọi nhánh lỗi đều rollback.

---

## UC11-03 — Xem báo giá, phí và tổng tiền máy chủ

### 1. Tóm tắt chức năng

Use case cho phép người mua vé xem lại báo giá do máy chủ tính cho một hold đang còn hiệu lực, gồm tạm tính vé, phí nền tảng, VAT trên phí và tổng tiền phải trả. Giá và phí được tính lại từ Catalog và FeePolicy tại thời điểm đọc, không lấy từ client; hold đã hết hạn, đã có đơn, hoặc suất diễn không còn bán đều bị từ chối như nhau để không lộ sự tồn tại. Thao tác chỉ đọc.

### 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC11-03 |
| Tên | Xem báo giá, phí và tổng tiền máy chủ |
| Mô tả | Tính lại và trả về tạm tính vé, phí nền tảng, VAT trên phí, tổng tiền, tiền tệ, bên chịu phí và phiên bản chính sách phí cho một hold của chính actor. |
| Tác nhân | Người mua vé |
| Mức độ ưu tiên | Cao |
| Tiền điều kiện | Người dùng đã đăng nhập và sở hữu hold. Hold còn ở trạng thái `Active` và chưa quá `ExpiresAt`. Chưa có đơn nào cho hold. |
| Hậu điều kiện | Trả về `FeeQuoteResponse`. Không ghi dữ liệu. |
| Luồng chính | 1. Client gửi `GET /api/booking/holds/{id}/quote`.<br>2. Endpoint kiểm tra actor; không có → 401.<br>3. Đọc hold kèm items theo `Id` và `ActorId`.<br>4. Không có hold, hold không `Active`, hoặc đã quá hạn → cùng một lỗi `HoldNotOwned` (endpoint map thành 404).<br>5. Đã tồn tại đơn cho hold → `OrderAlreadyCreated`.<br>6. Kiểm tra `IsSubscribableAsync` của suất diễn.<br>7. Tính giá: đọc metadata ghế/bucket, gộp số lượng theo `TicketTypeId`, đọc giá hiện hành từ Catalog.<br>8. Chụp `MapVersionId` của suất diễn và section cho từng ghế được giữ.<br>9. Lấy chính sách phí đang hiệu lực cho tiền tệ đó.<br>10. Tính phí, VAT, tổng tiền và phần organizer phải trả.<br>11. Trả `200 OK` với `FeeQuoteResponse`. |
| Luồng thay thế | A1. Hold hết hạn hoặc bị huỷ: trả `HoldNotOwned` → 404, không tiết lộ trạng thái.<br>A2. Đã có đơn: `OrderAlreadyCreated`.<br>A3. Hạng vé trong hold không còn bán tại thời điểm đọc: `TicketTypeNotActive`.<br>A4. `ticketSubtotalMinor = 0`: trả phí 0, VAT 0, tổng 0 mà không tính phần trăm.<br>A5. `MinPerOrder` chưa áp dụng ở bước này — min/max đã kiểm khi giữ chỗ (UC11-01). |
| Luồng ngoại lệ | E1. Chưa đăng nhập → 401.<br>E2. Không sở hữu hold / hold hết hạn → 404 (`HoldNotOwned`).<br>E3. Đã có đơn → `OrderAlreadyCreated`.<br>E4. Không tìm thấy hạng vé hoặc giá âm → `TicketTypeNotFound`.<br>E5. Hạng vé đã đóng bán → `TicketTypeNotActive`.<br>E6. Các hạng vé trong hold khác tiền tệ hoặc tiền tệ không được hỗ trợ → `CurrencyMismatch`.<br>E7. Hold cũ thiếu `SelectionOrdinal` ở dòng ghế → `InventoryUnavailable`.<br>E8. Suất diễn không còn `MapVersionId`, hoặc hạng vé ghế không có `SeatMapSectionId` → `InventoryUnavailable`.<br>E9. Không có chính sách phí hiệu lực cho tiền tệ → `FeePolicyUnavailable`.<br>E10. Phần organizer phải trả âm → `FeeExceedsTicketSubtotal`. |
| Quy tắc nghiệp vụ | R1. Giá luôn do máy chủ tính; `acceptedTotal` của client chỉ dùng để so ở bước tạo đơn, không tham gia tính.<br>R2. Một đơn chỉ có một tiền tệ; lệch tiền tệ giữa các hạng vé là lỗi, không tự chọn.<br>R3. `amountMinor` là số nguyên theo minor unit của chính tiền tệ đó (VND 0 chữ số; tiền tệ 2 chữ số nhân 100), do `CurrencyCatalog` quyết định.<br>R4. Phí: `Percentage` = subtotal×rate/100; `FixedPerOrder` = phí cố định; `Combined` = tổng hai loại.<br>R5. Làm tròn theo `RoundingMode` (`HalfUp` → `AwayFromZero`, ngược lại `ToEven`), sau đó kẹp vào `[MinimumFeeMinor, MaximumFeeMinor]` nếu có.<br>R6. VAT chỉ tính khi `VatEnabled = true`, bằng `Round(baseFee × VatRate / 100)`.<br>R7. `buyerTotal = (FeeBearer == Organizer) ? subtotal : subtotal + fee` — cấu hình hiện tại chỉ hỗ trợ `Organizer`.<br>R8. `organizerPayable = subtotal − fee`; âm thì từ chối checkout.<br>R9. Báo giá không được gia hạn hold và không được tạo đơn. |
| Yêu cầu phi chức năng | P1. Rate limit `Read` (ngưỡng cao hơn `Write`).<br>P2. Truy vấn đọc dùng `AsNoTracking`.<br>P3. `dbNow` lấy từ `SELECT NOW()` để khớp mốc mà hold đã dùng khi tạo. |

### 3. Sequence diagram

Người mua vé gửi `GET /api/booking/holds/{id}/quote`; endpoint `GetQuoteAsync` chuyển sang
`CreateOrderHandler.GetQuoteAsync` rồi `PriceAsync`. Truy vấn đọc `holds` theo `Id` và `ActorId`,
kiểm tra `Status = Active` cùng `ExpiresAt > dbNow`, rồi tra `orders` theo `HoldId`; cả ba trường hợp
không tồn tại, không `Active` và quá hạn đều trả `HoldNotOwned` (404). Khi `IsSubscribableAsync` cho
biết suất diễn còn bán, `PriceAsync` gộp số lượng theo `TicketTypeId`, đọc giá hiện hành từ Catalog,
chụp `MapVersionId` và `SeatMapSectionId`, lấy chính sách phí hiệu lực rồi gọi
`FeePolicyCalculator.Calculate` để tính phí, VAT và tổng tiền. `FeeQuoteResponse` trả về qua `200 OK`;
use case chỉ đọc, dùng `AsNoTracking` và lấy `dbNow` từ `SELECT NOW()`.

![Sequence UC11-03 — Xem báo giá, phí và tổng tiền máy chủ](../../diagrams/sequence/by-usecase/seq-UC11-03.png)

*File nguồn: [seq-UC11-03.drawio](../../diagrams/sequence/by-usecase/seq-UC11-03.drawio) — 97 message.*

### 4. Dữ liệu sử dụng

UC11-03 là use case chỉ đọc. **`holds`** được đọc theo `(Id, ActorId)` với các cột `Id` (PK),
`ActorId` `NOT NULL` đóng vai owner scope, `Status` `varchar(32)` `NOT NULL` phải bằng `Active`,
`ExpiresAt` `NOT NULL` phải lớn hơn `dbNow` và `ShowId` `NOT NULL` dùng để kiểm tra điều kiện bán.
**`hold_items`** đọc kèm để dựng danh sách ghế/GA: `Id` là PK, `HoldId` `NOT NULL` với FK thật tới
`holds(Id)`, `InventoryUnitId` hoặc `BucketId` (mỗi dòng chỉ mang một khoá), `Quantity` `integer`
`NOT NULL`, `SelectionOrdinal` cho phép `NULL` — dòng ghế thiếu `SelectionOrdinal` thuộc hold tạo
trước migration nên bị từ chối bằng `InventoryUnavailable`. **`orders`** chỉ đọc `Id` (PK) và
`HoldId` (`NOT NULL`, UNIQUE `IX_orders_HoldId`) để phát hiện đơn đã tồn tại và trả
`OrderAlreadyCreated`. **`ticket_types`** cung cấp giá và tiền tệ hiện hành: `Id` (PK),
`SeatMapSectionId` buộc khác `NULL` với ghế, `Name` `varchar(200)` `NOT NULL`, `Price`
`numeric(18,2)` `NOT NULL` và phải `>= 0`, `Currency` `varchar(10)` `NOT NULL`, `Status`
`varchar(32)` `NOT NULL`, `SaleStartAt` và `SaleEndAt` `NOT NULL` là điều kiện `IsSellableAt`.
**`fee_policies`** cung cấp chính sách phí đang hiệu lực: `Id` (PK), `Version` `integer` UNIQUE
`IX_fee_policies_Version`, `Status` `varchar(16)` với UNIQUE partial `IX_fee_policies_Status` chỉ áp
dụng khi `Active`, `EffectiveFrom` và `EffectiveTo`, `FeeType` (`Percentage`/`FixedPerOrder`/
`Combined`), `PercentageRate` CHECK 0..100, `FixedPerOrderMinor` CHECK `>= 0`, `MinimumFeeMinor` và
`MaximumFeeMinor` CHECK `>= 0`, `VatEnabled` cùng `VatRate` CHECK 0..100, `RoundingMode` `NOT NULL`,
`CurrencyCodesJson` `NOT NULL` và `FeeBearer` (cấu hình hiện tại chỉ hỗ trợ `Organizer`).
**`shows`** và **`map_versions`** đọc qua contract `ICatalogShowMapReader` để lấy `MapVersionId`.
Quan hệ: `hold_items.HoldId → holds.Id`, `orders.HoldId → holds.Id` (FK thật, RESTRICT) và
`orders.FeePolicyId → fee_policies.Id` (FK thật, RESTRICT); `holds.ShowId`,
`hold_items.InventoryUnitId`, `hold_items.BucketId` và `ticket_types.SeatMapSectionId` là tham chiếu
mềm.

### 5. API và phân quyền

Use case chỉ có một endpoint `GET /api/booking/holds/{id}/quote`, do
`BookingPublicEndpoints.GetQuoteAsync` xử lý và chuyển cho `CreateOrderHandler.GetQuoteAsync` rồi
`PriceAsync`; tham số `id` lấy từ route. Endpoint nằm trong nhóm `/api/booking` nên kế thừa
`RequireAuthorization()` và `RequireRateLimiting` với `BookingRateLimitPolicies.Read` (ngưỡng cao hơn
`Write`); actor lấy từ `ICurrentUserContext`, owner scope nằm ngay trong điều kiện SQL chứ không lọc
sau khi đọc. Mã lỗi gồm `400` khi `id` không đúng GUID, `401` khi chưa đăng nhập, `404` với
`HoldNotOwned` cho cả ba trường hợp không sở hữu hold, hold không `Active` và hold đã quá hạn,
`OrderAlreadyCreated` khi đơn đã tồn tại, cùng `TicketTypeNotActive`, `TicketTypeNotFound`,
`CurrencyMismatch`, `InventoryUnavailable`, `FeePolicyUnavailable` và `FeeExceedsTicketSubtotal` theo
`BookingErrorCode` và được map sang `409`/`422`. Vì chỉ đọc, use case không dùng `Idempotency-Key`,
không mở transaction và không dùng khoá `FOR UPDATE`; truy vấn chạy `AsNoTracking`, mốc thời gian lấy
từ `SELECT NOW()` để khớp `dbNow` mà hold đã dùng khi tạo, và không có lệnh ghi nào.

---

## UC11-05 — Tạo đơn mua vé từ giữ chỗ

### 1. Tóm tắt chức năng

Use case chuyển một hold còn hiệu lực thành đơn hàng ở trạng thái `PendingPayment`, kèm ảnh chụp giá, chính sách phí, thông tin người mua và bằng chứng chấp thuận điều khoản. Hệ thống khoá hold theo owner bằng `FOR UPDATE`, tính lại giá từ Catalog, so với số tiền và phiên bản phí mà client đã chấp nhận, rồi ghi đơn cùng các dòng `order_items` và `order_item_seat_allocations` trong một transaction. Nếu giá lệch, hệ thống trả về giá máy chủ để client xác nhận lại thay vì âm thầm tạo đơn sai.

### 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC11-05 |
| Tên | Tạo đơn mua vé từ giữ chỗ |
| Mô tả | Tạo đơn `PendingPayment` từ một hold của chính actor, có kiểm tra idempotency, khoá hold, xác thực người mua/điều khoản, tính lại giá máy chủ và chụp snapshot ghế. |
| Tác nhân | Người mua vé |
| Mức độ ưu tiên | Cao |
| Tiền điều kiện | Người dùng đã đăng nhập và sở hữu hold. Hold `Active`, chưa quá `ExpiresAt`, chưa có đơn. Suất diễn còn bán. Hạng vé còn bán và thống nhất tiền tệ. Có chính sách phí hiệu lực. |
| Hậu điều kiện | Tạo mới `orders` (một dòng), `order_items` (mỗi `TicketTypeId` một dòng) và `order_item_seat_allocations` (mỗi ghế một dòng, có `TicketOrdinal`). Bản ghi idempotency chuyển `Completed`. |
| Luồng chính | 1. Client gửi `POST /api/booking/orders` kèm `Idempotency-Key` (1..255 ký tự).<br>2. Endpoint kiểm tra actor, idempotency key, JSON hợp lệ, `holdId` khác rỗng.<br>3. Trim 4 trường `buyer` và `termsVersion` ở tầng API.<br>4. Dựng `CreateOrderCommand` gồm `HoldId`, `BuyerSnapshot`, `TermsAccepted`, `AcceptedTotal`, `AcceptedFeePolicyVersion`, `AcceptedCurrency`.<br>5. Chạy handler qua retry trong scope mới.<br>6. Mở transaction (`dbNow` từ database), enlist `BookingDbContext`.<br>7. Kiểm tra idempotency theo scope `orders:create` với fingerprint riêng của luồng order.<br>8. Khoá hold bằng `SELECT ... FOR UPDATE` theo cả `Id` và `ActorId`.<br>9. Nạp hold kèm items; không có → `HoldNotOwned`.<br>10. Kiểm tra `ExpiresAt > dbNow` và `Status = Active`, chưa có đơn, suất diễn còn bán.<br>11. Xác thực người mua và điều khoản.<br>12. Tính lại giá máy chủ từ Catalog và FeePolicy.<br>13. So `BuyerTotalMinor`, `FeePolicyVersion`, `AcceptedCurrency` với giá trị client chấp nhận.<br>14. Ghi `Order` + `OrderItem` + `OrderItemSeatAllocation`; kiểm số allocation bằng `Quantity`.<br>15. Ghi idempotency `Completed` cùng transaction.<br>16. Commit.<br>17. Đọc lại đơn theo owner để trả về; không đọc được → `IdempotencyReplayUnavailable`.<br>18. Trả `201 Created` + `Location`, hoặc `200 OK` khi replay. |
| Luồng thay thế | A1. Cùng key, cùng nội dung, đã `Completed`: đọc lại đơn và trả 200.<br>A2. Cùng key nhưng khác nội dung → `IdempotencyKeyReused`.<br>A3. Cùng key đang xử lý → `ConcurrentModification`.<br>A4. Hai checkout đồng thời cùng hold: chỉ một thắng, bên thua nhận `OrderAlreadyCreated` do vi phạm unique `IX_orders_HoldId`.<br>A5. Giá lệch: trả `PriceChanged` kèm `amountMinor`, `currency`, `ticketSubtotalMinor`, `platformFeeMinor`, `vatOnFeeMinor`, `buyerTotalMinor`, `feeBearer`, `feePolicyVersion` của máy chủ.<br>A6. Hold thiếu `SelectionOrdinal` (hold tạo trước migration): từ chối thay vì đoán ghế.<br>A7. Ghế đã giữ không tra được section/map version: dừng tạo đơn, không phát vé thiếu snapshot.<br>A8. Số allocation lệch `Quantity`: rollback và trả `InventoryUnavailable`. |
| Luồng ngoại lệ | E1. Thiếu/không hợp lệ `Idempotency-Key` → 400.<br>E2. JSON sai, `holdId` rỗng → 400.<br>E3. Chưa đăng nhập → 401.<br>E4. Không sở hữu hold hoặc hold không tồn tại → `HoldNotOwned`.<br>E5. Hold quá hạn → `HoldExpired`; hold không `Active` → `HoldNotActive`.<br>E6. Đã có đơn cho hold → `OrderAlreadyCreated`.<br>E7. Suất diễn không còn bán → `TicketTypeNotActive`.<br>E8. Người mua/điều khoản không hợp lệ → `Validation` (xem UC11-10).<br>E9. Không tra được hạng vé, hết bán, lệch/không hỗ trợ tiền tệ → `TicketTypeNotFound` / `TicketTypeNotActive` / `CurrencyMismatch`.<br>E10. Không có chính sách phí → `FeePolicyUnavailable`; phần organizer âm → `FeeExceedsTicketSubtotal`.<br>E11. Deadlock/serialization failure: retry tối đa 3 lần trong scope mới. |
| Quy tắc nghiệp vụ | R1. Một hold chỉ tạo được một đơn — bảo đảm bằng UNIQUE `IX_orders_HoldId` và kiểm tra `Orders.AnyAsync(HoldId)`.<br>R2. Đơn kế thừa đúng `ExpiresAt` của hold; checkout **không** gia hạn TTL.<br>R3. Khoá hold theo owner trước khi tạo đơn; đơn chưa tồn tại nên chưa thể khoá.<br>R4. Thứ tự khoá: luồng tạo đơn khoá hold; luồng settle/cancel khoá đơn trước hold; worker hết hạn chỉ khoá đơn.<br>R5. Giá máy chủ là nguồn duy nhất; `acceptedTotal`/`acceptedCurrency` chỉ để phát hiện đổi giá.<br>R6. Đơn là bản ghi tài chính tự đủ: chụp `Currency`, `EventName`, `ShowStartAt`, `VenueName`, `VenueAddress` ngay lúc tạo.<br>R7. Ghế được gán `TicketOrdinal` theo đúng `SelectionOrdinal` đã lưu lúc giữ chỗ; không sắp xếp theo id.<br>R8. Ràng buộc DB: `AmountMinor = TicketSubtotalMinor`, `FeeBearer = 'Organizer'`, `BuyerTotalMinor = TicketSubtotalMinor`, `PlatformFeeRefundedMinor <= PlatformFeeMinor`.<br>R9. Hold **không** chuyển sang `Converted` ở bước này; `PaymentSettlementService` mới sở hữu transition đó.<br>R10. Không gọi payment gateway trong use case này. |
| Yêu cầu phi chức năng | P1. Rate limit `Write`.<br>P2. Mọi phép tính tiền dùng `checked` để tràn số là lỗi, không phải giá trị bọc.<br>P3. `dbNow` lấy từ `NOW()` của database, không dùng đồng hồ tiến trình, để khớp `CreatedAt` và `ExpiresAt`. |

### 3. Sequence diagram

Người mua vé gửi `POST /api/booking/orders` kèm `Idempotency-Key`, thông tin người mua và giá trị đã
chấp nhận; `CreateOrderHandler` chạy trong scope mới của `PostgresTransactionRetry`, tra bản ghi
idempotency ở scope `orders:create` rồi khoá hold bằng `SELECT ... FOR UPDATE` theo cả `Id` và
`ActorId`. Nếu hold quá hạn, không `Active`, đã có đơn hoặc giá lệch, handler rollback và trả lỗi tương
ứng thay vì tạo đơn sai. Khi hợp lệ, handler tính lại giá, chụp snapshot ghế theo `SelectionOrdinal`,
ghi `orders`, `order_items` và `order_item_seat_allocations`, chuyển idempotency sang `Completed`, commit
rồi đọc lại đơn theo owner. Checkout song song vi phạm UNIQUE `IX_orders_HoldId` bị bắt và trả
`OrderAlreadyCreated`.

![Sequence UC11-05 — Tạo đơn mua vé từ giữ chỗ](../../diagrams/sequence/by-usecase/seq-UC11-05.png)

*File nguồn: [seq-UC11-05.drawio](../../diagrams/sequence/by-usecase/seq-UC11-05.drawio) — 144 message.*

### 4. Dữ liệu sử dụng

UC11-05 ghi mới **`orders`**: `Id` là PK, `HoldId` `NOT NULL` mang UNIQUE `IX_orders_HoldId` và FK tới
`holds(Id)` với `ON DELETE RESTRICT`, `ActorId` `NOT NULL` là owner scope, `Status` `varchar(32)`
`NOT NULL` bị CHECK `chk_order_status` giới hạn trong `PendingPayment`, `Paid`, `Expired`,
`LateSuccessRefundPending`, `Refunded` và `RefundPending`. Nhóm cột tiền gồm `AmountMinor`,
`TicketSubtotalMinor`, `PlatformFeeMinor`, `VatOnFeeMinor` và `BuyerTotalMinor` đều `NOT NULL` và
`>= 0`; `PlatformFeeRefundedMinor` `NOT NULL DEFAULT 0` và `<= PlatformFeeMinor`; `Currency`
`varchar(10)` `NOT NULL DEFAULT 'VND'`; `FeeBearer` `varchar(24)` `NOT NULL` chỉ nhận `Organizer`;
`FeePolicyId` `NOT NULL` với FK `ON DELETE RESTRICT` tới `fee_policies(Id)`; `FeePolicyVersion`
`integer` `NOT NULL` `>= 0`; các snapshot `FeeCalculationParametersJson`, `RefundFeeRulesJson`,
`FeeRoundingMode`, `OrganizerPayableMinor` cho phép `NULL`. CHECK `chk_order_financial_snapshot` chốt
`AmountMinor = TicketSubtotalMinor`, `FeeBearer = 'Organizer'`, `BuyerTotalMinor = TicketSubtotalMinor`,
`PlatformFeeRefundedMinor <= PlatformFeeMinor` và `FeePolicyVersion >= 0`. Sáu cột `BuyerFullName`,
`BuyerEmail`, `BuyerPhone`, `TermsAccepted`, `TermsVersion` và `TermsAcceptedAt` bị CHECK
`chk_order_buyer_consent` buộc thành một khối; snapshot `EventName`, `ShowStartAt`, `VenueName` và
`VenueAddress` cho phép `NULL`; `ExpiresAt` và `CreatedAt` `NOT NULL`, `PaidAt` cho phép `NULL`;
`PayoutStatus` cùng tám cột `Payout*` nằm dưới CHECK `chk_order_payout_confirmation`.
**`order_items`** ghi mỗi `TicketTypeId` một dòng: `Id` là PK, `OrderId` `NOT NULL` với FK tới
`orders(Id)` và `ON DELETE CASCADE`, `TicketTypeId` `NOT NULL`, `UnitPriceMinor` `bigint` `NOT NULL`
`>= 0`, `Quantity` `integer` `NOT NULL` `> 0`, `TicketTypeName` `varchar(200)` là snapshot cho phép
`NULL`. **`order_item_seat_allocations`** ghi mỗi ghế một dòng: `Id` là PK, `OrderItemId` `NOT NULL`
với FK tới `order_items(Id)` và `ON DELETE CASCADE`, `TicketOrdinal` `integer` `NOT NULL` `> 0` và
UNIQUE theo `(OrderItemId, TicketOrdinal)`, `InventoryUnitId` `NOT NULL` và UNIQUE theo
`(OrderItemId, InventoryUnitId)`, `SeatLabel` `text` `NOT NULL`, `SectionId` cùng `MapVersionId`
`NOT NULL`. **`booking_idempotency_records`** được ghi và cập nhật ở scope `orders:create` với cấu
trúc như UC11-01 và `ResourceId` là `orderId`; **`holds`** chỉ bị đọc và bị khoá `FOR UPDATE`. Quan hệ:
`order_items.OrderId → orders.Id` và `order_item_seat_allocations.OrderItemId → order_items.Id` (FK
thật, cascade), `orders.HoldId → holds.Id` cùng `orders.FeePolicyId → fee_policies.Id` (FK thật,
RESTRICT); `order_items.TicketTypeId`,
`order_item_seat_allocations.InventoryUnitId/SectionId/MapVersionId` là tham chiếu mềm.

### 5. API và phân quyền

UC11-05 có một endpoint duy nhất là `POST /api/booking/orders`, do
`BookingPublicEndpoints.CreateOrderAsync` tiếp nhận và chuyển cho `CreateOrderHandler.HandleAsync`
(operation `booking.create_order`), chạy qua `PostgresTransactionRetry.ExecuteInFreshScopeAsync`.
Endpoint kế thừa `RequireAuthorization()` của nhóm `/api/booking` và `RequireRateLimiting` với
`BookingRateLimitPolicies.Write`; actor chỉ lấy từ `ICurrentUserContext`, `Idempotency-Key` bắt buộc
dài 1..255 ký tự, body gồm `holdId`, `buyer.fullName`/`buyer.email`/`buyer.phone`, `termsVersion`,
`termsAccepted`, `acceptedTotal`, `acceptedFeePolicyVersion` và `acceptedCurrency` (tuỳ chọn). Chống
lặp bằng advisory lock try-only theo `orders:create:{actorId}:{keyHash}` kết hợp UNIQUE
`(Scope, ActorId, KeyHash)`: bản ghi `Completed` cho phép đọc lại đơn bằng `AsNoTracking` rồi rollback
và trả `200 OK`, không đọc được thì trả `IdempotencyReplayUnavailable`, khác fingerprint thì
`IdempotencyKeyReused`, đang `Processing` thì `ConcurrentModification`. Chống tranh chấp bằng
`SELECT "Id" FROM "holds" WHERE "Id" = @id AND "ActorId" = @actorId FOR UPDATE` — khoá đúng hold của
actor trước mọi kiểm tra — và bằng UNIQUE `IX_orders_HoldId`: checkout song song bị bắt qua
`PostgresErrorCodes.UniqueViolation` với `ConstraintName` là `IX_orders_HoldId` rồi trả
`OrderAlreadyCreated`; `40P01` và `40001` được retry tối đa 3 lần ở scope mới. Các lỗi còn lại gồm
`400` (idempotency key sai, JSON sai, `holdId` rỗng), `401`, `HoldNotOwned`, `HoldExpired`,
`HoldNotActive`, `TicketTypeNotActive`, `Validation`, `TicketTypeNotFound`, `CurrencyMismatch`,
`FeePolicyUnavailable`, `FeeExceedsTicketSubtotal`, `InventoryUnavailable` và `PriceChanged` — mã này
đính kèm 8 trường giá máy chủ vào `extensions`. Thành công trả `201 Created` kèm
`Location: /api/booking/orders/{orderId}`, replay trả `200 OK`, mọi nhánh lỗi đều rollback.

---

## UC11-10 — Nhập thông tin người mua và chấp thuận điều khoản

### 1. Tóm tắt chức năng

Use case xác thực thông tin người mua và bằng chứng chấp thuận điều khoản trước khi tạo đơn. Máy chủ không tin dữ liệu client: mọi trường đều bị kiểm tra độ dài và định dạng, `termsAccepted` phải đúng `true`, và kết quả được chụp vào đơn cùng mốc thời gian `dbNow` trong đúng transaction tạo đơn. Ràng buộc ở tầng database (`chk_order_buyer_consent`) bảo đảm 6 trường này luôn đi cùng nhau hoặc cùng rỗng.

### 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC11-10 |
| Tên | Nhập thông tin người mua và chấp thuận điều khoản |
| Mô tả | Kiểm tra và chụp thông tin người mua (`fullName`, `email`, `phone`), phiên bản điều khoản và bằng chứng chấp thuận vào đơn khi tạo đơn. |
| Tác nhân | Người mua vé |
| Mức độ ưu tiên | Cao |
| Tiền điều kiện | Người dùng đã đăng nhập, đang tạo đơn từ hold (UC11-05). |
| Hậu điều kiện | Nếu hợp lệ: `orders` có đủ `BuyerFullName`, `BuyerEmail`, `BuyerPhone`, `TermsAccepted = true`, `TermsVersion`, `TermsAcceptedAt = dbNow`. Nếu không hợp lệ: rollback, không tạo đơn. |
| Luồng chính | 1. Client gửi `buyer { fullName, email, phone }`, `termsVersion`, `termsAccepted`, `acceptedTotal` trong body của `POST /api/booking/orders`.<br>2. Tầng API trim 4 trường chuỗi.<br>3. Handler kiểm tra `termsAccepted` phải là `true`.<br>4. Kiểm tra `fullName` dài 1..200.<br>5. Kiểm tra `email` dài 3..254 và có dạng email hợp lệ.<br>6. Kiểm tra `phone` dài 8..20.<br>7. Kiểm tra `termsVersion` dài 1..64.<br>8. Kiểm tra `acceptedTotal >= 0`.<br>9. Hợp lệ → chụp 6 trường vào đơn, `TermsAcceptedAt` lấy từ `dbNow` (không dùng đồng hồ tiến trình).<br>10. Ghi cùng transaction với đơn. |
| Luồng thay thế | A1. `acceptedCurrency` rỗng/thiếu: bỏ qua kiểm tra tiền tệ (client cũ vẫn chạy).<br>A2. `acceptedTotal = 0`: hợp lệ, thường dùng cho sự kiện miễn phí.<br>A3. `buyer` thiếu hoàn toàn: các trường thành chuỗi rỗng → lỗi `Validation`. |
| Luồng ngoại lệ | E1. `termsAccepted = false` → `Validation` "termsAccepted must be true.".<br>E2. `fullName` rỗng hoặc > 200 → `Validation` "buyer.fullName must be 1..200 characters.".<br>E3. `email` rỗng, < 3, > 254, hoặc sai dạng → `Validation` "buyer.email must be a valid email address of 3..254 characters.".<br>E4. `phone` < 8 hoặc > 20 → `Validation` "buyer.phone must be 8..20 characters.".<br>E5. `termsVersion` rỗng hoặc > 64 → `Validation` "termsVersion must be 1..64 characters.".<br>E6. `acceptedTotal < 0` → `Validation` "acceptedTotal must be zero or greater.".<br>E7. Vi phạm CHECK `chk_order_buyer_consent` ở database (chỉ xảy ra nếu tầng ứng dụng bị bỏ qua) → lỗi ghi, rollback. |
| Quy tắc nghiệp vụ | R1. Không tin client: mọi kiểm tra chạy lại ở máy chủ bất kể client đã kiểm.<br>R2. `email` chỉ kiểm dạng tối giản: đúng một dấu `@`, không ở đầu/cuối, không chứa khoảng trắng.<br>R3. Chuỗi được `Trim()` trước khi validate và trước khi tính fingerprint, nên khoảng trắng đầu/cuối không làm lệch idempotency.<br>R4. `TermsAcceptedAt` lấy từ `dbNow` của database để khớp `CreatedAt`.<br>R5. 6 trường buyer/điều khoản là một khối: hoặc đủ và `TermsAccepted = true`, hoặc toàn bộ `NULL`.<br>R6. Thông tin người mua là PII — chỉ lưu trên đơn, không đưa vào các projection công khai. |
| Yêu cầu phi chức năng | P1. Không có endpoint riêng; UC này là bước bắt buộc trong UC11-05.<br>P2. `acceptedTotal` là số nguyên minor unit, so trực tiếp với `BuyerTotalMinor` máy chủ.<br>P3. **Cần xác nhận** nếu cần chính sách lưu trữ/xoá PII người mua — hiện tại mã nguồn không có quy định. |

### 3. Sequence diagram

UC11-10 không có trình tự riêng: bước nhập thông tin người mua nằm trong `POST /api/booking/orders`,
sau khi `CreateOrderHandler` đã khoá hold và trước khi ghi đơn. Handler gọi `ValidateBuyer` để kiểm tra
`termsAccepted` bằng `true`, độ dài `fullName`, `email`, `phone`, `termsVersion` và `acceptedTotal`; nếu
hợp lệ, sáu trường người mua và điều khoản được chụp vào `orders` cùng `dbNow`, còn nếu không thì
rollback và trả `Validation`. CHECK `chk_order_buyer_consent` ở tầng database xác nhận lại rằng sáu
trường này cùng `NULL` hoặc cùng khác `NULL` với `TermsAccepted = TRUE`.

![Sequence UC11-10 — Nhập thông tin người mua và chấp thuận điều khoản](../../diagrams/sequence/by-usecase/seq-UC11-10.png)

*File nguồn: [seq-UC11-10.drawio](../../diagrams/sequence/by-usecase/seq-UC11-10.drawio) — 8 message.*

### 4. Dữ liệu sử dụng

UC11-10 chỉ ghi vào **`orders`**, trong cùng transaction tạo đơn của UC11-05. Sáu cột liên quan là
`BuyerFullName` `varchar(200)`, `BuyerEmail` `varchar(254)`, `BuyerPhone` `varchar(20)`, `TermsAccepted`
`boolean`, `TermsVersion` `varchar(64)` và `TermsAcceptedAt` `timestamptz`; ở mức cột cả sáu đều cho
phép `NULL`, nhưng CHECK `chk_order_buyer_consent` buộc chúng thành một khối: hoặc cả sáu cùng `NULL`,
hoặc cả sáu khác `NULL` với `TermsAccepted = TRUE`. Nhờ vậy không thể tồn tại đơn có tên người mua mà
thiếu bằng chứng chấp thuận, hay ngược lại. `TermsAcceptedAt` luôn lấy từ `dbNow` của database chứ
không dùng đồng hồ tiến trình, nên khớp `CreatedAt` của đơn trong cùng transaction. Các cột khác của
`orders` (tiền, `Status`, `Currency`, `FeePolicyId`, `FeePolicyVersion`) đã mô tả ở UC11-05 và không
đổi ở bước này. Sáu cột này là PII: chỉ lưu trên đơn và không được đưa vào các projection công khai.
Use case không đọc `fee_policies`, `holds` hay `hold_items`, và không có bảng nào khác tham gia.

### 5. API và phân quyền

Không có route riêng: UC11-10 dùng lại `POST /api/booking/orders`, do
`BookingPublicEndpoints.CreateOrderAsync` tiếp nhận và `CreateOrderHandler.HandleAsync` xử lý, gọi
`ValidateBuyer` trước khi ghi đơn. Endpoint vẫn nằm dưới `/api/booking` nên giữ `RequireAuthorization()`
và `RequireRateLimiting` với `BookingRateLimitPolicies.Write`; actor lấy từ `ICurrentUserContext`.
Body liên quan gồm `buyer.fullName`, `buyer.email`, `buyer.phone`, `termsVersion`, `termsAccepted` và
`acceptedTotal`; bốn trường chuỗi được `Trim()` ngay tại tầng API nên khoảng trắng đầu/cuối không làm
lệch fingerprint idempotency của UC11-05. `email` chỉ kiểm dạng tối giản — đúng một dấu `@`, không ở
đầu hoặc cuối và không chứa khoảng trắng — còn `acceptedTotal` là số nguyên theo minor unit, so trực
tiếp với `BuyerTotalMinor` của máy chủ. Không có phản hồi riêng: hợp lệ thì luồng tiếp tục tạo đơn,
không hợp lệ thì trả `Validation` kèm đúng thông điệp tương ứng — `termsAccepted must be true.`,
`buyer.fullName must be 1..200 characters.`,
`buyer.email must be a valid email address of 3..254 characters.`,
`buyer.phone must be 8..20 characters.`, `termsVersion must be 1..64 characters.` và
`acceptedTotal must be zero or greater.` — rồi rollback toàn bộ transaction, nên không có đơn nào được
tạo dở. Ràng buộc `chk_order_buyer_consent` chỉ có thể bị vi phạm nếu tầng ứng dụng bị bỏ qua, khi đó
lỗi ghi cũng dẫn tới rollback. Use case không có idempotency key riêng và không dùng `FOR UPDATE`.

---

## Ghi chú chung

- Cả 5 UC đều nằm dưới `/api/booking` với `RequireAuthorization()`; actor luôn lấy từ
  `ICurrentUserContext`, body không bao giờ mang actor.
- Hai handler ghi (`CreateHoldHandler`, `CreateOrderHandler`) chạy qua
  `PostgresTransactionRetry.ExecuteInFreshScopeAsync`: retry **toàn bộ** scope mới khi gặp
  `40P01` (deadlock) hoặc `40001` (serialization failure), tối đa 3 lần, mỗi lần chậm
  `Random(20..120)ms × (retry + 1)`; hết lượt thì ném ra ngoài. Vì vậy delegate **không được**
  gọi payment gateway hay thực hiện side effect ngoài — chỉ ghi outbox rồi dispatch sau commit.
- Idempotency dùng chung `BookingIdempotencyStore`: hai scope tách biệt (`holds:create`,
  `orders:create`), `KeyHash` là SHA-256 hex 64 ký tự của idempotency key, retention 24 giờ,
  UNIQUE `(Scope, ActorId, KeyHash)`, và advisory lock try-only để hai request cùng key không
  cùng lúc đi qua.
- Các câu SQL là **tương đương/minh hoạ** lấy từ mã nguồn, không phải SQL ghi lại từ runtime.
  Phần EF Core được diễn đạt bằng LINQ/lambda tương ứng.
- Ràng buộc FK thật đã kiểm tra trên database: `hold_items.HoldId → holds(Id)`,
  `orders.HoldId → holds(Id)` (RESTRICT), `order_items.OrderId → orders(Id)`,
  `order_item_seat_allocations.OrderItemId → order_items(Id)`, `orders.FeePolicyId → fee_policies(Id)`.
- `holds.ShowId`, `hold_items.InventoryUnitId`, `hold_items.BucketId`, `order_items.TicketTypeId`,
  `order_item_seat_allocations.InventoryUnitId/SectionId/MapVersionId` là tham chiếu mềm
  (không có FK) — đã kiểm tra trong database thật.
- Những chỗ chưa đủ căn cứ đã được đánh dấu **Cần xác nhận** thay vì suy diễn.