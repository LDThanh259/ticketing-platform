# Đặc tả use case UC11-05 Tạo đơn mua vé từ giữ chỗ

**Mục đích:** mô tả hành vi của UC11-05 theo source hiện tại, giúp người đọc lần theo request từ Checkout đến transaction tạo order, hiểu các nhánh nghiệp vụ và đối chiếu sequence diagram.

**Phạm vi căn cứ:** source và tài liệu trong workspace F:\Learn\ticketing-platform, kiểm tra ngày 30-10-2026. Tài liệu phân biệt hành vi thể hiện trực tiếp trong source với điểm phụ thuộc cấu hình hoặc cần xác nhận bằng runtime. Không có test hay giao dịch thật nào được chạy khi biên soạn.

## 1. Tóm tắt use case

| Thuộc tính | Đặc tả |
|---|---|
| Mã use case | UC11-05 |
| Tên | Tạo đơn mua vé từ giữ chỗ |
| Actor chính | Buyer đã xác thực |
| Mục tiêu | Chuyển một hold còn hiệu lực thành một order chờ thanh toán |
| Backend entry point | POST /api/booking/orders |
| Kết quả thành công | Một order PendingPayment có snapshot giá, phí, buyer và các dòng vé |
| Giao dịch thanh toán | Không nằm trong use case này |
| Provider | PayPal được gọi ở use case kế tiếp, không được gọi khi tạo order |
| Sequence | docs/diagrams/sequence/by-usecase/seq-UC11-05.drawio |

Danh sách use case xác định route và mục đích của UC11-05; UC12-03 tiếp theo bắt đầu luồng tạo PayPal payment attempt. [STUDY-GUIDE.md](F:/Learn/ticketing-platform/docs/diagrams/STUDY-GUIDE.md)

## 2. Mục đích, điều kiện và trạng thái

### 2.1 Tiền điều kiện

1. Buyer có phiên đăng nhập hợp lệ và backend đọc được User ID dạng Guid từ claim.
2. Buyer có hold thuộc sở hữu của chính mình.
3. Hold chưa hết hạn và có trạng thái Active.
4. Hold chưa được dùng để tạo order.
5. Show và ticket type còn được phép bán.
6. Buyer gửi đủ thông tin hợp lệ, chấp thuận điều khoản và gửi lại báo giá/phiên bản fee đã xem.
7. Request có header Idempotency-Key dài từ 1 đến 255 ký tự.

Các kiểm tra phía UI chỉ hỗ trợ trải nghiệm; backend thực hiện xác thực actor, quyền sở hữu hold, thời hạn, trạng thái, buyer, điều khoản và giá độc lập. [BookingPublicEndpoints.cs:218](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs:218), [BookingPublicEndpoints.cs:223](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs:223), [CreateOrderHandler.cs:158](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateOrderHandler.cs:158)

### 2.2 Trạng thái trước và sau

| Đối tượng | Trước | Sau thành công UC11-05 | Ghi chú |
|---|---|---|---|
| Hold | Active, chưa hết hạn, thuộc actor | Handler không đổi trạng thái hold | Việc chuyển hold sau thanh toán thuộc luồng settlement sau |
| Inventory | Seat/bucket đã được giữ ở use case hold trước | UC11-05 chỉ đọc metadata inventory | Handler không ghi trạng thái tồn kho trong luồng này |
| Order | Chưa có order gắn với hold | PendingPayment | ExpiresAt lấy từ hold.ExpiresAt, không gia hạn |
| OrderItem | Chưa có | Snapshot loại vé, số lượng, giá đơn vị | Tính lại từ Catalog |
| Seat allocation | Chưa có allocation trong order | Có allocation cho vé ghế; GA không có | Chụp seat label, section và map version |
| Idempotency record | Chưa có hoặc key cũ đã hết retention | Completed, trỏ tới order | Ghi cùng transaction với order nếu key được cung cấp |
| PaymentAttempt/PayPal | Chưa có | Không được tạo | Được tạo ở use case thanh toán kế tiếp |
| Ticket/QR | Chưa phát hành | Không được phát hành | Không đồng nhất tạo order với phát hành vé |

