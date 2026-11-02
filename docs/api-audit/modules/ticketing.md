# Ticketing

## Chức năng

1. Liệt kê vé của người dùng hiện tại theo cursor (`production/backend/src/Modules/Ticketing.Ticketing/Api/TicketingEndpoints.cs:25-51`).
2. Phát hành QR token theo yêu cầu cho một vé (`production/backend/src/Modules/Ticketing.Ticketing/Api/TicketingEndpoints.cs:31-66`).

Hai route luôn giới hạn dữ liệu theo người dùng đăng nhập: client không truyền `ActorId` để chọn người khác. Danh sách dùng cursor để phân trang; QR được lấy riêng theo ticket ID nhằm tránh đưa token vào danh sách thường. QR response được đánh dấu không cache vì token dùng để xác thực vé (`production/backend/src/Modules/Ticketing.Ticketing/Api/TicketingEndpoints.cs:39-66`).

## Endpoints

| Method / path | Handler, mục đích; request → response | Quyền, lỗi và ghi nhận |
|---|---|---|
| GET `/api/v1/me/tickets` | `ListMyTickets`; query tùy chọn `limit` và `cursor`, không có body. `items` là vé thuộc user hiện tại; `nextCursor` dùng để yêu cầu trang tiếp; `hasMore` cho biết còn dữ liệu hay không (`production/backend/src/Modules/Ticketing.Ticketing/Api/TicketingEndpoints.cs:25-27,39-51`). | Không có `UserId` từ identity → 401. Query dùng actor lấy từ principal đăng nhập, vì vậy không thể yêu cầu danh sách của user khác bằng query parameter. Không ghi dữ liệu (`production/backend/src/Modules/Ticketing.Ticketing/Api/TicketingEndpoints.cs:39-51`). |
| GET `/api/v1/me/tickets/{ticketId}/qr` | `GetMyTicketQr`; `ticketId` trên path, không có body. Query layer kiểm tra vé thuộc actor hiện tại rồi phát hành QR view/token; response được trả nguyên dạng thành công do `TicketQrQueries.IssueAsync` (`production/backend/src/Modules/Ticketing.Ticketing/Api/TicketingEndpoints.cs:31-34,53-66`). | Không đăng nhập → 401. Outcome không thành công được chuyển thành `TicketingProblem` (status/problem code do query outcome cung cấp). Gửi `Cache-Control: no-store` và `Pragma: no-cache` để browser/proxy không lưu token (`production/backend/src/Modules/Ticketing.Ticketing/Api/TicketingEndpoints.cs:53-66`). |

## Luồng và schema

Routes gọi TicketQueries và TicketQrQueries; TicketQuery đọc vé theo actor/cursor. QR query xác thực quyền sở hữu, cấp token dựa trên token version và ghi audit/count theo query implementation (production/backend/src/Modules/Ticketing.Ticketing/Api/TicketingEndpoints.cs:39-66). Vé chính được tạo trong issuance flow khi order đủ điều kiện, không phải trong list endpoint.

| Bảng | Cột và kiểu lưu | Khóa, quan hệ, constraint/index |
|---|---|---|
| **tickets** | Id, OrderItemId, ShowId, ActorId UUID; Ordinal, TokenVersion integer; Status varchar(32); EventName varchar(300)?, ShowStartAt timestamptz?, VenueName varchar(200)?; InventoryUnitId, MapVersionId, SectionId UUID?; SeatLabel text?; QrIssueCount bigint default 0; LastQrIssuedAt timestamptz?; RevokedAt timestamptz?; RevokeReason varchar(64)?; CreatedAt timestamptz | PK Id; unique (OrderItemId,Ordinal); FK OrderItemId tới bảng Booking `order_items` (principal được loại khỏi migration Ticketing nhưng FK vẫn được tạo); index (ActorId,CreatedAt), ShowId; check Ordinal > 0, Status ∈ Issued/Revoked, TokenVersion >= 1 (TicketingDbContext.cs:30-74). |
| **ticket_issuance_failures** | OrderId UUID; AttemptCount integer; LastErrorCode varchar(128); LastFailedAt timestamptz | PK OrderId; lưu retry/failure theo order, migration không khai báo FK tới Booking (20261011012656_AddTicketIssuanceFailureTracking.cs:14-24). |
| **ticket_qr_issue_audits** | Id, TicketId, ActorId UUID; TokenVersion integer; IssuedAt timestamptz | PK Id; FK TicketId tới tickets với RESTRICT; indexes (ActorId,IssuedAt), (TicketId,IssuedAt) (20261011023102_AddTicketQrIssueAudit.cs:14-43). |

`OrderItemId` có FK vật lý tới `Booking.order_items`; Ticketing tham chiếu principal đã loại khỏi migration generation, không sở hữu bảng Booking. `ShowId`/`ActorId` và inventory/map snapshot IDs là tham chiếu logic. Snapshot chi tiết schema hiện hành nằm cạnh TicketingDbContext.

### Sơ đồ quan hệ bảng

