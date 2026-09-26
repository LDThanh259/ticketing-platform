# Booking — nghiệp vụ

> Phạm vi: chỉ đối chiếu mã nguồn trong `production/` tại commit `ebf425424117de0351df03be4ae81bc877f469ce`. Tài liệu ngoài production chỉ là nguồn yêu cầu hoặc lịch sử. Không có build/test/runtime được chạy trong đợt audit tĩnh này.

## Mục tiêu và ranh giới

**Actor:** Khách mua vé và quản trị viên

**Mục tiêu:** Giữ chỗ 15 phút, chuyển hold thành đơn với giá máy chủ và quyền sở hữu.

**Phụ thuộc:** Inventory, ICatalogTicketTypeReader, Identity, CrossModuleUnitOfWork; Payment/Ticketing sẽ sử dụng order.

**Rủi ro chi phối:** ~~Chưa có API tạo hold công khai và checkout/order handlers; initial migration Booking tồn tại nhưng không nằm trong luồng bootstrap hiện tại; replay TTL sai.~~
**Cập nhật 2026-09-26**: API hold/order công khai đã mount (BOOKING-003..007) và lỗi replay TTL đã sửa — xem [02-ky-thuat.md § Public Booking API](02-ky-thuat.md) và `docs/reports/2026-09-26-BACKEND-booking-public-api.md`.
**Còn lại**: initial migration Booking vẫn chưa nằm trong luồng bootstrap có kiểm soát của môi trường đích; chưa có E2E/smoke; chưa có bằng chứng thanh toán.
**Cập nhật 2026-09-26 (lần 2)**: đã lưu buyer snapshot + bằng chứng chấp thuận điều khoản vào `orders` (cùng transaction tạo order) và đã giới hạn tần suất cho 6 route public. Rate limit đang chỉ trong một tiến trình và `ReverseProxy` chưa được cấu hình cho compose. Chính sách lưu giữ/xoá PII **chưa** được định nghĩa trong repo nên chưa thể khẳng định tuân thủ pháp luật — xem `docs/reports/2026-09-26-BACKEND-booking-buyer-ratelimit-ga.md`.

**Kết luận production-ready:** Chưa. Nhóm này còn 5 chức năng P0 và 5 chức năng chưa triển khai; phải đóng các gate trong tài liệu triển khai và gắn bằng chứng runtime hiện tại trước go-live.
**Cập nhật 2026-09-26**: BOOKING-003..007 đã có code + integration test PostgreSQL, nhưng **gate go-live vẫn chưa đạt** (chưa smoke qua reverse proxy, chưa E2E, chưa có bằng chứng thanh toán). Xem [03-trien-khai.md](03-trien-khai.md).

## Danh mục chức năng