Order có trạng thái lưu PendingPayment. Query có thể tính trạng thái hiệu lực từ deadline; vì vậy trạng thái API được hiển thị có thể phụ thuộc thời điểm truy vấn và logic EffectiveStatus. [CreateOrderHandler.cs:232](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateOrderHandler.cs:232), [BookingQueries.cs:169](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Queries/BookingQueries.cs:169)

## 3. Điểm bắt đầu và đường gọi

### 3.1 UI khởi phát request

CheckoutPage.submitOrder kiểm tra form, báo giá, deadline hiển thị và tạo payload. Frontend gửi holdId, buyer, termsAccepted, termsVersion, acceptedTotal, acceptedCurrency và acceptedFeePolicyVersion. acceptedTotal/currency phục vụ so sánh; giá cuối được backend tính lại. UI giữ/tạo idempotency key theo fingerprint của request rồi await bookingApi.createOrder. [CheckoutPage.tsx:417](F:/Learn/ticketing-platform/production/frontend/src/checkout/CheckoutPage.tsx:417), [bookingApi.ts:402](F:/Learn/ticketing-platform/production/frontend/src/shared/bookingApi.ts:402)

API client đặt credentials include, thêm X-XSRF-TOKEN và X-Correlation-ID. Cookie, token CSRF và correlation ID không phải field của order. [apiClient.v2.ts:62](F:/Learn/ticketing-platform/production/frontend/src/shared/apiClient.v2.ts:62)

### 3.2 Backend xử lý

1. Endpoint được đăng ký dưới /api/booking, có RequireAuthorization và write rate limit. Route POST /orders ánh xạ tới CreateOrderAsync. [BookingPublicEndpoints.cs:37](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs:37), [BookingPublicEndpoints.cs:48](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs:48)
2. CreateOrderAsync lấy actor từ ICurrentUserContext, kiểm tra Idempotency-Key, deserialize JSON, kiểm tra holdId và chuẩn hóa buyer.
3. Endpoint tạo CreateOrderCommand, sau đó gọi PostgresTransactionRetry.ExecuteInFreshScopeAsync. Wrapper mở DI scope mới cho từng attempt và resolve CreateOrderHandler.
4. CreateOrderHandler bắt đầu transaction, enlist BookingDbContext và xét idempotency.
5. Handler khóa hold theo hold ID và actor ID, kiểm tra hold, show, buyer và giá.
6. Handler tạo Order, OrderItems và seat allocations, gọi SaveChangesAsync, hoàn tất idempotency record rồi commit.
7. Endpoint đọc lại order theo cả orderId lẫn actorId. Request mới trả 201 Created; replay trả 200 OK. [BookingPublicEndpoints.cs:250](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs:250), [BookingPublicEndpoints.cs:279](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs:279)

Không có Controller, payment provider, message consumer hay queue nằm trên đường gọi của UC11-05. Đây là Minimal API endpoint gọi application handler trực tiếp.

DI chọn handler scoped và các implementation cụ thể: ICatalogTicketTypeReader → CatalogTicketTypeReader, IShowAccessibilityChecker → CatalogShowAccessibilityChecker, IInventoryItemMetadataReader → InventoryItemMetadataReader; ICrossModuleUnitOfWork → CrossModuleUnitOfWork. Các mapping này giải thích implementation thực sự được gọi ở các bước định giá, kiểm tra show và mở transaction. [CatalogModuleExtensions.cs:82](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/CatalogModuleExtensions.cs:82), [CatalogModuleExtensions.cs:92](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/CatalogModuleExtensions.cs:92), [InventoryModuleExtensions.cs:50](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/InventoryModuleExtensions.cs:50), [InfrastructureExtensions.cs:52](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Infrastructure/InfrastructureExtensions.cs:52)

## 4. Trình tự xử lý chi tiết

### Bước 1: xác định buyer và request key

User ID lấy từ claim sub hoặc NameIdentifier thông qua HttpCurrentUserContext; request body không được phép chọn actor. Nếu không có actor Guid, endpoint trả 401. [HttpCurrentUserContext.cs:16](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Infrastructure/Auth/HttpCurrentUserContext.cs:16)

