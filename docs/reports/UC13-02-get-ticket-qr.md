# UC13-02 — Xem mã QR của vé thuộc sở hữu

## 1. Tóm tắt chức năng

Người mua đã đăng nhập yêu cầu token QR cho một vé của chính mình. Ticketing kiểm tra ownership, trạng thái vé, cấu hình signing key và trạng thái show; token hết hạn tại thời điểm kết thúc show cộng expiry buffer (mặc định 24 giờ). Với PostgreSQL, một transaction nguyên tử tăng TokenVersion/QrIssueCount, ghi LastQrIssuedAt và thêm audit issuance trước khi trả token ký; cấp lại token làm các QR cũ không còn hợp lệ. Response được đánh dấu no-store, còn endpoint chịu rate limit riêng.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC13-02 |
| Name | Xem mã QR của vé thuộc sở hữu |
| Description | Cấp token QR có chữ ký cho vé Issued thuộc về người dùng hiện tại. |
| Actors | Người mua vé đã đăng nhập. |
| Priority | **Cần xác nhận** — catalog use case không ghi priority. |
| Trigger | GET `/api/v1/me/tickets/{ticketId:guid}/qr` |
| Preconditions | Route yêu cầu authorization; ticket thuộc user hiện tại và Issued; QR signing key được cấu hình; show tồn tại và chưa bị hủy. |
| Postconditions | Trả ticketId/showId/token/kid/expiresAt cùng seat snapshot; tăng token version và ghi issuance audit. |
| Basic flow | Resolve actor → đọc ticket theo ticketId + actor → kiểm tra Revoked và key ring → đọc lịch show → tính expiresAt → atomically tăng version/counter → ký token → lưu audit → commit → trả response no-store. |
| Alternative flow | Gọi lại endpoint cấp token mới, tăng version lần nữa và làm token trước đó không khớp version hiện tại. |
| Exception flow | 401 không resolve được user ID; 404 vé không tồn tại hoặc không thuộc actor; 409 vé Revoked, show không khả dụng hoặc show đã hủy; 503 signing chưa cấu hình; 429 rate limit; lỗi ngoài dự kiến trả 500 theo Problem Details chung. |
| Business rules | Không nhận actor ID từ request. Chỉ vé Issued được ký. Expiry = Show.EndAt UTC + `ExpiryBuffer` (mặc định 24 giờ). Token không được lưu trong database; chỉ lưu metadata audit, tokenVersion tăng để vô hiệu hóa token cũ. |
| Non-functional requirements | ES256 signing key thuộc Ticketing; response headers `Cache-Control: no-store`, `Pragma: no-cache`; route dùng rate-limit policy `ticket-qr`; audit và update token version commit trong cùng transaction relational. |

## 3. Sequence diagram

![UC13-02 — Xem mã QR của vé thuộc sở hữu](../diagrams/sequence/by-usecase/seq-UC13-02.png)

File chỉnh sửa: [seq-UC13-02.drawio](../diagrams/sequence/by-usecase/seq-UC13-02.drawio).

## 4. Bảng dữ liệu liên quan

### tickets — ownership, trạng thái và bộ đếm QR

Ticket query dùng projection; update relational dùng điều kiện actor/status trong cùng câu UPDATE.

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK; vé được yêu cầu |
| ActorId | uuid | NOT NULL; ownership filter; không FK Identity |
| ShowId | uuid | NOT NULL; ID Catalog dùng đọc lịch; không FK được cấu hình |
| Status | varchar(32) | NOT NULL; CHECK Issued/Revoked; chỉ update khi Issued |
| TokenVersion | integer | NOT NULL; CHECK >= 1; tăng mỗi lần cấp QR |
| SeatLabel | text NULL | Snapshot được trả về |
| SectionId | uuid NULL | Snapshot được trả về |
| QrIssueCount | bigint | NOT NULL; DEFAULT 0; tăng mỗi lần cấp QR |
| LastQrIssuedAt | timestamptz NULL | Gán `CURRENT_TIMESTAMP` trong PostgreSQL |
| Indexes | — | PK Id; index (ActorId, CreatedAt); UNIQUE (OrderItemId, Ordinal); index ShowId; UNIQUE partial (ShowId, InventoryUnitId) khi InventoryUnitId IS NOT NULL; index (ShowId, Status) |

Ticket row còn có FK `OrderItemId → order_items(Id)` ON DELETE RESTRICT; `OrderItemId` không được query trong luồng cấp QR. `ShowId`/`ActorId` không có FK.

### ticket_qr_issue_audits — lịch sử phát hành/cấp lại QR

