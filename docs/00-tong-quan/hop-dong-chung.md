# Contract chung, giả định và nguyên tắc triển khai

## Hiện trạng transport

Controller phần lớn dùng `ApiResponse<T>`: success:boolean, data:T|null, errorCode:int|null, message:string|null, timestamp:UTC. Null field có thể xuất hiện; không suy omitted nếu chưa kiểm serializer. `ManualJsonFormatting=true` dùng System.Text.Json trực tiếp có thể ra PascalCase; contract bàn giao chọn `false` và camelCase. Xem [production/backend/src/Ticketing.Core/Models/Responses/ApiResponse.cs:10](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Core/Models/Responses/ApiResponse.cs:10).

Lỗi theo [production/backend/src/Ticketing.Infrastructure/Middleware/ApiProblem.cs:9](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Infrastructure/Middleware/ApiProblem.cs:9):

```json
{"type":"https://httpstatuses.com/409","title":"Conflict","status":409,"code":1009,"message":"Conflict","correlationId":"audit-example","detail":"Chi tiết lỗi nghiệp vụ"}
```

Mẫu chỉ minh họa cấu trúc. Số code phải lấy bảng BusinessErrorCodes bên dưới; không lấy con số trong ví dụ nếu thay đổi mapping. Lỗi hiện tại của Map/Media và internal confirm còn khác envelope: tài liệu từng endpoint ghi rõ; đội triển khai phải thống nhất bằng thay đổi contract có kiểm thử, không sửa client giả định ngầm.

## Quy tắc API đề xuất

- POST tạo mới trả201; replay trả200 cùng resource/result; DELETE idempotent trả200 hoặc204 nhất quán theo endpoint.
- UUID malformed400; chưa đăng nhập401; thiếu quyền403; tài nguyên không thuộc scope404; conflict trạng thái/version/idempotency409; validation Map422; rate limit429; lỗi nội bộ500; upstream502.
- Tên lỗi chữ hoa trong gói việc là semantic đề xuất, chưa có int được cấp. Cần cấp duy nhất từ BusinessErrorCodes khi triển khai và đồng bộ client.
- Tất cả route nhận body JSON phải có giới hạn body theo chức năng. Danh sách page>=1, pageSize1..100 là quy tắc đích; chưa phải mọi API đã áp.
- Cookie mutation cần X-XSRF-TOKEN khớp XSRF-TOKEN và trusted origin. Provider webhook có exception CSRF riêng nhưng xác thực chữ ký thay thế.
- Idempotency key scope theo actor+operation, không dùng key toàn cục. Fingerprint do server canonicalize, không tin chuỗi client cung cấp.

## Tiền và thời gian

Giả định bàn giao MVP: VND lưu số nguyên đồng, amountMinor:int64>=0 và không có fraction; đơn giá Catalog hiện decimal nên phải reject phần lẻ hoặc có quyết định chuyển đổi rõ ràng. Không tự nhân100 trong domain. Chỉ adapter provider chuyển sang đơn vị mà hợp đồng VNPAY yêu cầu, có fixture sandbox xác nhận.

Tiền tệ đã mở rộng thành danh mục có kiểm soát, nhưng **không có tỷ giá quy đổi**: mỗi sự kiện mang đúng một `events.Currency` (varchar(10), NOT NULL, default `'VND'`), áp cho MỌI loại vé của sự kiện đó; `TicketType` cố tình không lưu currency nên trạng thái "vé khác tiền tệ trong cùng sự kiện" không biểu diễn được chứ không chỉ là bị validate. Danh mục hợp lệ do [CurrencyCatalog.cs](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Core/Money/CurrencyCatalog.cs) khai báo: VND (0 chữ số, mặc định), USD, EUR, GBP (2 chữ số). `TicketType.Price` vẫn là decimal(18,2) ở đơn vị lớn; `amountMinor` là số nguyên đơn vị nhỏ của currency sự kiện (VND ×1, loại 2 chữ số ×100, làm tròn half-away-from-zero), nên dữ liệu VND sẵn có đọc/ghi y hệt. Client gửi `acceptedCurrency` chỉ để so sánh, không bao giờ được ghi vào order; order, payment attempt, webhook/capture và refund đều giữ amount+currency do server tính. Đổi currency sau khi sự kiện đã có đơn trả `EventCurrencyChangeLocked` (3020); currency không hợp lệ trả `EventCurrencyNotSupported` (3019). Cổng thanh toán phải từ chối trước khi gọi provider nếu không hỗ trợ currency của order (`currency_not_supported`): VNPay chỉ nhận VND, PayPal adapter chỉ qua được loại 2 chữ số vì nó format/parse cứng ×100.