Endpoint đọc header Idempotency-Key. Nó trim để phát hiện key rỗng nhưng truyền giá trị header gốc vào command. Do server hash chuỗi key nhận được, khoảng trắng đầu/cuối có thể tạo key khác. Frontend dùng UUID nên request UI bình thường không có khoảng trắng. [BookingPublicEndpoints.cs:223](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs:223), [BookingIdempotencyStore.cs:261](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/BookingIdempotencyStore.cs:261)

JSON sai, body null hoặc holdId Guid.Empty bị trả validation error trước khi handler chạy. Buyer fields được trim; field bị thiếu thành chuỗi rỗng để handler từ chối. [BookingPublicEndpoints.cs:229](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs:229), [BookingPublicEndpoints.cs:244](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs:244)

### Bước 2: mở transaction và acquire idempotency

CrossModuleUnitOfWork mở Npgsql connection, bắt đầu transaction, chạy SELECT NOW() và trả thời điểm DB. BookingDbContext được gắn vào cùng transaction. [CrossModuleUnitOfWork.cs:65](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Infrastructure/Persistence/CrossModuleUnitOfWork.cs:65), [CrossModuleUnitOfWork.cs:81](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Infrastructure/Persistence/CrossModuleUnitOfWork.cs:81)

BookingIdempotencyStore dùng scope orders:create, actor ID và SHA-256 của key. PostgreSQL advisory transaction lock tuần tự hóa request cùng key. Store đọc record hiện có:
- Key đang được xử lý: trả InProgress.
- Cùng key nhưng fingerprint khác: trả Conflict.
- Record Completed với resource ID: trả Replay.
- Key mới hoặc record hết retention: tạo Processing trong transaction hiện tại.

Retention là 24 giờ. Record Processing không được commit riêng; order và trạng thái Completed commit cùng transaction. [BookingIdempotencyStore.cs:44](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/BookingIdempotencyStore.cs:44), [BookingIdempotencyStore.cs:55](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/BookingIdempotencyStore.cs:55), [BookingIdempotencyStore.cs:133](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/BookingIdempotencyStore.cs:133)

Khi replay, handler truy vấn order bằng orderId và actorId, rollback transaction đọc-only rồi trả kết quả cũ. Nếu record Completed nhưng order không đọc được, trả IDEMPOTENCY_REPLAY_UNAVAILABLE, không tạo order thay thế. [CreateOrderHandler.cs:134](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateOrderHandler.cs:134)

### Bước 3: khóa hold và kiểm tra điều kiện

Handler chạy SELECT trên holds theo cả Id và ActorId với FOR UPDATE. Đây là khóa hàng ở database để điều phối các request cạnh tranh cùng hold; lọc owner đồng thời ngăn dò ID hold người khác. [CreateOrderHandler.cs:384](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateOrderHandler.cs:384)

Sau đó handler tải hold cùng items và kiểm tra:
1. Hold tồn tại cho actor.
2. ExpiresAt lớn hơn dbNow.
3. Status là Active.
4. Chưa có order mang cùng HoldId.
5. Show vẫn có thể bán.

Mỗi điều kiện thất bại đều rollback trước khi trả lỗi nghiệp vụ. Hiện handler không đổi Hold.Status khi tạo order. [CreateOrderHandler.cs:165](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateOrderHandler.cs:165), [CreateOrderHandler.cs:174](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateOrderHandler.cs:174), [CreateOrderHandler.cs:187](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateOrderHandler.cs:187)

### Bước 4: buyer, consent và giá

ValidateBuyer yêu cầu termsAccepted true; xác nhận kích thước/tính hợp lệ cơ bản của full name, email, phone, terms version và accepted total. Server không chứng minh rằng termsVersion tồn tại trong một bảng điều khoản; implementation kiểm tra độ dài và lưu phiên bản client gửi. [CreateOrderHandler.cs:396](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateOrderHandler.cs:396)

