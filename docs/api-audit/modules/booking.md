# Booking

## Chức năng

1. Tạo, xem, báo giá và hủy hold tồn kho (`production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs:61-204`).
2. Tạo, xem, liệt kê, lấy receipt và hủy order (`production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs:210-370`).
3. Xác nhận hold nội bộ thành bán (held → sold) (`production/backend/src/Modules/Ticketing.Booking/Api/BookingInternalEndpoints.cs:38-156`).

Booking có hai pha chính. Hold tạm giữ ghế hoặc số lượng vé GA trong một khoảng thời gian để nhiều khách không mua cùng một chỗ; tạo hold yêu cầu `Idempotency-Key`, nên gửi lại cùng một yêu cầu có thể nhận lại hold đã tạo. Tạo order chỉ được phép khi hold còn hiệu lực và khách xác nhận tổng tiền, phí, currency và phiên bản fee policy đã báo giá. Payment chưa được gọi ở các route này. Route nội bộ chuyển giữ chỗ sang bán sau khi xác nhận tồn kho (`production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs:61-147,210-289`; `production/backend/src/Modules/Ticketing.Booking/Api/BookingInternalEndpoints.cs:64-129`).

## Endpoints

Public group `/api/booking` áp `[RequireAuthorization]` và rate-limit read/write (`production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs:37-52`). Guest checkout đang tắt theo comment `production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs:39`.

| Method / path | Handler; request → response | Lỗi/permission |
|---|---|---|
| POST `/api/booking/holds` | `CreateHoldAsync`; header bắt buộc `Idempotency-Key`; JSON gồm `showId`, danh sách seat `{inventoryUnitId}` và/hoặc GA `{bucketId,quantity}`. Trả `CreateHoldResponse` có thông tin hold/expiry và chi tiết giữ chỗ; 201 khi tạo mới, 200 khi cùng actor gửi lại cùng key và fingerprint (`production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs:61-147`). | 401 nếu chưa đăng nhập; 400 nếu key/body sai hoặc selection rỗng/ID không hợp lệ; lỗi nghiệp vụ được đóng gói qua `BookingProblem` (ví dụ inventory không thể giữ). Ghi hold, hold items và idempotency record; transaction retry chạy command trong scope mới (`production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs:73-146`). |
| GET `/api/booking/holds/{id}` | `GetHoldAsync`; actor-owned hold → `HoldResponse` (`production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs:149-163`). | 401/404; read-only. |
| GET `/api/booking/holds/{id}/quote` | `GetQuoteAsync`; path `id` là hold ID; không có body. Trả số tiền hàng, phí, tổng tiền, currency, bên chịu phí và version fee policy áp dụng để client hiển thị trước checkout (`production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs:165-179`). | 401 nếu chưa đăng nhập; hold không thuộc actor bị ẩn thành 404. Hold hết hạn/không còn quoteable trả problem theo `BookingProblem`; chỉ đọc, không khóa hay cập nhật hold. |
| DELETE `/api/booking/holds/{id}` | `CancelHoldAsync`; path `id`, không có body; trả `{HoldId,Status}` cho hold đã hủy/đóng (`production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs:181-204`). | 401 nếu chưa đăng nhập; hold không hủy được do trạng thái hiện tại trả business problem. Command đổi trạng thái hold và trả ghế/bucket về khả dụng trong cùng transaction. |
| POST `/api/booking/orders` | `CreateOrderAsync`; header `Idempotency-Key`; body có `holdId`, thông tin người mua, xác nhận điều khoản, tổng tiền/currency và version fee policy mà client chấp nhận. Trả `OrderView` chỉ của actor hiện tại; 201 tạo order, 200 replay cùng idempotency key (`production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs:210-289`). | 401 chưa đăng nhập; 400 body/key thiếu hoặc không hợp lệ. Nếu giá/phí đã thay đổi, response problem kèm tổng tiền và breakdown phía server để client xác nhận lại; lỗi không đọc được order sau commit trả trạng thái replay-unavailable thay vì giả định rollback. Ghi order/items cùng snapshot consent/pricing (`production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs:244-289`). |
| POST `/api/booking/orders/{id}/cancel` | `CancelOrderAsync`; path order → `{orderId,status:Expired}` (`production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs:313-340`). | 401/404; business conflict mapped by `BookingProblem`; owner lookup before transactional order→hold lock/recheck/release. |
| GET `/api/booking/orders` | `ListOrdersAsync`; query `page` và `pageSize`; trả trang order của actor hiện tại cùng metadata phân trang trong `OrderPageResponse` (`production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs:291-311`). | 401 chưa đăng nhập; page vượt `int.MaxValue` trả 400; các giá trị nhỏ/biên được chuẩn hóa ở query. Chỉ đọc và không làm lộ order của actor khác. |
| GET `/api/booking/orders/{id}` | `GetOrderAsync`; actor-owned `OrderView` (`production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs:342-356`). | 401/404; read-only. |
| GET `/api/booking/orders/{id}/receipt` | `GetOrderReceiptAsync`; path order ID, không body; trả biên nhận cho order đã thanh toán, bao gồm thông tin đơn hàng/người mua và dòng vé theo query projection (`production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs:358-370`). | 401 chưa đăng nhập; 404 nếu không thuộc actor hoặc không có receipt đủ điều kiện. `Cache-Control: no-store` để không lưu dữ liệu biên nhận ở cache. |
| POST `/internal/holds/{holdId}/confirm` | Inline handler; path hold ID, không body; thành công trả `{holdId,status,confirmedAt}` để caller biết hold nào đã chuyển thành bán và thời điểm xác nhận (`production/backend/src/Modules/Ticketing.Booking/Api/BookingInternalEndpoints.cs:38-47,64-135`). | Policy `Admin`; 401 nếu thiếu quyền, 404 nếu hold không tồn tại, 409 nếu hold không active/đã hết hạn/tồn kho không còn khớp hoặc có conflict. Handler lock/recheck hold và inventory trước cập nhật. |