Token/JWS không được lưu tại bảng này.

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK |
| TicketId | uuid | NOT NULL; FK `tickets(Id)` ON DELETE RESTRICT |
| ActorId | uuid | NOT NULL; actor đang cấp token; không FK Identity |
| TokenVersion | integer | NOT NULL; version dùng ký lần này |
| IssuedAt | timestamptz | NOT NULL; lấy từ `LastQrIssuedAt` database |
| Indexes | — | (TicketId, IssuedAt); (ActorId, IssuedAt) |

### shows — lịch và trạng thái show được đọc qua Catalog contract

Catalog chỉ chiếu Id, StartAt, EndAt, Status; không materialize full entity.

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK; lookup bằng Ticket.ShowId |
| StartAt, EndAt | timestamptz | NOT NULL theo entity; show schedule dùng EndAt tính expiry |
| Status | varchar(32) | NOT NULL; enum ShowStatus lưu dạng string; kiểm tra Cancelled |
| Indexes / relationship | — | PK Id; index EventId và (EventId, StartAt); EventId FK `events(Id)` ON DELETE CASCADE. Ticket.ShowId không FK tới shows |

Quan hệ vật lý: audit.TicketId → tickets.Id; tickets.OrderItemId → order_items.Id. `tickets.ShowId` và ActorId là ID liên module không có FK được cấu hình. Catalog show được truy cập qua `ICatalogShowScheduleReader`, không qua join database từ Ticketing.

## 5. Mapping hành động người dùng và database

### 5.1 Cấp token QR → GET `/api/v1/me/tickets/{ticketId:guid}/qr`

- Handler: `TicketingEndpoints.GetMyTicketQr`.
- Access: `RequireAuthorization` + rate-limit policy `ticket-qr`; actor resolve từ `ICurrentUserContext.UserId`.
- Request: route `ticketId` là Guid; không có body.
- Response: 200 `{ ticketId, showId, token, kid, expiresAt, seatLabel, sectionId }`; headers `Cache-Control: no-store`, `Pragma: no-cache`.
- Errors: 401 user ID không hợp lệ; 404 `NOT_FOUND` cho ticket không tồn tại/không thuộc actor; 409 `TICKET_REVOKED`, `TICKET_SHOW_UNAVAILABLE`, `SHOW_CANCELLED`; 429 bị rate limit; 503 `QR_NOT_CONFIGURED`; 500 `INTERNAL_ERROR` cho lỗi ngoài dự kiến.
- Trình tự: `SELECT` projection từ `tickets` theo Id + ActorId; nếu không có row trả cùng 404 để không lộ ownership. Nếu Revoked hoặc key chưa sẵn sàng dừng trước khi ghi. Catalog contract query `shows` theo ShowId để lấy StartAt/EndAt/Status; show không tồn tại hoặc Cancelled trả 409. Tính expiresAt từ EndAt UTC + expiry buffer, gọi signer để ký Compact JWS.

~~~sql
-- Đọc ticket và lịch show; hai query đi qua module contracts riêng.
SELECT "Id", "ShowId", "Status", "TokenVersion", "SeatLabel", "SectionId"
FROM tickets
WHERE "Id" = @ticketId AND "ActorId" = @actorId;

SELECT "StartAt", "EndAt", "Status"
FROM shows
WHERE "Id" = @showId;
~~~

- Với relational database: mở transaction; chạy UPDATE có điều kiện `Id + ActorId + Status='Issued'`, tăng TokenVersion và QrIssueCount, set LastQrIssuedAt=`CURRENT_TIMESTAMP`, trả version/time mới. Nếu không có row cập nhật, rollback và trả `TICKET_REVOKED` (trạng thái có thể đã đổi sau lần đọc đầu). Ký token bằng version mới; insert `ticket_qr_issue_audits`; SaveChanges rồi commit. Transaction/row update serialize cấp lại QR với revoke trên cùng ticket row; lỗi trước commit rollback cả update và audit. Nếu không relational, dùng EF tracked update và SaveChanges theo nhánh InMemory.

~~~sql
BEGIN;
UPDATE tickets
SET "TokenVersion" = "TokenVersion" + 1,
    "QrIssueCount" = "QrIssueCount" + 1,
    "LastQrIssuedAt" = CURRENT_TIMESTAMP
WHERE "Id" = @ticketId AND "ActorId" = @actorId AND "Status" = 'Issued'
RETURNING "TokenVersion", "LastQrIssuedAt";

INSERT INTO ticket_qr_issue_audits
  ("Id", "TicketId", "ActorId", "TokenVersion", "IssuedAt")
VALUES (@auditId, @ticketId, @actorId, @newTokenVersion, @lastQrIssuedAt);
COMMIT;
~~~

- Transaction/lock/rollback: query show và kiểm tra key diễn ra trước transaction ghi. UPDATE điều kiện tạo row lock trong transaction; audit nằm cùng transaction. Khi response không thành công trước commit, update/audit không được giữ lại. Token chỉ trả sau commit thành công.