Tổng order = tổng quantity × unitPriceMinor bằng phép toán kiểm tra overflow. Phí/discount mặc định0 cho MVP đến khi có requirement được chấp nhận; không tạo promotion engine. Giá do server đọc; client acceptedTotal chỉ để phát hiện giá đổi.

Timestamp UTC. TTL hold15phút từ DB `NOW()`, không từ browser. Hết hạn tại expiresAt<=dbNow. Không gia hạn hold ở MVP. Payment success tới muộn → LateSuccessRefundPending, không chiếm lại inventory. Refund không tự mở bán lại inventory.

## Quyền và concurrency

Actor nội bộ luôn lấy từ ICurrentUserContext/session đã xác minh. Không đồng nhất external Keycloak sub với users.id. Permission UI chỉ điều khiển hiển thị. Ownership phải áp trước mọi query/mutation theo ID.

Các chức năng cùng ghi hold/inventory/order phải có cùng thứ tự khóa: hold → buckets/units theo ID ổn định; mọi caller phải tuân theo để tránh deadlock. Không await gọi provider hoặc gửi email khi đang giữ DB transaction. Outbox bền vững phải cùng transaction với trạng thái nghiệp vụ; NOTIFY/SignalR là best effort và snapshot là đường phục hồi.

## Mô hình đích phần chưa có

Các bảng sau là schema đề xuất, chưa phải migration đã tồn tại:

| Bảng | Cột chính và kiểu | Khóa/ràng buộc/index |
|---|---|---|
| payment_attempts | id uuid, order_id uuid, actor_id uuid, provider text, provider_ref varchar(128), amount_minor bigint, currency varchar(3), status varchar(32), expires_at timestamptz, created_at timestamptz | PK id; FK order_id→orders; unique provider/provider_ref; amount>=0; index status/expires_at |
| payment_provider_events | id uuid, attempt_id uuid, provider_event_key varchar(255), payload_json jsonb, received_at timestamptz, result varchar(64) | PK id; FK attempt; unique provider_event_key theo provider; index attempt_id |
| payment_exceptions | id uuid, attempt_id uuid, type varchar(64), amount_minor bigint, status varchar(32), created_at timestamptz | PK id; FK attempt; unique attempt/type; index status/created_at |
| refunds | id uuid, attempt_id uuid, amount_minor bigint, currency varchar(3), status varchar(32), reason varchar(1000), provider_ref varchar(128) nullable, created_by uuid, created_at timestamptz | PK id; FK attempt; một full refund active/succeeded cho attempt; idempotency key unique theo scope |
| tickets | id uuid, order_item_id uuid, ordinal int, show_id uuid, actor_id uuid, status varchar(32), token_version int, created_at timestamptz, inventory_unit_id uuid nullable, seat_label text nullable, section_id uuid nullable, map_version_id uuid nullable (D9) | PK id; FK order_item; unique(order_item_id,ordinal); unique(show_id,inventory_unit_id) chỉ khi inventory_unit_id IS NOT NULL; index(actor_id,created_at),show_id |
| check_ins | id uuid, ticket_id uuid, show_id uuid, staff_id uuid, gate_id varchar(64), checked_in_at timestamptz | PK id; FK ticket; unique ticket_id; index(show_id,checked_in_at) |
| map_versions | id uuid, venue_id uuid, schema_version int, version int, snapshot_json jsonb, published_at timestamptz | PK id; unique(venue_id,version); immutable sau published |
| notification_delivery_jobs | id uuid, notification_id uuid, channel varchar(32), state varchar(32), attempt int, next_attempt_at timestamptz, lease_until timestamptz nullable, provider_ref text nullable | PK id; FK notification; unique(notification_id,channel); index(state,next_attempt_at) |

Order/OrderItem hiện có nhưng cần buyer/acceptance fields và khả năng truy ngược từng unit: không phát vé chỉ bằng hạng vé/quantity nếu không biết seat nào đã Sold. FK xuyên module là quyết định migration explicit; không suy có FK chỉ vì cùng GUID.

Bốn cột ghế của `tickets` (D9) nullable: vé GA giữ NULL, vé reserved được `TicketIssuer` chép từ allocation của Booking. Migration additive, không có dữ liệu vé cũ phải ghi lại.