## Luồng xử lý

Public write routes chạy qua `PostgresTransactionRetry.ExecuteInFreshScopeAsync`, tạo scope DI mới cho mỗi lần thử rồi gọi `CreateHoldHandler`, `CancelHoldHandler` hoặc `CreateOrderHandler`. Read routes gọi `BookingQueries`, truy vấn theo actor để giới hạn quyền sở hữu (`production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs:117-120,195-203,250-288,291-370`; `production/backend/src/Modules/Ticketing.Booking/Application/Queries/BookingQueries.cs:19-131`). Tạo hold chuyển lựa chọn ghế/GA tới handler để phối hợp reservation trong Inventory; tạo order lưu thông tin buyer và snapshot điều khoản/fee policy để giá đã chấp nhận không bị thay đổi theo policy tương lai. Confirm nội bộ mở cross-module unit of work, enlist `BookingDbContext`, đánh dấu inventory là sold và hold là Converted, rồi commit (`production/backend/src/Modules/Ticketing.Booking/Api/BookingInternalEndpoints.cs:59-60,112-129`).

## Schema hiện hành

Schema được dựng từ BookingDbContext và model snapshot; dấu ? là nullable, thời gian là timestamp, JSON snapshots là jsonb. Dữ liệu bên dưới là schema khai báo trong code/migrations, không phải introspection một DB runtime (production/backend/src/Modules/Ticketing.Booking/Infrastructure/Persistence/BookingDbContext.cs:10-220).