```mermaid
erDiagram
    TICKETS ||--o{ TICKET_QR_ISSUE_AUDITS : ticket_id
    ORDER_ITEMS ||--o{ TICKETS : order_item_id_fk_booking_owned
    TICKETS {
        uuid id PK
        uuid order_item_id
        uuid actor_id
        uuid show_id
        int token_version
        string status
    }
    TICKET_QR_ISSUE_AUDITS {
        uuid id PK
        uuid ticket_id FK
        uuid actor_id
        int token_version
        timestamptz issued_at
    }
    TICKET_ISSUANCE_FAILURES {
        uuid order_id PK
        int attempt_count
        string last_error_code
        timestamptz last_failed_at
    }
    ORDER_ITEMS {
        uuid id PK
        uuid order_id
        int quantity
    }
```

Trong sơ đồ, `tickets.order_item_id` có FK vật lý tới Booking (bảng do module khác sở hữu); `ticket_issuance_failures.order_id` không có FK. Chi tiết tất cả cột/kiểu và ràng buộc nằm trong bảng schema ngay phía trên.

### Diễn biến schema qua migrations

| Mốc | Thay đổi cấu trúc |
|---|---|
| Khởi tạo | **Trước:** chưa có bảng Ticketing. **Sau:** tạo tickets, unique (OrderItemId,Ordinal), FK tới Booking order item và index actor/order-item/show (20260927103809_InitialTicketingSchema.cs:33-72). |
| Snapshot ghế | **Trước:** vé chưa giữ snapshot ghế/map và không phân biệt ghế theo show. **Sau:** thêm InventoryUnitId, MapVersionId, SeatLabel, SectionId và unique theo show/seat unit (20260930163229_AddTicketSeatSnapshot.cs:14-47). |
| Thu hồi vé | **Trước:** ticket row chưa lưu thời điểm/lý do revoke. **Sau:** thêm RevokedAt, RevokeReason và index show/status (20261002090000_AddTicketRevocation.cs:22-42). |
| Dữ liệu snapshot và QR | **Trước:** ticket chưa lưu tên event/show/venue để hiển thị lịch sử và chưa đếm lần phát hành QR. **Sau:** thêm snapshot fields, thời điểm và số lần cấp QR (20261011012228_AddTicketSnapshotsQrAudit.cs:14-46). |
| Theo dõi phát hành thất bại | **Trước:** lỗi phát hành ticket không có bảng trạng thái retry riêng. **Sau:** tạo ticket_issuance_failures, PK OrderId, AttemptCount/LastErrorCode/LastFailedAt (20261011012656_AddTicketIssuanceFailureTracking.cs:14-24). |
| Audit QR | **Trước:** ticket chỉ có counter, chưa lưu từng lần ai xin QR. **Sau:** tạo ticket_qr_issue_audits, FK TicketId và index actor/ticket theo thời gian (20261011023102_AddTicketQrIssueAudit.cs:14-43). |

Schema hiện hành của tickets ở production/backend/src/Modules/Ticketing.Ticketing/Persistence/TicketingDbContext.cs:30-74; các migration được lưu trong Persistence/Migrations/.

## Thay đổi dữ liệu và side effect

| Endpoint | Thay đổi DB | Nguồn/điều kiện và transaction |
|---|---|---|
| GET vé của tôi | Chỉ SELECT tickets theo ActorId/cursor | Không INSERT/UPDATE/DELETE (TicketingEndpoints.cs:39-48). |
| GET cấp QR | UPDATE tickets.TokenVersion = TokenVersion + 1, QrIssueCount = QrIssueCount + 1, LastQrIssuedAt = CURRENT_TIMESTAMP với điều kiện Id + ActorId + Status=Issued; INSERT ticket_qr_issue_audits (TicketId,ActorId,TokenVersion,IssuedAt) | Ticket phải thuộc actor, chưa revoke, show tồn tại/không bị hủy và signing key đã cấu hình. QR được ký từ ticket/show/version và hết hạn theo thời điểm kết thúc show cộng buffer (TicketQrQueries.cs:73-139). |
| Background issuance/failure | INSERT tickets hoặc ticket_issuance_failures; columns theo schema hiện hành | Order phải đủ điều kiện; không chạy trong hai route GET này, do issuance worker/service quản lý. |

Trong PostgreSQL, UPDATE ticket và INSERT audit QR nằm cùng transaction; nếu vé bị revoke giữa bước đọc và UPDATE thì không có row RETURNING, transaction rollback và endpoint trả outcome revoked (TicketQrQueries.cs:103-139). Token ký là output trả về, không lưu token QR dạng plaintext trong bảng. Response HTTP được cấm cache (TicketingEndpoints.cs:62-64).

## Chưa rõ

Tên và kiểu từng property trong `TicketView`/QR view, cùng thuật toán ký token, thuộc query/application layer; route chỉ cho thấy outcome được chuyển thành HTTP response và header chống cache. Các cột DB được cập nhật khi cấp QR đã liệt kê cụ thể ở trên (`production/backend/src/Modules/Ticketing.Ticketing/Api/TicketingEndpoints.cs:39-66`; `production/backend/src/Modules/Ticketing.Ticketing/Application/TicketQrQueries.cs:73-160`).