| ID | Chức năng | Ưu tiên | Trạng thái nguồn |
|---|---|---:|---|
| [BOOKING-001](#BOOKING-001) | Tạo hold cho ghế và GA | P0 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [BOOKING-002](#BOOKING-002) | Replay và xung đột idempotency hold | P0 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [BOOKING-003](#BOOKING-003) | API tạo hold công khai | P0 | ĐÃ TRIỂN KHAI (2026-09-26) |
| [BOOKING-004](#BOOKING-004) | Đọc hold của chính actor | P1 | ĐÃ TRIỂN KHAI (2026-09-26) |
| [BOOKING-005](#BOOKING-005) | Hủy hold chủ động | P1 | ĐÃ TRIỂN KHAI (2026-09-26) |
| [BOOKING-006](#BOOKING-006) | Checkout và tạo order từ hold | P0 | ĐÃ TRIỂN KHAI (2026-09-26) |
| [BOOKING-007](#BOOKING-007) | Lịch sử và chi tiết đơn của khách | P1 | ĐÃ TRIỂN KHAI (2026-09-26) |
| [BOOKING-008](#BOOKING-008) | Xác nhận hold nội bộ | P0 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |

<a id="BOOKING-001"></a>
## BOOKING-001 — Tạo hold cho ghế và GA

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách mua vé và quản trị viên, tôi cần tạo hold cho ghế và ga để giữ chỗ 15 phút, chuyển hold thành đơn với giá máy chủ và quyền sở hữu.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Nhận ShowId, danh sách inventory unit và bucket với actor máy chủ.
2. Từ chối giỏ rỗng, số lượng không dương, ghế trùng và bucket không thuộc show.
3. Gom số lượng theo TicketTypeId, so MinPerOrder/MaxPerOrder và cửa sổ bán bằng giờ DB.
4. Bắt đầu transaction chung Booking/Inventory; kiểm tra idempotency.
5. Giữ ghế theo thứ tự ID ổn định và GA bằng conditional update.
6. Nếu thiếu bất kỳ item nào rollback toàn bộ; nếu đủ ghi Hold/Items và idempotency rồi commit.
7. Trả HoldId và ExpiresAt chính xác; realtime không được làm biến kết quả commit thành thất bại.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- HandleAsync bỏ qty<=0 sau gộp, không chặn giỏ rỗng; đọc gaTicketTypeIds bằng indexer không kiểm tra thiếu; số ghế kiểm tra trên toàn giỏ và bỏ MinPerOrder; chưa có POST public.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [CreateHoldHandler.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateHoldHandler.cs:35) — `public async Task<CreateHoldResult> HandleAsync( CreateHoldRequest request, Guid actorId, CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="BOOKING-002"></a>
## BOOKING-002 — Replay và xung đột idempotency hold

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách mua vé và quản trị viên, tôi cần replay và xung đột idempotency hold để giữ chỗ 15 phút, chuyển hold thành đơn với giá máy chủ và quyền sở hữu.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Canonicalize payload tại server và tạo fingerprint.
2. Khóa advisory transaction theo scope/actor/key.
3. Cùng key khác payload trả conflict.
4. Bản ghi completed đọc hold tương ứng và trả đúng phản hồi đã lưu.
5. Hết retention thì xử lý theo policy tái sử dụng key, không trả hold cũ như mới.
6. Kết thúc transaction cả nhánh replay và conflict.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Replay dùng existing.ExpiresAt là retention 24h; RequestFingerprint optional nhưng DB NOT NULL; không xử lý retention hết hạn.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [CreateHoldHandler.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateHoldHandler.cs:214) — `private async Task<CreateHoldResult?> CheckOrInsertIdempotencyAsync( Guid actorId, string keyHash, string? requestFingerprint, DateTime dbNow, CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="BOOKING-003"></a>
## BOOKING-003 — API tạo hold công khai

**Trạng thái:** [ĐÃ TRIỂN KHAI (2026-09-26)] — route public đã mount tại `/api/booking/*`; contract chốt ở [02-ky-thuat.md § Public Booking API](02-ky-thuat.md). Gate go-live (smoke, E2E) **chưa** đạt.

**User story.** Với vai trò khách mua vé và quản trị viên, tôi cần api tạo hold công khai để giữ chỗ 15 phút, chuyển hold thành đơn với giá máy chủ và quyền sở hữu.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Nhận request đã xác thực hoặc guest theo policy rõ ràng.
2. Resolve actor không nhận actorId từ body.
3. Validate header Idempotency-Key 1..255 và body.
4. Gọi CreateHoldHandler một lần.
5. Ánh xạ lỗi về Problem Details và trả 201/replay 200.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- DI có CreateHoldHandler nhưng chỉ mount internal confirm; không có controller public tạo hold.

**Dữ liệu vào**

showId:uuid bắt buộc; seats:array<{inventoryUnitId:uuid}> bắt buộc có thể rỗng; gaItems:array<{bucketId:uuid,quantity:int32}> bắt buộc có thể rỗng; tổng items>=1; header Idempotency-Key bắt buộc.

**Dữ liệu ra**

201/200 {holdId:uuid,expiresAt:UTC,serverTime:UTC}; lỗi 400/401/403/409/429.

**Đối chiếu nguồn.** Production chưa có đường xử lý hoàn chỉnh. Luồng chuẩn và contract là đặc tả mục tiêu; tệp được dẫn là điểm tích hợp dự kiến hoặc mô hình nền. Nguồn chính: [BookingModuleExtensions.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/BookingModuleExtensions.cs:1) — `Task<IResult> CreateHoldAsync(CreateHoldRequest request, ICurrentUserContext actor, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="BOOKING-004"></a>
## BOOKING-004 — Đọc hold của chính actor

**Trạng thái:** [ĐÃ TRIỂN KHAI (2026-09-26)] — route public đã mount tại `/api/booking/*`; contract chốt ở [02-ky-thuat.md § Public Booking API](02-ky-thuat.md). Gate go-live (smoke, E2E) **chưa** đạt.

**User story.** Với vai trò khách mua vé và quản trị viên, tôi cần đọc hold của chính actor để giữ chỗ 15 phút, chuyển hold thành đơn với giá máy chủ và quyền sở hữu.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác thực actor.
2. Tìm HoldId trong phạm vi ActorId.
3. So ExpiresAt với giờ DB để tính hiệu lực.
4. Trả items và deadline, không gia hạn.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Không có API đọc hold; UI chưa có contract phục hồi giỏ.

**Dữ liệu vào**

id:uuid route, actorId:uuid từ session.

**Dữ liệu ra**

200 {id,showId,status,effectiveStatus,expiresAt,serverTime,items:[{inventoryUnitId?,bucketId?,quantity}]}; 401/404.

**Đối chiếu nguồn.** Production chưa có đường xử lý hoàn chỉnh. Luồng chuẩn và contract là đặc tả mục tiêu; tệp được dẫn là điểm tích hợp dự kiến hoặc mô hình nền. Nguồn chính: [BookingModuleExtensions.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/BookingModuleExtensions.cs:1) — `Task<HoldView?> GetHoldAsync(Guid id, Guid actorId, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="BOOKING-005"></a>
## BOOKING-005 — Hủy hold chủ động

**Trạng thái:** [ĐÃ TRIỂN KHAI (2026-09-26)] — route public đã mount tại `/api/booking/*`; contract chốt ở [02-ky-thuat.md § Public Booking API](02-ky-thuat.md). Gate go-live (smoke, E2E) **chưa** đạt.

**User story.** Với vai trò khách mua vé và quản trị viên, tôi cần hủy hold chủ động để giữ chỗ 15 phút, chuyển hold thành đơn với giá máy chủ và quyền sở hữu.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác thực chủ sở hữu.
2. Khóa hold Active.
3. Nếu Converted thì conflict; Cancelled/Expired thì trả hiện trạng.
4. Release seats đang thuộc hold và GA allocation chưa released trong một transaction.
5. Đặt hold Cancelled và commit.
6. Phát thay đổi tồn kho.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Không có cancel API, người bỏ giỏ chỉ chờ worker inventory.

**Dữ liệu vào**

id:uuid route; actor từ session.

**Dữ liệu ra**

200 {holdId,status}; 401/404/409.

**Đối chiếu nguồn.** Production chưa có đường xử lý hoàn chỉnh. Luồng chuẩn và contract là đặc tả mục tiêu; tệp được dẫn là điểm tích hợp dự kiến hoặc mô hình nền. Nguồn chính: [BookingModuleExtensions.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/BookingModuleExtensions.cs:1) — `Task<CancelHoldResult> CancelHoldAsync(Guid id, Guid actorId, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="BOOKING-006"></a>
## BOOKING-006 — Checkout và tạo order từ hold

**Trạng thái:** [ĐÃ TRIỂN KHAI (2026-09-26)] — route public đã mount tại `/api/booking/*`; contract chốt ở [02-ky-thuat.md § Public Booking API](02-ky-thuat.md). Gate go-live (smoke, E2E) **chưa** đạt.

**User story.** Với vai trò khách mua vé và quản trị viên, tôi cần checkout và tạo order từ hold để giữ chỗ 15 phút, chuyển hold thành đơn với giá máy chủ và quyền sở hữu.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Khóa hold còn hiệu lực thuộc actor.
2. Validate tên,email,điện thoại và đồng ý điều khoản.
3. Đọc giá hiện hành từng TicketType từ Catalog.
4. Snapshot đơn giá VND số nguyên và tổng quantity*unitPrice.
5. Unique HoldId bảo đảm một order; ghi order/items PendingPayment cùng transaction.
6. Trả order và deadline bằng deadline hold, không kéo dài TTL.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Chỉ có entity/DbContext orders và order_items; không có command tạo order/checkout.

**Dữ liệu vào**

holdId:uuid; buyer.fullName:string 1..200; buyer.email:string 3..254 email; buyer.phone:string 8..20; termsAccepted:true; termsVersion:string 1..64; acceptedTotal:int64>=0.

**Dữ liệu ra**

201 hoặc replay 200 {orderId,holdId,status:'PendingPayment',amountMinor:int64,currency:'VND',expiresAt,items}; 400/401/404/409 PRICE_CHANGED hoặc HOLD_EXPIRED.

**Đối chiếu nguồn.** Production chưa có đường xử lý hoàn chỉnh. Luồng chuẩn và contract là đặc tả mục tiêu; tệp được dẫn là điểm tích hợp dự kiến hoặc mô hình nền. Nguồn chính: [Order.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Domain/Order.cs:1) — `Task<OrderView> ConvertHoldToOrderAsync(Guid holdId, BuyerDetails buyer, string termsVersion, Guid actorId, string idempotencyKey, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="BOOKING-007"></a>
## BOOKING-007 — Lịch sử và chi tiết đơn của khách

**Trạng thái:** [ĐÃ TRIỂN KHAI (2026-09-26)] — route public đã mount tại `/api/booking/*`; contract chốt ở [02-ky-thuat.md § Public Booking API](02-ky-thuat.md). Gate go-live (smoke, E2E) **chưa** đạt.

**User story.** Với vai trò khách mua vé và quản trị viên, tôi cần lịch sử và chi tiết đơn của khách để giữ chỗ 15 phút, chuyển hold thành đơn với giá máy chủ và quyền sở hữu.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác thực actor.
2. Lọc mọi query bởi ActorId trước search/paging.
3. Sắp CreatedAt và Id giảm dần.
4. Trả danh sách hoặc chi tiết với payment summary, không chứa gateway secret.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Entity Order tồn tại nhưng chưa có query/API.

**Dữ liệu vào**

page:int>=1 mặc định1; pageSize:int1..100 mặc định20; id uuid cho detail.

**Dữ liệu ra**

200 {items,totalCount,page,pageSize}; detail200 OrderView; 401/404.

**Đối chiếu nguồn.** Production chưa có đường xử lý hoàn chỉnh. Luồng chuẩn và contract là đặc tả mục tiêu; tệp được dẫn là điểm tích hợp dự kiến hoặc mô hình nền. Nguồn chính: [Order.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Domain/Order.cs:1) — `Task<PagedResult<OrderView>> GetOrdersAsync(Guid actorId, int page, int pageSize, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="BOOKING-008"></a>
## BOOKING-008 — Xác nhận hold nội bộ

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách mua vé và quản trị viên, tôi cần xác nhận hold nội bộ để giữ chỗ 15 phút, chuyển hold thành đơn với giá máy chủ và quyền sở hữu.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác minh policy Admin và mạng nội bộ.
2. Mở UoW, đọc hold/items.
3. Nếu không Active hoặc đã hết hạn rollback và trả409.
4. Chuyển inventory thuộc hold thành Sold, hold thành Converted.
5. Commit và ghi kết quả audit.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Endpoint có nhưng không tạo Order/Payment; MarkSoldAsync chưa chuyển counter GA; đọc Active và cập nhật chưa có lock hold tường minh chống confirm song song.

**Dữ liệu vào**

holdId:uuid route; không body; user có role admin.

**Dữ liệu ra**

200 {holdId,status:'Converted',confirmedAt};401 {error:'unauthenticated'};404 hold_not_found;409 hold_not_active hoặc hold_expired;403/429 middleware.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [BookingInternalEndpoints.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Api/BookingInternalEndpoints.cs:34) — `public static IEndpointRouteBuilder MapBookingInternalEndpoints(this IEndpointRouteBuilder app)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.