Liên kết ghế–vé (D10a, chốt 2026-09-30) nằm ở Booking: `hold_items.SelectionOrdinal` (thứ tự khách chọn ghế, dòng GA để NULL) và bảng `order_item_seat_allocations(id, order_item_id, ticket_ordinal, inventory_unit_id)` — CHECK `ticket_ordinal > 0`, UNIQUE `(order_item_id, ticket_ordinal)`, UNIQUE `inventory_unit_id`, FK `order_item_id` cascade. Ghi trong cùng transaction tạo order và sống sót sau khi hold bị reclaim. Dòng GA không có allocation. Metadata (`SeatLabel`, `SectionId`, `MapVersionId`) chụp lúc tạo order qua contract `IInventoryItemMetadataReader` / `ICatalogShowMapReader`; thiếu section hoặc map version thì dừng tạo order. `TicketIssuer` đọc allocation qua contract Booking `IOrderSeatAllocationReader`, đối chiếu số allocation với số vé rồi chép snapshot — không tra `Show.MapVersionId` hiện tại. Đưa ghế vào read/check-in contract theo D1 (đã chốt) nhưng phần đọc ở check-in chưa có; ghế không nằm trong QR (D5).

Provider ACK/signature fields và key rotation phải được chốt bằng tài liệu merchant được phép dùng; repo production chưa có đủ fixture/hợp đồng để điền chính xác mọi mã gateway. Gói Payment ghi domain contract đầy đủ nhưng adapter vẫn có dependency bắt buộc này.

## Mã lỗi hiện có

Nguồn authoritative: [production/backend/src/Ticketing.Core/Resources/BusinessErrorCodes.cs:1](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Core/Resources/BusinessErrorCodes.cs:1).

| Tên | Giá trị hiện tại |
|---|---|
| ValidationError | 1001 |
| Unauthorized | 1002 |
| Forbidden | 1003 |
| NotFound | 1004 |
| Conflict | 1009 |
| RateLimited | 1429 |
| InternalError | 1500 |
| BadGateway | 1502 |
| InvalidToken | 2001 |
| TokenExpired | 2002 |
| UserNotFound | 2003 |
| SessionExpired | 2004 |
| CsrfInvalid | 2005 |
| UserLocked | 2006 |
| UserBlocked | 2007 |
| EventNotFound | 3001 |
| EventCancelled | 3002 |
| EventNotEditable | 3003 |
| EventNotPublishable | 3004 |
| ShowNotFound | 3005 |
| ShowTimeOutOfEventRange | 3006 |
| ShowNotEditable | 3007 |
| TicketTypeNotFound | 3008 |
| TicketTypeCapacityImmutable | 3009 |
| TicketTypeInvalidSalesWindow | 3010 |
| TicketTypeMinMaxOrderInvalid | 3011 |
| VenueNotFound | 3012 |
| MediaBannerNotFound | 3013 |
| SeatMapSectionNotFound | 3014 |
| SeatMapSectionCapacityExceeded | 3015 |
| EventNotOwned | 3016 |
| EventAlreadyPublished | 3017 |
| InvalidEventStatusTransition | 3018 |
| EventCurrencyNotSupported | 3019 |
| EventCurrencyChangeLocked | 3020 |
| SeatAlreadyLocked | 4001 |
| SeatNotAvailable | 4002 |
| TicketSoldOut | 5001 |
| InventoryHoldExpired | 5002 |
| PaymentFailed | 6001 |
| PaymentDeclined | 6002 |
| TicketAlreadyScanned | 7001 |
| InvalidQrCode | 7002 |
| EmailSendFailed | 8001 |
| TemplateNotFound | 8002 |
| NotificationNotFound | 8003 |
| ScheduledTimeInPast | 8004 |
| MediaNotFound | 9001 |
| MediaInvalidContentType | 9002 |
| MediaFileTooLarge | 9003 |
| MediaUploadSessionExpired | 9004 |
| MediaUploadSessionAborted | 9005 |
| MediaPartMissing | 9006 |
| MediaTranscodeFailed | 9007 |

Booking hiện có enum riêng tại [production/backend/src/Modules/Ticketing.Booking/Application/Commands/BookingErrorCode.cs:7](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/BookingErrorCode.cs:7); các ordinal không được coi là code HTTP public. Chưa có public adapter để mapping enum→BusinessErrorCodes.
