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
- HandleAsync bỏ qty<=0 sau gộp, không chặn giỏ rỗng; đọc gaTicketTypeIds bằng indexer không kiểm tra thiếu; số ghế kiểm tra trên toàn giỏ và bỏ MinPerOrder; chưa có POST public.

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
| Trạng thái | CHƯA TRIỂN KHAI |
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
| Trạng thái | CHƯA TRIỂN KHAI |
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
| Trạng thái | CHƯA TRIỂN KHAI |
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
- Không có cancel API, người bỏ giỏ chỉ chờ worker inventory.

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
| Trạng thái | CHƯA TRIỂN KHAI |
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

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "items": [],
    "totalCount": 1,
    "pageNumber": 1,
    "pageSize": 1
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


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | CHƯA TRIỂN KHAI |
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

Nguồn: [production/backend/src/Ticketing.Core/Models/Paging/PagedResult.cs:6](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Core/Models/Paging/PagedResult.cs:6). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `items` | `IReadOnlyList<T>` | không có required explicit; default `Array.Empty<T>()` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `totalCount` | `long` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `pageNumber` | `int` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `pageSize` | `int` | không có required explicit | Mặc định20; giới hạn đích1..100. |