| Bảng | Cột và kiểu dữ liệu | Khóa, quan hệ, ràng buộc |
|---|---|---|
| **holds** | Id, ShowId, ActorId UUID; Status varchar(32); ExpiresAt, CreatedAt timestamptz; IdempotencyKey varchar(255)? | PK Id; index expiry, show, actor, show+expiry; giữ tham chiếu logic tới Show/Actor (BookingDbContext.cs:24-40). |
| **hold_items** | Id, HoldId UUID; InventoryUnitId UUID?; BucketId UUID?; Quantity integer; SelectionOrdinal integer? | PK Id; FK HoldId tới holds, cascade; check đúng một trong InventoryUnitId/BucketId có giá trị; index hold+bucket và thứ tự lựa chọn (BookingDbContext.cs:46-69). |
| **orders** | Id, HoldId, ActorId, FeePolicyId UUID; Status varchar(32); AmountMinor, TicketSubtotalMinor, PlatformFeeMinor, PlatformFeeRefundedMinor, VatOnFeeMinor, BuyerTotalMinor bigint; Currency varchar(10) default VND; FeeBearer varchar(24); FeePolicyVersion integer; FeeCalculationParametersJson/RefundFeeRulesJson jsonb?; FeeRoundingMode varchar(24)?; OrganizerPayableMinor bigint?; PayoutStatus varchar(32)?; PayoutReconciledAt/By, PayoutScheduledAt/By, PayoutConfirmedAt/By; PayoutReference varchar(200)?; ExpiresAt, PaidAt?, CreatedAt; EventName varchar(300)?, ShowStartAt?, VenueName varchar(200)?, VenueAddress varchar(1000)?; BuyerFullName varchar(200)?, BuyerEmail varchar(254)?, BuyerPhone varchar(20)?, TermsAccepted bool?, TermsVersion varchar(64)?, TermsAcceptedAt? | PK Id; HoldId unique và FK tới holds; FeePolicyId FK tới fee_policies; checks tiền không âm, arithmetic snapshot, payout confirmation và trạng thái hợp lệ (BookingDbContext.cs:72-138). |
| **order_items** | Id, OrderId, TicketTypeId UUID; TicketTypeName snapshot varchar; UnitPriceMinor bigint; Quantity integer | PK Id; FK OrderId tới orders; check Quantity > 0, UnitPriceMinor >= 0 (BookingDbContext.cs:163-182). |
| **order_item_seat_allocations** | Id, OrderItemId, InventoryUnitId UUID; TicketOrdinal integer; SeatLabel text; SectionId, MapVersionId UUID | PK Id; FK OrderItemId; unique ordinal và InventoryUnitId trong mỗi order item; ordinal > 0 (BookingDbContext.cs:184-202). |
| **booking_idempotency_records** | Id UUID; Scope string; ActorId UUID; KeyHash string; RequestFingerprint string; Status enum được lưu dạng string; ResourceId UUID?; ResponseStatus integer?; CreatedAt, ExpiresAt timestamptz | PK Id; unique (Scope,ActorId,KeyHash); lưu fingerprint để từ chối cùng key nhưng khác request, ResourceId/ResponseStatus để replay response. Mapping không đặt max length cho các string này, nên không ghi một giới hạn varchar suy đoán (IdempotencyRecord.cs:7-19; BookingDbContext.cs:206-220). |
| **fee_policies** | Id UUID; Version integer; Status varchar(16); EffectiveFrom timestamptz; EffectiveTo timestamptz?; FeeType varchar(24)?; PercentageRate/VatRate numeric?; FixedPerOrderMinor/MinimumFeeMinor/MaximumFeeMinor bigint?; VatEnabled bool?; RoundingMode varchar(24); CurrencyCodesJson jsonb; FeeBearer varchar(24)?; RefundFeeRulesJson jsonb?; CreatedBy/PublishedBy UUID?; CreatedAt/PublishedAt timestamptz?; ChangeNote varchar(1000)? | PK Id; unique Version; filtered unique cho một policy Active; checks cho rate, amount, VAT và khoảng giá trị (BookingDbContext.cs:140-159). |
| **booking_rate_limit_counters** | Policy, Scope, KeyHash text NOT NULL; WindowStartUnixMilliseconds bigint NOT NULL; Count integer NOT NULL | PK ghép (Policy,Scope,KeyHash,WindowStartUnixMilliseconds); check Count > 0; index WindowStartUnixMilliseconds. Bảng lưu cửa sổ giới hạn request, không phải đơn hàng/hold (20261010122000_AddSharedBookingRateLimits.cs:14-26). |

Quan hệ vật lý chính: holds → hold_items, holds → orders, orders → order_items → seat allocations; orders → fee_policies. Show, TicketType, InventoryUnit và Actor là ID tham chiếu tới module khác, không có nghĩa là FK trong Booking context. Owner-scoped order read giới hạn theo cặp (Id,ActorId) (BookingQueries.cs:53-66).

### Sơ đồ quan hệ bảng