PriceAsync:
1. Tách inventory unit IDs của ghế và bucket IDs của vé GA từ hold items.
2. Đọc Inventory metadata để xác định ticket type và seat metadata.
3. Từ chối hold ghế thiếu SelectionOrdinal; dùng SelectionOrdinal để giữ đúng thứ tự chọn.
4. Đọc ticket types qua Catalog reader, kiểm tra ticket tồn tại, còn bán, giá không âm, currency thống nhất và được hỗ trợ.
5. Chuyển giá ticket sang minor units, nhân với quantity và cộng có kiểm tra tràn.
6. Với ghế, lấy MapVersionId và section để chụp allocation.
7. Đọc fee policy hiệu lực cho currency, tính fee/VAT; từ chối nếu organizer payable âm. [CreateOrderHandler.cs:461](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateOrderHandler.cs:461), [CreateOrderHandler.cs:524](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateOrderHandler.cs:524), [CreateOrderHandler.cs:565](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateOrderHandler.cs:565), [CreateOrderHandler.cs:590](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateOrderHandler.cs:590)

Server so sánh buyer total và fee policy version với giá client đã chấp nhận; nếu request có acceptedCurrency thì so sánh thêm currency. Khi khác, handler rollback và trả PRICE_CHANGED kèm số liệu server để UI hiển thị báo giá mới. [CreateOrderHandler.cs:209](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateOrderHandler.cs:209), [BookingPublicEndpoints.cs:258](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs:258)

### Bước 5: tạo bản ghi và kết thúc transaction

Server tạo Order.Id, gắn hold và actor, đặt trạng thái PendingPayment, lưu subtotal, fee, VAT, buyer total, currency, policy snapshot, buyer/consent snapshot và thời gian DB. ExpiresAt bằng deadline của hold. OrderItems và seat allocations được gắn cùng order. [CreateOrderHandler.cs:230](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateOrderHandler.cs:230), [CreateOrderHandler.cs:276](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateOrderHandler.cs:276)

SaveChangesAsync ghi thay đổi trong transaction nhưng chưa commit. Nếu unique constraint IX_orders_HoldId thắng race, handler rollback và trả OrderAlreadyCreated. Nếu ghi thành công, CompleteAsync cập nhật idempotency record sang Completed, sau đó UoW commit. Exception còn lại rollback rồi được ném tiếp. [CreateOrderHandler.cs:307](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateOrderHandler.cs:307), [CreateOrderHandler.cs:323](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateOrderHandler.cs:323), [CreateOrderHandler.cs:341](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateOrderHandler.cs:341)

Endpoint cuối cùng đọc lại order bằng actor scope. View trả status hiệu lực, số tiền, currency và order items; không đưa buyer PII vào OrderView. [BookingQueries.cs:53](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Queries/BookingQueries.cs:53), [BookingQueries.cs:169](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Queries/BookingQueries.cs:169)

## 5. Dữ liệu nghiệp vụ xuyên luồng

