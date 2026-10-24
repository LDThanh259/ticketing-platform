# Ticketing — kỹ thuật

> Đây là đặc tả kỹ thuật và kết quả audit tĩnh cho mã nguồn `production/`. Chữ ký có nhãn “đề xuất” chưa tồn tại. Các ví dụ là contract mục tiêu, không phải log runtime đã thu thập.

## Kiến trúc module

Mục tiêu kỹ thuật: Phát hành một vé cho mỗi admission unit đã thanh toán và quản lý QR. Dependency chung: Đề xuất: Booking, Payment event, Inventory, Notification, Identity; Admission kiểm tra vé.

~~~mermaid
flowchart LR
  Caller["Actor / module gọi"] --> Entry["API, UI hoặc worker Ticketing"]
  Entry --> UseCase["Use case theo từng feature ID"]
  UseCase --> State["Persistence / external adapter"]
  UseCase --> Dependency["Module và hạ tầng phụ thuộc"]
~~~

### Thành phần và luồng dữ liệu

| Thành phần production | Vai trò |
|---|---|
| [TicketingModuleExtensions.cs](../../production/backend/src/Modules/Ticketing.Ticketing/TicketingModuleExtensions.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |

Luồng chuẩn đi từ actor/caller qua endpoint, component hoặc worker; application/service áp quy tắc và scope; persistence/external adapter thực hiện tác dụng phụ; response hoặc event được trả/phát sau ranh giới transaction. Những feature “chưa triển khai” chỉ sử dụng sơ đồ này làm pattern đích.

### Schema dữ liệu dùng chung

Module không có EF model snapshot hiện hữu trong production. Schema đề xuất, nếu có, được ghi trong [hợp đồng chung](../00-tong-quan/hop-dong-chung.md) và từng feature; không được migrate trước khi contract, ownership và rollback được review.

### Dependency và cấu hình

- Thư viện/service/module: Đề xuất: Booking, Payment event, Inventory, Notification, Identity; Admission kiểm tra vé.
- Biến môi trường/cấu hình: ConnectionStrings__Default, Ticketing__QrSigningKeyId và private key qua secret store (đề xuất).
- Secret phải đến từ secret manager hoặc environment tại runtime, không ghi trong repo/log.


## Quy ước

Envelope, Problem Details, tiền tệ, thời gian, transaction và mã lỗi chung: [Hợp đồng chung](../00-tong-quan/hop-dong-chung.md). Nghiệp vụ: [01-nghiep-vu.md](01-nghiep-vu.md). Triển khai: [03-trien-khai.md](03-trien-khai.md).

<a id="TICKETING-001"></a>
## TICKETING-001 — Phát hành vé sau Paid

### Ví dụ contract tĩnh

Request Consumer order.paid, không có public POST phát vé:

~~~json
{
  "resourceId": "11111111-1111-1111-1111-111111111111"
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


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI — evidence LOCAL 2026-09-27, chưa staging |
| HTTP/event/job | Transactional Outbox → durable RabbitMQ queue `ticketing.ticket-issuance` → standalone worker `ticketing:payment-confirmed:rabbitmq`; **không** có public POST phát vé. Read-only: `GET /api/v1/me/tickets` |
| Auth | Endpoint đọc vé `RequireAuthorization`, owner resolve từ session — **không** nhận `actorId` từ client |
| Điểm vào | [PaymentConfirmedOutboxPublisher.cs](../../production/backend/src/Modules/Ticketing.Ticketing/Application/PaymentConfirmedOutboxPublisher.cs) → [PaymentConfirmedRabbitMqWorker.cs](../../production/backend/src/Modules/Ticketing.Ticketing/Workers/PaymentConfirmedRabbitMqWorker.cs) → [TicketIssuer.cs](../../production/backend/src/Modules/Ticketing.Ticketing/Application/TicketIssuer.cs) |
| Chữ ký | `Task<TicketIssuanceResult> IssueForPaidOrderAsync(Guid orderId, CancellationToken ct)` (thực tế, thay chữ ký đề xuất `IssueTicketsAsync`) |
| Schema liên quan | `tickets` (migration `20260927103809_InitialTicketingSchema`): FK → `order_items` ON DELETE RESTRICT, CHECK `Ordinal>0`, UNIQUE `(OrderItemId, Ordinal)` |
| Snapshot ghế (D9/D10a) | 4 cột nullable `InventoryUnitId`/`SeatLabel`/`SectionId`/`MapVersionId` (migration `20260930163229_AddTicketSeatSnapshot`), UNIQUE `(ShowId, InventoryUnitId)`. Issuer **không** tự tra Inventory/Catalog: đọc allocation qua contract Booking `IOrderSeatAllocationReader` rồi chép; dòng có allocation là vé reserved và số allocation phải bằng số vé, lệch thì dừng issuance (`OutboxPermanentException`). Vé GA giữ cả bốn cột NULL. |

### Request

Payload `payment.confirmed` do online và manual settlement ghi **cùng transaction** với transition `order → Paid`. Outbox publisher gửi persistent envelope tới `ticketing.ticket-issuance` bằng Outbox ID làm AMQP `MessageId`; Outbox chỉ được hoàn tất sau publisher confirm. Worker kiểm tra `messageId`, `eventType`, `schemaVersion` và `orderId`; chỉ lấy `orderId` làm tham chiếu, **mọi** dữ liệu còn lại đọc từ DB (order, hold, order_items), không tin payload/frontend/provider. Refund/late-success events vẫn có thể đi qua queue copy tùy chọn; ticket issuance không phụ thuộc queue copy đó.

### Response

`TicketIssuanceResult(int Created, int AlreadyIssued)` — nội bộ, không lộ ra HTTP. Vé lưu: `{id, orderItemId, ordinal, showId, actorId, status:'Issued', tokenVersion, createdAt}` với `id` = UUIDv5-SHA256 ổn định từ `(orderItemId, ordinal)`.

Lỗi nghiệp vụ hoặc envelope sai → RabbitMQ DLQ sau ACK-safe publish; lỗi tạm thời → retry queue (mặc định TTL 10s, tối đa 5 lần), sau đó DLQ. Lỗi khi Outbox publish → Outbox retry/quarantine. Idempotency: claim Inbox mới theo worker name, `SELECT ... FOR UPDATE` trên `orders`, insert vé và đánh Inbox processed cùng PostgreSQL transaction, cộng UNIQUE `(OrderItemId, Ordinal)` ở DB. Rabbit ACK chỉ sau khi transaction commit.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Nhận `payment.confirmed` từ RabbitMQ bằng manual ACK.
2. Đọc order/items authoritative.
3. Với mỗi quantity tạo ticket unit ordinal.
4. Unique OrderItemId/Ordinal tránh vé trùng.
5. Lưu tickets, `ticket.issued` Outbox event và Inbox đã xử lý cùng transaction.
6. ACK RabbitMQ sau commit; duplicate delivery trả về thành công mà không tạo vé trùng.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Module chưa có domain/service; chưa có ticket unique keys.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Ticketing/TicketingModuleExtensions.cs`; cần trace caller/callee trong acceptance.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Tạo tickets với UUID, order/item/show/owner/status/version và unique(orderItemId,ordinal); số ticket bằng tổng quantity; không phát khi order chưa Paid; replay phải trả cùng ID.

<a id="TICKETING-002"></a>
## TICKETING-002 — Xem vé và QR của khách

### Ví dụ contract tĩnh

Request GET /api/tickets; GET /api/tickets/{id}: không có request body.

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


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | CHƯA TRIỂN KHAI |
| HTTP/event/job | GET /api/tickets; GET /api/tickets/{id} |
| Auth | Đề xuất: authenticated và owner/tenant scope trừ khi đặc tả nghiệp vụ nói public. |
| Điểm vào | [TicketingModuleExtensions.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Ticketing/TicketingModuleExtensions.cs:1) — `Task<CustomerTicketView?> GetMyTicketAsync(Guid ticketId, Guid actorId, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `Task<CustomerTicketView?> GetMyTicketAsync(Guid ticketId, Guid actorId, CancellationToken ct)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

ticketId UUID; page/pageSize1..100 cho list; actor server.

### Response

200 {ticketId,showId,status,qrToken:string,validUntil:UTC};401/404.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác thực owner.
2. Lấy ticket còn quyền xem.
3. Tạo QR payload tối thiểu ticketId/showId/tokenVersion/kid/expiry.
4. Ký bằng key máy chủ; không nhúng PII.
5. Trả chi tiết và QR cho SPA; không cache public.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Chưa có tickets API hoặc QR signer.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Ticketing/TicketingModuleExtensions.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Tạo GET /api/tickets và /{id}; token ký cần key rotation với kid; chữ ký không ngăn ảnh chụp QR, chống sử dụng lại nằm ở Admission; private Cache-Control no-store.

<a id="TICKETING-003"></a>
## TICKETING-003 — Thu hồi vé khi refund hoặc hủy

### Ví dụ contract tĩnh

Request POST /api/admin/tickets/{id}/revoke:

~~~json
{
  "resourceId": "11111111-1111-1111-1111-111111111111"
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


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | CHƯA TRIỂN KHAI |
| HTTP/event/job | POST /api/admin/tickets/{id}/revoke |
| Auth | Đề xuất: authenticated và owner/tenant scope trừ khi đặc tả nghiệp vụ nói public. |
| Điểm vào | [TicketingModuleExtensions.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Ticketing/TicketingModuleExtensions.cs:1) — `Task<TicketView> RevokeTicketAsync(Guid ticketId, string reason, Guid actorId, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `Task<TicketView> RevokeTicketAsync(Guid ticketId, string reason, Guid actorId, CancellationToken ct)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

reason1..1000; id uuid; quyền tickets.revoke.

### Response

200 {ticketId,status:'Revoked',tokenVersion};403/404/409.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Nhận refund-confirmed hoặc operator được quyền kèm reason.
2. Khóa ticket.
3. Nếu đã Revoked trả trạng thái cũ; nếu CheckedIn ghi exception theo policy.
4. Mark Revoked và tăng TokenVersion.
5. Audit và phát ticket.revoked để thông báo.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Chưa có revoke workflow; không thể ngăn QR sau hoàn tiền.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Ticketing/TicketingModuleExtensions.cs`; cần trace caller/callee trong acceptance.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

MVP cho revoke ticket chưa check-in; ticket đã check-in chuyển operator review, không sửa lịch sử; Admission đọc DB trạng thái cuối cùng, không chỉ tin token còn hạn.

## Phụ lục schema DTO/model

Không nhận diện DTO C# trực tiếp cho nhóm này; contract đề xuất nằm ở từng chức năng.