```mermaid
erDiagram
    HOLDS ||--o{ HOLD_ITEMS : hold_id
    HOLDS ||--o| ORDERS : hold_id_unique
    FEE_POLICIES ||--o{ ORDERS : fee_policy_id
    ORDERS ||--o{ ORDER_ITEMS : order_id
    ORDER_ITEMS ||--o{ ORDER_ITEM_SEAT_ALLOCATIONS : order_item_id
    HOLDS {
        uuid id PK
        uuid show_id
        uuid actor_id
        string status
        timestamptz expires_at
    }
    HOLD_ITEMS {
        uuid id PK
        uuid hold_id FK
        uuid inventory_unit_id
        uuid bucket_id
        int quantity
    }
    ORDERS {
        uuid id PK
        uuid hold_id FK
        uuid fee_policy_id FK
        string status
        bigint buyer_total_minor
        string currency
    }
    ORDER_ITEMS {
        uuid id PK
        uuid order_id FK
        uuid ticket_type_id
        int quantity
    }
    ORDER_ITEM_SEAT_ALLOCATIONS {
        uuid id PK
        uuid order_item_id FK
        uuid inventory_unit_id
        int ticket_ordinal
    }
    FEE_POLICIES {
        uuid id PK
        int version
        string status
        jsonb currency_codes_json
    }
    BOOKING_RATE_LIMIT_COUNTERS {
        string policy PK
        string scope PK
        string key_hash PK
        bigint window_start_unix_milliseconds PK
        int count
    }
```

Sơ đồ chỉ vẽ các FK vật lý Booking khai báo. `show_id`, `ticket_type_id`, `inventory_unit_id` và `actor_id` là UUID liên module; `booking_idempotency_records` và `booking_rate_limit_counters` là bảng độc lập, không có quan hệ FK với đơn hàng. Bảng schema phía trên ghi đầy đủ các cột/kiểu/ràng buộc.

### Diễn biến schema qua migrations

Migrations dưới đây thuộc production/backend/src/Modules/Ticketing.Booking/Infrastructure/Persistence/Migrations/; mapping hiện hành là BookingDbContext và snapshot cùng thư mục.

| Mốc | Thay đổi cấu trúc |
|---|---|
| Khởi tạo | **Trước:** chưa có bảng Booking. **Sau:** có idempotency, holds, hold_items, orders, order_items; FK hold/order/item và indexes (20260823121358_InitialBookingSchema.cs:14-149). |
| Buyer consent | **Trước:** orders chưa lưu thông tin người mua/điều khoản. **Sau:** thêm BuyerFullName/Email/Phone, TermsAccepted/Version/At và check constraint cấm bản ghi chấp nhận điều khoản nửa vời (20260926173810_AddOrderBuyerConsent.cs:42-88). |
| Dữ liệu snapshot checkout | **Trước:** order phụ thuộc thông tin Catalog hiện hành để hiển thị. **Sau:** thêm EventName, ShowStartAt, VenueAddress, VenueName vào orders và TicketTypeName vào order_items để giữ ảnh chụp lúc mua (20261010075001_AddOrderCatalogSnapshots.cs:14-49). |
| Ràng buộc tài chính và trạng thái | **Trước:** DB chưa chặn đầy đủ amount/status/quantity sai và order còn trạng thái Cancelled. **Sau:** thêm check amount/status cho orders, quantity/unit price cho order_items; bỏ Cancelled khỏi tập status và chuyển dòng cũ sang Expired (20261010075627_AddOrderFinancialChecks.cs:13-16; 20261010082735_RemoveCancelledOrderStatus.cs:13-16). |
| Phân bổ ghế | **Trước:** hold item chưa lưu ordinal lựa chọn và order không có snapshot ghế. **Sau:** thêm SelectionOrdinal vào hold_items; thêm order_item_seat_allocations theo ordinal/inventory unit (20261001155110_AddOrderItemSeatAllocation.cs:14-57). |
| Bắt buộc fee snapshot | **Trước:** cột subtotal, fee, VAT, policy/version, bearer và buyer total còn cho phép NULL. **Sau:** backfill rồi đặt NOT NULL để mọi order có snapshot tính tiền (20261015154841_RequireOrderFeeSnapshot.cs:14-72). |
| Fee và payout snapshot | **Trước:** order chưa lưu đủ căn cứ phí/đối soát organizer. **Sau:** thêm tổng buyer/organizer, policy ID/version, cách tính fee, payout status/reference/scheduler/confirmer; thêm PlatformFeeRefundedMinor và check nhất quán (20261015154739_AddFeePolicySnapshots.cs:14-103; 20261015155451_TrackPlatformFeeRefund.cs:13-32). |
| Giữ lịch sử seat allocation | **Trước:** InventoryUnitId unique toàn bảng, có thể xung đột khi inventory unit được dùng lại trong lịch sử. **Sau:** unique theo cặp (OrderItemId,InventoryUnitId), đồng thời giữ unique ordinal trong từng item (20261021125947_PreserveHistoricalSeatAllocations.cs:13-25,33-53). |
| Bộ đếm rate limit dùng chung | **Trước:** chưa có bảng counter dùng chung giữa các instance API. **Sau:** tạo `booking_rate_limit_counters` với khóa ghép policy/scope/key hash/window, `Count > 0` và index cửa sổ thời gian (20261010122000_AddSharedBookingRateLimits.cs:14-26). |