| Field/ID | Nguồn | Kiểu/ý nghĩa | Kiểm tra hoặc biến đổi | Lưu/nhận |
|---|---|---|---|---|
| actorId | Claims phiên đăng nhập | Guid; người gọi | Parse từ sub hoặc NameIdentifier | Order.ActorId, phạm vi hold và idempotency |
| organizationId | Không có trong command | Không dùng ở UC này | Không có bước phân quyền organizer | Không lưu bởi đường tạo order này |
| holdId | JSON client | Guid; con trỏ tới hold trước đó | Guid khác rỗng, sau đó tìm theo owner và khóa row | Order.HoldId |
| orderId | Server | Guid mới | Sinh khi tạo order; replay dùng resourceId đã lưu | orders, idempotency record, response |
| PaymentAttemptId | Use case thanh toán | ID của attempt | Không được tạo trong UC11-05 | Không có ở order creation |
| PayPal order/capture/webhook ID | PayPal integration | ID do provider tạo/nhận | Không có interaction ở đây | Không lưu ở UC11-05 |
| inventoryUnitId/bucketId | Hold items trong DB | Seat hoặc nhóm GA | Inventory reader xác định ticket type; không nhận trực tiếp như nguồn giá | Dùng tạo OrderItems/seat allocation |
| showId | Hold trong DB | Show của hold | Dùng recheck trạng thái show, đọc inventory bucket và map | Snapshot show data vào order |
| ticketTypeId | Inventory metadata và hold | Loại vé | Đối chiếu Catalog để lấy tên/giá/currency/bán hay không | OrderItem.TicketTypeId |
| Idempotency-Key | HTTP header, do UI tạo | Key request | Độ dài 1..255; server SHA-256, scope orders:create | booking_idempotency_records |
| acceptedTotal | Quote UI gửi lại | Số nguyên minor units | So sánh với buyer total server tính | Không làm nguồn giá cuối |
| acceptedCurrency | Quote UI gửi lại | Mã currency | So sánh không phân biệt hoa thường nếu có gửi | Currency order lấy từ Catalog |
| fee policy version | Quote UI gửi lại | Integer | So với active policy server dùng | Lưu version và fee snapshot trong order |
| quantity | Hold item | Số vé | Gom theo ticket type; seat allocation phải khớp quantity | OrderItem.Quantity |
| dbNow | PostgreSQL SELECT NOW() | Timestamp UTC trong xử lý | Dùng cho hết hạn, CreatedAt và consent timestamp | Order.CreatedAt, TermsAcceptedAt |
| hold.ExpiresAt | DB | Deadline hold | Phải lớn hơn dbNow | Order.ExpiresAt, không kéo dài |
| XSRF/cookie | API client/browser | Phiên và chống CSRF | Middleware/API client xử lý | Không đưa thành field order |
| X-Correlation-ID | API client | ID quan sát request | Không phải identity hay idempotency key | Dùng cho tracing/logging nếu cấu hình |

Booking schema ánh xạ Order, OrderItems, allocations và idempotency records vào các bảng tương ứng; unique index HoldId bảo đảm một order trên một hold. [BookingDbContext.cs:70](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Infrastructure/Persistence/BookingDbContext.cs:70), [BookingDbContext.cs:127](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Infrastructure/Persistence/BookingDbContext.cs:127), [BookingDbContext.cs:161](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Infrastructure/Persistence/BookingDbContext.cs:161), [BookingDbContext.cs:204](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Infrastructure/Persistence/BookingDbContext.cs:204)

## 6. Nhánh điều kiện và HTTP lỗi

| Điều kiện | Mã nghiệp vụ/HTTP | Kết quả dữ liệu |
|---|---|---|
| Không đọc được actor | AUTH_REQUIRED / 401 | Endpoint dừng trước handler |
| Key, JSON, holdId sai | VALIDATION_ERROR / 400 | Không tạo order |
| Hold không tồn tại hoặc không thuộc actor | NOT_FOUND / 404 | Ẩn sự tồn tại của hold khác |
| Hold hết hạn | HOLD_EXPIRED / 409 | Rollback |
| Hold không Active | HOLD_NOT_ACTIVE / 409 | Rollback |
| Hold đã có order | ORDER_ALREADY_CREATED / 409 | Rollback |
| Show/ticket type không còn bán | TICKET_TYPE_NOT_ACTIVE / 409 | Rollback |
| Buyer hoặc điều khoản sai | VALIDATION_ERROR / 400 | Rollback |
| Giá/currency/fee version đổi | PRICE_CHANGED / 409 | Trả quote server; không tạo order |
| Key đã gắn với payload khác | IDEMPOTENCY_KEY_REUSED / 409 | Rollback |
| Key đang được request khác xử lý | CONCURRENT_MODIFICATION / 409 | Rollback, Retry-After: 1 |
| Record replay trỏ tới order không đọc được | IDEMPOTENCY_REPLAY_UNAVAILABLE / 409 | Không tạo order mới |
| Không có fee policy | FEE_POLICY_UNAVAILABLE / 503 | Rollback |
| Inventory/seat snapshot không phân giải được | INVENTORY_UNAVAILABLE / 409 | Rollback |
| Organizer payable âm | FEE_EXCEEDS_TICKET_SUBTOTAL / 409 | Rollback |
| Rate limit | Có thể 429 trước endpoint | Handler có thể chưa chạy |