## Thay đổi dữ liệu, transaction, side effect

| Endpoint/luồng | INSERT/UPDATE/DELETE và cột | Nguồn dữ liệu/điều kiện | Transaction/rollback |
|---|---|---|---|
| Create hold | INSERT holds: Id, ShowId, ActorId, Status=Active, ExpiresAt, IdempotencyKey, CreatedAt. INSERT hold_items: HoldId, InventoryUnitId hoặc BucketId, Quantity, SelectionOrdinal | Show/seat/bucket/quantity từ request đã kiểm tra; thứ tự ghế lưu vào SelectionOrdinal; idempotency key từ header/body và actor từ session (CreateHoldHandler.cs:265-303). | UoW ghi Booking + Inventory reservation + idempotency; lỗi trước commit rollback; realtime notify sau commit, best-effort (CreateHoldHandler.cs:305-330). |
| Create order | INSERT orders, order_items, order_item_seat_allocations; UPDATE holds.Status thành Converted; INSERT/complete booking_idempotency_records | Giá/fee/currency từ ticket type và fee policy được quote server-side; buyer fields/consent từ request; seat snapshot từ inventory/map, ghi theo thứ tự hold (CreateOrderHandler.cs:265-325). | Cùng UoW; unique HoldId chỉ cho một order. Lệch allocation với quantity hoặc race sẽ rollback và trả lỗi (CreateOrderHandler.cs:276-325). |
| Cancel hold/order | UPDATE orders.Status (Expired nếu pending quá hạn/cancel được phép); UPDATE holds.Status Cancelled/Expired; release inventory unit/bucket state | Chỉ owner; lock hold/order; nếu Paid/Refunded/RefundPending hoặc còn payable thì từ chối. Hold hết hạn chỉ chốt status, không release lần hai (CancelHoldHandler.cs:70-142). | Các thay đổi Booking và Inventory được commit qua UoW; nhánh lỗi trả rollback. |
| Confirm internal hold | UPDATE Inventory status/counts và hold state; transactional notification | Caller nội bộ xác nhận order/hold đang hợp lệ; inventory unit/bucket thuộc hold đó (BookingInternalEndpoints.cs:59-149). | Một cross-module UoW; PostgreSQL NOTIFY và DB changes nằm trong transaction; lỗi validation/conflict rollback (BookingInternalEndpoints.cs:112-149). |
| Rate limit cho public Booking routes | INSERT/UPSERT `booking_rate_limit_counters.Count`; khóa là Policy, Scope (actor hoặc IP), KeyHash, WindowStartUnixMilliseconds | Chỉ khi shared Postgres rate-limit store được bật; actor/IP được băm SHA-256, cửa sổ lấy theo DB clock; worker xóa counter quá retention (BookingRateLimiter.cs:79-82; PostgresBookingRateLimitStore.cs:19-86; BookingRateLimitCleanupWorker.cs:29-45). | Khi vượt budget, consume bị rollback để không tăng counter quá giới hạn; worker cleanup chạy riêng. |
| GET/list | SELECT holds/orders/items | Scope user/show kiểm tra trước truy vấn | Không có INSERT/UPDATE/DELETE. |

Side effect ngoài DB: realtime inventory availability notify sau tạo/cancel hold; không có call trực tiếp tới payment provider trong Booking endpoints. Việc gửi notification sau commit không thể rollback cùng transaction DB (CreateHoldHandler.cs:322-330).

## Chưa rõ

Các bảng Booking được nêu ở trên là những bảng trực tiếp tham gia hold/order; phần chi tiết bất biến giá nằm trong `fee_policies` và snapshot JSON của order (`production/backend/src/Modules/Ticketing.Booking/Infrastructure/Persistence/BookingDbContext.cs:72-159`). FK tới Inventory và các module khác không được khai báo trong `BookingDbContext`; đó là tham chiếu liên module được phối hợp ở handler/UoW. Database deployment state chưa được xác minh.