HTTP mapping cụ thể ở BookingProblem; write rate limit được gắn vào route. 403 không được thể hiện bởi route dưới dạng permission riêng; kết quả đó, nếu có, phụ thuộc cấu hình authorization khác chưa được xác nhận trong phạm vi source đã truy vết. [BookingProblem.cs:30](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Api/BookingProblem.cs:30), [BookingProblem.cs:86](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Api/BookingProblem.cs:86)

## 7. Transaction và xử lý đồng thời

### 7.1 Thay đổi cùng transaction

- Booking database context được enlist vào UoW.
- Idempotency raw SQL dùng cùng Npgsql connection/transaction.
- Inventory metadata reader tự enlist InventoryDbContext khi thấy transaction active; ở luồng này reader dùng để đọc.
- Catalog readers được gọi qua interface nhưng implementation đã xem không enlist CatalogDbContext vào UoW này.

Vì Catalog không được chứng minh là cùng transaction, source không đảm bảo snapshot Catalog nhất quán với Booking/Inventory trong suốt checkout. Mức độ ảnh hưởng khi giá hoặc show thay đổi đồng thời cần integration test trên cấu hình DB thực tế. [InventoryItemMetadataReader.cs:31](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/InventoryItemMetadataReader.cs:31), [CatalogTicketTypeReader.cs:31](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Infrastructure/Services/CatalogTicketTypeReader.cs:31)

### 7.2 Cạnh tranh và retry

- Hai request cùng hold: row lock theo hold/actor điều phối; unique constraint trên HoldId là lớp bảo vệ cuối.
- Hai request cùng idempotency key: advisory transaction lock; request thứ hai có thể nhận InProgress, hoặc đọc Completed để replay sau khi request đầu commit.
- Retry wrapper retry toàn bộ operation khi SQLSTATE deadlock 40P01 hoặc serialization failure 40001, tạo scope mới mỗi lần. Giới hạn là ba retries sau attempt ban đầu.
- Lỗi unique HoldId không đi qua retry wrapper; handler chuyển thành OrderAlreadyCreated.
- Lỗi khác rollback rồi throw. Nếu kết nối mất đúng lúc commit, kết quả client quan sát cần kiểm chứng bằng runtime; source không chứng minh mọi tình huống mạng sẽ được client phân biệt chắc chắn.

PostgresTransactionRetry ghi rõ operation retry không được gọi provider hay tạo side effect ngoài DB; nếu cần side effect về sau thì phải dùng outbox. [PostgresTransactionRetry.cs:15](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Infrastructure/Persistence/PostgresTransactionRetry.cs:15), [PostgresTransactionRetry.cs:28](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Infrastructure/Persistence/PostgresTransactionRetry.cs:28)

## 8. API ngoài và side effect

UC11-05 không gọi PayPal, không gửi message, không publish event, không capture tiền, không tạo ticket/QR và không cập nhật trạng thái inventory. Side effect nghiệp vụ của luồng là các row order, order items, seat allocations và idempotency record trong DB transaction.

Checkout UI gọi payment API riêng sau khi đã có order. Vì vậy không được gộp order creation với PayPal approval, capture hay settlement. Timeout khi gọi API tạo order cũng không chứng minh server rollback; client nên retry cùng idempotency key để server replay kết quả nếu lần đầu đã commit.

## 9. Đối chiếu sequence diagram

Sequence diagram UC11-05 có 14 participant và 144 message. Các nhánh lỗi/replay là đường thay thế, không phải các bước luôn chạy tuần tự. [seq-UC11-05.drawio](F:/Learn/ticketing-platform/docs/diagrams/sequence/by-usecase/seq-UC11-05.drawio), [TRACEABILITY.md](F:/Learn/ticketing-platform/docs/diagrams/sequence/TRACEABILITY.md)

| Nhóm message trong diagram | Source tương ứng | Nhận xét |
|---|---|---|
| Buyer thao tác UI và gửi request | CheckoutPage.submitOrder → bookingApi.createOrder | UI là trigger phía client; backend entry là POST route |
| Authorization và rate limit | RequireAuthorization, RequireRateLimiting | Khớp; named scope/403 chưa chứng minh từ route |
| Đọc body, actor và key | CreateOrderAsync | Khớp; actor lấy từ claims |
| Idempotency acquire/replay/conflict | BookingIdempotencyStore | Khớp; replay thoát sớm khỏi luồng tạo mới |
| Lock hold và kiểm tra trạng thái | TryLockHoldAsync, guard trong handler | Khớp; 404 cho hold không thuộc actor là chủ ý che giấu |
| Catalog availability và pricing | Show checker, Catalog/Inventory readers, FeePolicyService | Diagram giản lược nhiều phép đọc, kiểm tra currency và snapshot ghế |
| Lưu order, xử lý unique violation | BookingDbContext và handler | Khớp; SaveChanges không phải commit |
| Hoàn tất idempotency và commit | CompleteAsync, CrossModuleUnitOfWork.CommitAsync | Khớp; cùng transaction |
| Đọc lại và trả response | BookingQueries.GetOrderAsync, endpoint | Khớp; 201 tạo mới, 200 replay |
| PayPal | Không có trong UC11-05 | Là use case riêng tiếp theo |

Participant DbSet trong diagram là mô tả khái quát của truy cập EF, không phải repository class riêng. Handler trực tiếp dùng BookingDbContext, raw SQL cho lock/idempotency và contract readers cho module khác.

## 10. Ví dụ minh họa và cách kiểm chứng

Dữ liệu sau là giả định, không lấy từ môi trường:
- actor: UUID-A
- hold: UUID-H, Active, còn hạn
- event currency: VND
- hold gồm hai ghế cùng ticket type
- accepted total: 1.500.000 minor units
- fee version: 3
- key: UUID-K

### 10.1 Thành công

Gửi POST /api/booking/orders với UUID-H, thông tin buyer hợp lệ, termsAccepted=true, acceptedTotal/currency/fee version khớp báo giá và Idempotency-Key UUID-K. Kết quả dự kiến: 201 Created, một order PendingPayment, hai dòng allocation tương ứng với ghế đã giữ. Không tạo PayPal attempt.

### 10.2 Giá đổi

Giữ payload nhưng gửi acceptedTotal cũ trong khi Catalog hoặc fee policy cho giá mới. Handler định giá lại, rollback, trả 409 PRICE_CHANGED với quote mới. UI hiển thị lại giá và yêu cầu buyer chấp nhận; payload đổi sẽ dùng key mới theo fingerprint phía frontend.

### 10.3 Request trùng

Gửi lại payload cùng key sau khi request đầu commit. Server tìm record Completed, đọc order của actor và trả 200 với cùng order. Nếu key giống nhưng field fingerprint khác, trả 409 IDEMPOTENCY_KEY_REUSED.

### 10.4 Hold hết hạn hoặc không thuộc actor

Nếu ExpiresAt <= dbNow, trả 409 HOLD_EXPIRED. Nếu actor không sở hữu hold, trả 404 NOT_FOUND. Cả hai nhánh không tạo order và transaction rollback.

### 10.5 Hai request đồng thời

Hai request checkout cùng hold nhưng khác key có thể cùng qua idempotency. Hold row lock và unique IX_orders_HoldId bảo vệ dữ liệu; chỉ một order được commit. Request còn lại có thể thấy order đã tồn tại hoặc thua unique constraint và nhận ORDER_ALREADY_CREATED.

### 10.6 Test hiện có và kiểm tra còn thiếu

Các test đã có được CodeGraph/source liên kết phát hiện:
- BookingPublicApiTests: hold hết hạn, show bị hủy, foreign hold và duplicate hold.
- BookingBuyerConsentTests: buyer/terms không hợp lệ, consent timestamp và replay cùng key.
- Các nhóm test khác bao gồm seat allocation, fee calculator và kiểm tra không gọi payment gateway.

Đây là danh sách test hiện hữu; không có test nào được chạy khi lập tài liệu. Nên xác nhận runtime cho cạnh tranh checkout trên Postgres, mất kết nối quanh commit, thay đổi Catalog trong lúc xử lý, replay khi TermsAccepted đổi, retention 24 giờ và cấu hình không có Postgres. [BookingPublicApiTests.cs:935](F:/Learn/ticketing-platform/production/tests/Ticketing.InventoryBooking.Tests/BookingPublicApiTests.cs:935), [BookingBuyerConsentTests.cs:117](F:/Learn/ticketing-platform/production/tests/Ticketing.InventoryBooking.Tests/BookingBuyerConsentTests.cs:117), [BookingBuyerConsentTests.cs:141](F:/Learn/ticketing-platform/production/tests/Ticketing.InventoryBooking.Tests/BookingBuyerConsentTests.cs:141)

## 11. Các điểm cần lưu ý khi review implementation

### 11.1 Sequence mô tả 403 rộng hơn điều route chứng minh

Route thể hiện RequireAuthorization và write rate limit, không thấy named permission hoặc scope requirement riêng ở khai báo route. 401 có nhánh rõ trong endpoint nếu không có actor Guid. 403 có thể phụ thuộc policy/auth middleware toàn cục, cần đọc cấu hình để kết luận.

### 11.2 TermsAccepted không nằm trong fingerprint server

ComputeOrderFingerprint gồm hold, buyer, terms version, accepted total, fee version và currency nhưng không gồm boolean TermsAccepted. Vì replay chạy trước ValidateBuyer, key đã Completed với payload còn lại giống nhau có thể replay khi boolean đổi thành false. Điều này không tạo order mới; cần xác định đây có phải semantics mong muốn và thêm test nếu cần.

### 11.3 Catalog không nằm trong UoW thể hiện ở handler

Booking và Inventory được gắn vào transaction; reader Catalog dùng context riêng theo implementation đã xem. Không nên mô tả các truy vấn Catalog là atomic với ghi order nếu chưa có cấu hình/isolation bổ sung chứng minh điều đó.

### 11.4 Cấu hình InMemory chưa chứng minh được endpoint chạy không Postgres

BookingDbContext có fallback InMemory, nhưng CrossModuleUnitOfWork cần connection string và mở Npgsql connection. Cần kiểm tra môi trường test có thay UoW hay không trước khi coi fallback là đường chạy đầy đủ.

## 12. Quy tắc nghiệp vụ rút ra

1. Một hold chỉ tạo được một order; row lock và unique constraint cùng bảo vệ quy tắc này.
2. Hold phải thuộc actor hiện tại, Active và chưa hết hạn theo giờ DB.
3. Giá authoritative đến từ Catalog và fee policy hiện hành; client quote chỉ được dùng để phát hiện thay đổi.
4. Order thành công bắt đầu ở PendingPayment, deadline kế thừa từ hold.
5. Order và idempotency completion commit cùng transaction.
6. Retry Postgres chỉ áp dụng cho lỗi deadlock/serialization và operation phải tránh side effect ngoài DB.
7. Tạo order không đồng nghĩa PayPal đã được approve/capture, tiền đã settlement hay vé đã được phát hành.
8. Sequence hữu ích để định hướng nhưng cần đối chiếu với route, handler, DI và implementation của từng reader.

## 13. Tài liệu source tham chiếu

- docs/diagrams/STUDY-GUIDE.md
- docs/diagrams/sequence/by-usecase/seq-UC11-05.drawio
- docs/diagrams/sequence/TRACEABILITY.md
- production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs
- production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateOrderHandler.cs
- production/backend/src/Modules/Ticketing.Booking/Application/Commands/BookingIdempotencyStore.cs
- production/backend/src/Ticketing.Infrastructure/Persistence/CrossModuleUnitOfWork.cs
- production/backend/src/Ticketing.Infrastructure/Persistence/PostgresTransactionRetry.cs
- production/frontend/src/checkout/CheckoutPage.tsx
- production/frontend/src/shared/bookingApi.ts


