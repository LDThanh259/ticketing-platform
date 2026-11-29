# Đặc tả backend — Nhóm 13/14/15: Xem vé QR, vận hành cổng và check-in trực tuyến

Tài liệu thuộc gói đặc tả use case cốt lõi của báo cáo ĐATN. Danh mục UC chuẩn:
[10-core-usecase-catalog.md](../10-core-usecase-catalog.md). Chỉ dùng sequence có sẵn, không vẽ lại.

Phạm vi: 5 UC được chọn của ba nhóm cuối trong hành trình chính — xem ví vé (UC13-01), xem mã QR
(UC13-02), tạo cổng soát vé (UC14-05), phân công nhân viên (UC14-02) và quét QR/check-in trực
tuyến (UC15-01).

## 0. Phạm vi: luồng offline **không** thuộc tài liệu này

Catalog đã đóng băng: nhóm 15 có 11 UC nhưng **chỉ chọn 1** — `UC15-01` (check-in trực tuyến).
Các UC offline bị loại tường minh:

| UC bị loại | Lý do catalog ghi |
|---|---|
| `UC15-03 … UC15-06` | L3 — toàn bộ nhánh soát **ngoại tuyến**; báo cáo chỉ trình bày luồng online |
| `UC15-09` | L3 — quét khi mất mạng, thuộc nhánh offline |
| `UC15-02` | L3 — xem suất/cổng được phân công |
| `UC15-07` | L5 — kiểm tra chữ ký QR, là bước `«include»` bên trong UC15-01 |
| `UC15-08` | L5 — kiểm tra cổng và quyền phân công, cũng là bước trong UC15-01 |
| `UC15-10`, `UC15-11` | L3 — cấu hình server / quyền camera cho app Android |

Vì vậy **không có UC offline nào được đặc tả ở đây**, và UC15-07/UC15-08 được mô tả như
**bước bên trong** UC15-01 chứ không phải UC riêng.

Ghi chú trung thực: mã nguồn **có** các route offline
(`/api/admission/offline-check-in-bundles`, `/api/admission/offline-check-ins/sync`,
`/api/admission/offline-check-ins/status`) cùng các bảng `offline_check_in_bundles`,
`offline_check_in_bundle_tickets`, `offline_check_in_events`, `offline_revoked_admissions`.
Chúng tồn tại nhưng **nằm ngoài phạm vi catalog**, nên tài liệu này không mô tả.

## Sơ đồ use case của ba nhóm

### Nhóm 13 — Xem và phát hành vé QR

![Use case diagram nhóm 13 — Xem và phát hành vé QR](uc-13-1-xem-ve-qr.png)

*Nguồn: trang `13.1 · Xem và phát hành vé QR` (trang 19/42) trong [uc-full-he-thong.drawio](../../diagrams/usecase/uc-full-he-thong.drawio).*

### Nhóm 14 — Vận hành cổng và phân công soát vé

![Use case diagram nhóm 14 — Vận hành cổng và phân công soát vé](uc-14-1-van-hanh-cong.png)

*Nguồn: trang `14.1 · Vận hành cổng và phân công soát vé` (trang 20/42) trong [uc-full-he-thong.drawio](../../diagrams/usecase/uc-full-he-thong.drawio).*

### Nhóm 15 — Soát vé trực tuyến, ngoại tuyến và Android

![Use case diagram nhóm 15 — Soát vé trực tuyến](uc-15-1-soat-ve-truc-tuyen.png)

*Nguồn: trang `15.1 · Soát vé trực tuyến, ngoại tuyến và Android` (trang 21/42) trong [uc-full-he-thong.drawio](../../diagrams/usecase/uc-full-he-thong.drawio).*

---

## UC13-01 — Xem ví vé và chi tiết vé đã mua

### 1. Tóm tắt chức năng

Use case cho phép người mua xem danh sách vé của chính mình kèm trạng thái, ghế (nếu có), thông tin suất diễn và địa điểm. Danh sách phân trang bằng keyset trên `(CreatedAt, Id)` để không lệch khi có vé mới chèn vào giữa hai lần tải. Chủ sở hữu luôn được resolve từ session; client không truyền `actorId`. Endpoint không phát hành token QR — token chỉ sinh ở UC13-02.

### 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC13-01 |
| Tên | Xem ví vé và chi tiết vé đã mua |
| Mô tả | Xem danh sách vé của chính actor, phân trang keyset, kèm trạng thái vé và metadata đơn hàng đã chụp. |
| Tác nhân | Người mua vé |
| Mức độ ưu tiên | Cao |
| Tiền điều kiện | Người dùng đã đăng nhập. Vé tồn tại và thuộc actor. |
| Hậu điều kiện | Trả về `{ items, nextCursor, hasMore }`. Không ghi dữ liệu. |
| Luồng chính | 1. Client gửi `GET /api/v1/me/tickets?limit=&cursor=`.<br>2. Endpoint yêu cầu actor từ session; thiếu → 401.<br>3. Chuẩn hoá `limit`: mặc định 20, tối đa 100.<br>4. Nếu có `cursor`: giải mã; sai định dạng → trang rỗng.<br>5. Tra `CreatedAt` của vé mốc **trong scope actor**; không thấy → trang rỗng.<br>6. Nạp trang bằng keyset `CreatedAt <` hoặc `(CreatedAt =` và `Id <)`, sắp `CreatedAt` giảm dần rồi `Id` giảm dần.<br>7. Lấy `limit + 1` bản ghi để biết còn trang sau; bỏ bản ghi dư.<br>8. Gọi `IBookingTicketDataReader.GetDetailsByOrderItemIdsAsync` cho đúng các `OrderItemId` trong trang.<br>9. Ghép `TicketView` (thông tin vé + metadata đơn).<br>10. Trả `200 OK` kèm `nextCursor` (chỉ khi `hasMore`). |
| Luồng thay thế | A1. Không có `cursor`: tải trang đầu.<br>A2. `limit < 1` hoặc `null`: dùng 20; `limit > 100`: kẹp về 100.<br>A3. Trang cuối: `hasMore = false`, `nextCursor = null`.<br>A4. Cursor thuộc actor khác hoặc vé đã xoá: trả trang rỗng thay vì 404.<br>A5. Vé không có snapshot ghế (`SeatLabel = null`): vẫn trả về, không suy ra là vé GA. |
| Luồng ngoại lệ | E1. Chưa đăng nhập → 401.<br>E2. `cursor` sai định dạng → trang rỗng (không phải lỗi).<br>E3. Không có vé nào → `items = []`. |
| Quy tắc nghiệp vụ | R1. Owner scope nằm trong điều kiện SQL, không lọc sau khi đọc.<br>R2. Không endpoint nào nhận `actorId` từ client — server luôn resolve chủ vé từ session.<br>R3. Keyset `(CreatedAt, Id)` bảo đảm thứ tự ổn định; `Id` là PK nên tie-break luôn xác định.<br>R4. Vé của người khác không được tiết lộ sự tồn tại: cursor không thuộc scope trả trang rỗng.<br>R5. `Status` chuyển sang chuỗi ở memory vì EF không dịch được `ToString()` trên property có value converter.<br>R6. Danh sách **không** chứa token QR; token chỉ cấp ở UC13-02 để mỗi lần mở danh sách không phát hành token mới.<br>R7. Vé chỉ được tạo bởi consumer `payment.confirmed` (TICKETING-001); không có endpoint phát hành vé ở module này. |
| Yêu cầu phi chức năng | P1. Yêu cầu đăng nhập.<br>P2. Truy vấn `AsNoTracking` (chỉ đọc).<br>P3. Không có rate limit riêng cho route này.<br>P4. Không có cam kết hiệu năng cụ thể trong mã — **Cần xác nhận**. |

### 3. Sequence diagram

Luồng bắt đầu từ người mua đã đăng nhập khi trang ví vé gọi `GET /api/v1/me/tickets`; endpoint lấy actor từ `ICurrentUserContext`, rồi `TicketQueries.ListMyTicketsAsync` chuẩn hoá `limit`, giải mã `cursor`, tra `CreatedAt` của vé mốc trong phạm vi actor và nạp trang bằng điều kiện keyset trên `(CreatedAt, Id)`. Với các `OrderItemId` trong trang, endpoint gọi `IBookingTicketDataReader.GetDetailsByOrderItemIdsAsync` để lấy metadata đơn từ `order_items` và `orders`, rồi ghép `TicketView`. Nhánh lệch gồm `cursor` sai định dạng, cursor thuộc actor khác hoặc vé đã xoá — cả ba đều trả trang rỗng thay vì 404. Kết thúc, `TicketPageResponse` mang `nextCursor` chỉ khi `hasMore`; không có lệnh ghi nào.

![Sequence UC13-01 — Xem ví vé và chi tiết vé đã mua](../../diagrams/sequence/by-usecase/seq-UC13-01.png)

*File nguồn: [seq-UC13-01.drawio](../../diagrams/sequence/by-usecase/seq-UC13-01.drawio) — 38 message.*

### 4. Dữ liệu sử dụng

**`tickets`** là bảng duy nhất được đọc trực tiếp và chỉ ở chế độ chỉ đọc. Khoá chính `Id` đóng vai trò tie-break xác định cho keyset, còn `CreatedAt` là mốc sắp xếp chính, nên thứ tự `CreatedAt` giảm dần rồi `Id` giảm dần được suy ra hoàn toàn từ hai cột này. Điều kiện chủ sở hữu `ActorId` nằm trong mệnh đề `WHERE` chứ không lọc sau khi đọc, và được index `IX_tickets_ActorId_CreatedAt` hỗ trợ; `ShowId` có index riêng `IX_tickets_ShowId`. Ràng buộc `CHECK` trên `Status` chỉ cho `Issued` hoặc `Revoked`, `TokenVersion` bắt buộc `>= 1`, còn `Ordinal` phải `> 0` và duy nhất theo `(OrderItemId, Ordinal)`. `OrderItemId` là khoá ngoại thật tới `order_items(Id)` với hành vi `ON DELETE RESTRICT`, nên vé không thể tồn tại khi dòng đơn hàng tương ứng đã bị xoá; `InventoryUnitId` nullable mang UNIQUE partial `ux_tickets_ShowId_InventoryUnitId` theo từng suất diễn. Nhóm cột snapshot gồm `SeatLabel`, `SectionId`, `MapVersionId`, `EventName`, `ShowStartAt` và `VenueName` được sao lại lúc mua, trong đó `SeatLabel` null không được suy diễn thành vé GA. Cuối cùng, `QrIssueCount`, `LastQrIssuedAt`, `RevokedAt` và `RevokeReason` chỉ được đọc để trả về và phản ánh lịch sử thu hồi; không cột nào lưu token QR.

**`order_items`** và **`orders`** chỉ được đọc gián tiếp qua `IBookingTicketDataReader`. `order_items` cung cấp `Id` — đầu mối của `tickets.OrderItemId` — và `OrderId` trỏ sang `orders`; `orders` cung cấp `OrderId` cùng `EventName`, `ShowStartAt`, `VenueName` làm nguồn bù khi vé chưa có snapshot. Quan hệ `tickets.OrderItemId → order_items.Id` là khoá ngoại thật với hành vi RESTRICT, còn `tickets.ShowId` chỉ là tham chiếu mềm tới `shows.Id` và không có ràng buộc tương ứng ở mức cơ sở dữ liệu.

### 5. API và phân quyền

`GET /api/v1/me/tickets` do `TicketingEndpoints.ListMyTickets` tiếp nhận và chuyển sang `TicketQueries.ListMyTicketsAsync`. Route chỉ yêu cầu đăng nhập qua `RequireAuthorization()`: không có permission constant nào được kiểm tra thêm, không có rate limit riêng cho đường dẫn này, và chủ vé luôn được resolve từ `ICurrentUserContext` nên không tham số nào của client có thể chỉ định actor khác. Query gồm `limit` — mặc định 20, kẹp về 100 khi vượt trần hoặc nhỏ hơn 1 — và `cursor` không bắt buộc; phản hồi thành công là `200 OK` với `{ items, nextCursor, hasMore }`, trong đó `nextCursor` chỉ xuất hiện khi còn trang.

Về lỗi, chỉ có `401` khi session không resolve được actor. `cursor` sai định dạng, cursor trỏ tới vé đã bị xoá hoặc thuộc actor khác đều dẫn tới trang rỗng thay vì `404`, nhờ đó sự tồn tại của vé người khác không bị tiết lộ; danh sách không có vé cũng cho `items = []` chứ không phải lỗi.

Use case không ghi dữ liệu nào nên không có idempotency key và không cần concurrency control ở tầng ghi. Tính ổn định của phân trang đến từ keyset `(CreatedAt, Id)` thay cho `OFFSET`, nhờ đó vé chèn thêm giữa hai lần tải không làm lệch trang; truy vấn chạy `AsNoTracking` nên không giữ khoá và không mở transaction. Vé chỉ được tạo bởi consumer `payment.confirmed` (TICKETING-001), không có endpoint phát hành vé nào trong module này.

---

## UC13-02 — Xem mã QR của vé thuộc sở hữu

### 1. Tóm tắt chức năng

Use case cấp một token QR đã ký cho một vé thuộc actor, dùng để đối chiếu ở cổng. Token là compact JWS ES256 sinh theo yêu cầu, **không lưu DB, không cache, không log**; mỗi lần cấp sẽ tăng `TokenVersion` của vé để mọi token đã phát trước đó bị vô hiệu. Vé đã thu hồi, show đã huỷ hoặc thiếu cấu hình khoá ký đều bị từ chối trước khi ký.

### 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC13-02 |
| Tên | Xem mã QR của vé thuộc sở hữu |
| Mô tả | Cấp token QR đã ký (compact JWS ES256) cho một vé của actor, kèm `kid`, thời hạn, nhãn ghế và section. |
| Tác nhân | Người mua vé |
| Mức độ ưu tiên | Cao |
| Tiền điều kiện | Người dùng đã đăng nhập và sở hữu vé. Vé ở trạng thái `Issued`. Show chưa kết thúc và chưa bị huỷ. Khoá ký cấu hình hợp lệ (đúng một key `Active`). |
| Hậu điều kiện | Tăng `TokenVersion` và `QrIssueCount` của vé, ghi `LastQrIssuedAt`; thêm một dòng `ticket_qr_issue_audits`. Trả về token vừa ký. |
| Luồng chính | 1. Client gửi `GET /api/v1/me/tickets/{ticketId}/qr`.<br>2. Yêu cầu actor; thiếu → 401.<br>3. Tra vé theo `Id` và `ActorId`; không có → `NotFound` (404).<br>4. Vé `Revoked` → `Revoked` (409).<br>5. Kiểm tra `keyRing.IsConfigured`; sai cấu hình → `NotConfigured` (503).<br>6. Đọc lịch show; không có → `ShowUnavailable` (409); đã huỷ → `ShowCancelled` (409).<br>7. Tính `expiresAt = show.EndAt + 24 giờ`.<br>8. Mở transaction, chạy `UPDATE tickets ... RETURNING` để tăng `TokenVersion` và `QrIssueCount` với điều kiện `Status = 'Issued'`.<br>9. Không có dòng nào được cập nhật → `Revoked` (409).<br>10. Ký token bằng key `Active` (`ES256`, P-256).<br>11. Thêm `ticket_qr_issue_audits`, lưu, commit.<br>12. Trả `200 OK` với `Cache-Control: no-store` và `Pragma: no-cache`. |
| Luồng thay thế | A1. Vé đã bị thu hồi giữa hai lần đọc: `UPDATE` không khớp → trả `Revoked`, không cấp token.<br>A2. Token cũ vẫn còn hạn: vô hiệu vì `tokenVersion` trong payload không còn khớp DB.<br>A3. Đúng một key `Active`: ký; nhiều hơn một hoặc không có → `NotConfigured` (503) thay vì ký bằng key sai.<br>A4. Show không tồn tại hoặc đã huỷ: 409, không tính được hạn token.<br>A5. Vé GA: `SeatLabel = null`, `SectionId = null` trong response. |
| Luồng ngoại lệ | E1. Chưa đăng nhập → 401.<br>E2. Vé không tồn tại hoặc của người khác → 404 `NOT_FOUND`.<br>E3. Vé đã thu hồi → 409 `TICKET_REVOKED`.<br>E4. Show không còn → 409 `TICKET_SHOW_UNAVAILABLE`; show bị huỷ → 409 `SHOW_CANCELLED`.<br>E5. Thiếu khoá ký / nhiều key Active / PEM hỏng → 503 `QR_NOT_CONFIGURED`.<br>E6. Quá rate limit `ticket-qr` → 429.<br>E7. Giá trị không mong đợi rơi vào nhánh mặc định → 500 `INTERNAL_ERROR`. |
| Quy tắc nghiệp vụ | R1. Chủ vé nằm trong điều kiện SQL; vé không tồn tại và vé của người khác trả cùng 404.<br>R2. Token sinh theo yêu cầu, **không lưu DB/cache/log**; chỉ payload `ticketId`+`showId`+`tokenVersion` nên không cần bảng token.<br>R3. Mỗi lần cấp tăng `TokenVersion`; token cũ mất hiệu lực vì lệch `tokenVersion`.<br>R4. `Status = 'Issued'` là điều kiện của câu `UPDATE`; không khớp nghĩa là vé đã bị thu hồi.<br>R5. `ExpiresAt = show.EndAt + ExpiryBuffer` (mặc định 24 giờ), không phụ thuộc thời điểm cấp.<br>R6. Header `Cache-Control: no-store` + `Pragma: no-cache` vì token là bí mật của chủ vé.<br>R7. Response không chứa khoá riêng, không chứa PII, không chứa token của vé khác.<br>R8. Chữ ký dùng định dạng IEEE P1363 (`R‖S`, 64 byte), không phải DER.<br>R9. Key ring yêu cầu đúng một key `Active`; key đã rút phải khai `NotAfter`. |
| Yêu cầu phi chức năng | P1. Yêu cầu đăng nhập + rate limit `ticket-qr`.<br>P2. Thuật toán `ES256` trên đường cong P-256 (`1.2.840.10045.3.1.7`).<br>P3. `ClockSkewSeconds = 60` dùng khi verifier kiểm tra thời hạn.<br>P4. Không log token/chữ ký ở bất kỳ đâu trong `TicketQrSigner`. |

### 3. Sequence diagram

Người mua mở chi tiết vé và client gọi `GET /api/v1/me/tickets/{ticketId}/qr`. Endpoint lấy actor từ session, `TicketQrQueries.IssueAsync` tra vé theo cặp `(Id, ActorId)`, loại vé `Revoked` và kiểm tra `keyRing.IsConfigured` trước khi đọc lịch show qua `ICatalogShowScheduleReader` để loại show đã huỷ và tính `expiresAt = show.EndAt + 24 giờ`. Trong một transaction, câu `UPDATE "tickets" ... RETURNING` tăng `TokenVersion` và `QrIssueCount` với điều kiện `Status = 'Issued'`; nếu không dòng nào khớp thì kết quả là `Revoked`. `TicketQrSigner.Sign` ký compact JWS `ES256` bằng đúng một key `Active`, sau đó một dòng `ticket_qr_issue_audits` được ghi và transaction commit. Response kèm `Cache-Control: no-store`.

![Sequence UC13-02 — Xem mã QR của vé thuộc sở hữu](../../diagrams/sequence/by-usecase/seq-UC13-02.png)

*File nguồn: [seq-UC13-02.drawio](../../diagrams/sequence/by-usecase/seq-UC13-02.drawio) — 62 message.*

### 4. Dữ liệu sử dụng

**`tickets`** được đọc rồi cập nhật trong cùng một transaction. `Id` là khoá chính và cùng `ActorId` tạo thành điều kiện owner scope của câu lệnh ghi; `ShowId` là giá trị được đưa vào payload token; `Status` bị ràng buộc `CHECK` ở `Issued` hoặc `Revoked`, và câu `UPDATE` đòi đúng `Issued` để một vé đã thu hồi không thể được cấp token; `TokenVersion` có `CHECK >= 1` và tăng thêm một đơn vị mỗi lần cấp; `QrIssueCount` (NOT NULL, DEFAULT 0) tăng song song, còn `LastQrIssuedAt` được đặt bằng `CURRENT_TIMESTAMP`. `SeatLabel` và `SectionId` chỉ được đọc để trả vào response, và cặp này null khi vé là vé GA. Không cột nào lưu token hay chữ ký: payload chỉ gồm `ticketId`, `showId` và `tokenVersion`, nên việc vô hiệu token cũ hoàn toàn dựa vào so sánh `tokenVersion` giữa payload và cơ sở dữ liệu.

**`ticket_qr_issue_audits`** là bảng duy nhất được ghi mới. `Id` là khoá chính, `TicketId` là khoá ngoại thật tới `tickets(Id)` với hành vi `ON DELETE RESTRICT`, `ActorId` lưu chủ vé, `TokenVersion` lưu đúng version vừa ký và `IssuedAt` là mốc cấp. Hai index `IX_ticket_qr_issue_audits_TicketId_IssuedAt` và `IX_ticket_qr_issue_audits_ActorId_IssuedAt` phục vụ truy vết theo vé và theo người dùng. Vì lệnh `UPDATE` và lần ghi audit nằm trong cùng transaction, không tồn tại trạng thái đã tăng version mà thiếu bản ghi audit tương ứng.

**`shows`** chỉ được đọc gián tiếp qua `ICatalogShowScheduleReader` để lấy `EndAt` và cờ huỷ; `tickets.ShowId` là tham chiếu mềm tới `shows.Id` nên không có ràng buộc khoá ngoại tương ứng. Quan hệ `ticket_qr_issue_audits.TicketId → tickets.Id` là khoá ngoại thật với hành vi RESTRICT.

### 5. API và phân quyền

`GET /api/v1/me/tickets/{ticketId}/qr` do `TicketingEndpoints.GetMyTicketQr` tiếp nhận, chuyển sang `TicketQrQueries.IssueAsync` rồi `TicketQrSigner.Sign`. Route yêu cầu đăng nhập qua `RequireAuthorization()` và chịu rate limit `RequireRateLimiting("ticket-qr")`; `ticketId` là `Guid` lấy từ route, còn actor luôn resolve từ session nên không thể truy vấn vé của người khác bằng cách đoán id. Phản hồi thành công là `200 OK` với `{ ticketId, showId, token, kid, expiresAt, seatLabel, sectionId }`, kèm `Cache-Control: no-store` và `Pragma: no-cache` vì token là bí mật của chủ vé; token và chữ ký không được ghi log ở bất kỳ đâu trong `TicketQrSigner`.

Các lỗi chính gồm `401` khi thiếu session, `404 NOT_FOUND` khi vé không tồn tại hoặc thuộc người khác, `409 TICKET_REVOKED`, `409 TICKET_SHOW_UNAVAILABLE` khi show không còn, `409 SHOW_CANCELLED` khi show đã huỷ, `503 QR_NOT_CONFIGURED` khi key ring không cấu hình, thiếu hoặc có nhiều hơn một key `Active`, hoặc PEM hỏng, `500 INTERNAL_ERROR` cho giá trị rơi vào nhánh mặc định, và `429` khi vượt rate limit `ticket-qr`.

Về concurrency, mỗi lần cấp là một transaction với câu `UPDATE "tickets" ... WHERE "Id" = @ticket_id AND "ActorId" = @actor_id AND "Status" = 'Issued' RETURNING "TokenVersion", "LastQrIssuedAt"`: hai request đồng thời trên cùng vé được tuần tự hoá và mỗi lần tăng `TokenVersion` thêm một đơn vị, nên token phát trước đó lập tức lệch version và bị cổng từ chối. Use case không dùng idempotency key — cơ chế chống lặp ở đây chính là việc tăng `TokenVersion`, không phải chống phát lại — và các nhánh từ chối 404/409/503 đều rollback nên không đổi dữ liệu nào. Transaction cũng bảo đảm audit chỉ tồn tại khi token đã thực sự được cấp.

---

## UC14-05 — Tạo cổng soát vé

### 1. Tóm tắt chức năng

Use case cho phép ban tổ chức tạo một cổng soát vé thuộc một suất diễn đã được tổ chức của mình quản lý. Cổng là dữ liệu đối soát: **không có endpoint xoá**, nên việc ngừng dùng được thực hiện bằng vô hiệu hoá/kích hoạt lại. Việc tạo cổng bắt buộc MFA và phải ghi audit trong cùng transaction — nếu audit lỗi thì cổng không được tạo.

### 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC14-05 |
| Tên | Tạo cổng soát vé |
| Mô tả | Tạo mới một cổng (`gates`) cho suất diễn, có kiểm tra quyền org-scoped, chuẩn hoá mã, chống trùng và ghi audit nguyên tử. |
| Tác nhân | Ban tổ chức (owner/thành viên có quyền) |
| Mức độ ưu tiên | Cao |
| Tiền điều kiện | Người dùng đã đăng nhập, có quyền `admission.gate.manage` trong tổ chức suy ra từ show, và vượt qua policy `PrivilegedMfa`. Show tồn tại và thuộc tổ chức của người gọi. |
| Hậu điều kiện | Tạo mới một dòng `gates` với `Status = Active`, kèm một bản ghi audit `admission.gate.created`. |
| Luồng chính | 1. Client gửi `POST /api/admission/internal/shows/{showId}/gates`.<br>2. `DenyProvisioningAsync` kiểm tra MFA và quyền org-scoped; thất bại → 403 `GATE_FORBIDDEN`.<br>3. `AuthorizeShowAsync` xác nhận show thuộc tổ chức lấy từ header `X-Organization-Id`.<br>4. Kiểm tra `code` và `name` khác rỗng.<br>5. Chuẩn hoá `code` (`GateStore.NormalizeCode`) và `trim` tên; chặn `code > 64` hoặc `name > 128`.<br>6. Mở transaction.<br>7. Gọi `gates.CreateAsync(showId, code, name, actor, ...)`.<br>8. Nếu kết quả khác `Created` → rollback, 409 `GATE_CODE_DUPLICATE`.<br>9. Ghi audit `admission.gate.created` rồi commit.<br>10. Trả `200 OK` với `GateView`. |
| Luồng thay thế | A1. Trùng mã ở tầng ứng dụng: 409 mà không phụ thuộc provider.<br>A2. Hai request đồng thời cùng mã: một request thắng, request kia bắt `23505` → 409.<br>A3. `code`/`name` quá dài: 400 kèm thông điệp.<br>A4. Show thuộc tổ chức khác: từ chối ở `AuthorizeShowAsync`. |
| Luồng ngoại lệ | E1. Chưa đăng nhập / thiếu MFA / thiếu quyền → 403 `GATE_FORBIDDEN`.<br>E2. Thiếu `code` hoặc `name` → 400.<br>E3. `code > 64` hoặc `name > 128` → 400.<br>E4. Trùng mã → 409 `GATE_CODE_DUPLICATE`.<br>E5. `DbUpdateException` với SQLSTATE `23505` → 409; lỗi DB khác ném lên (không báo nhầm thành trùng mã).<br>E6. Lỗi khác trong transaction → rollback rồi ném. |
| Quy tắc nghiệp vụ | R1. Policy `PrivilegedMfa` bắt buộc cho mọi thao tác provisioning (cổng và phân công dùng chung).<br>R2. Quyền được kiểm tra **org-scoped**; tổ chức suy ra từ show, không tin `organizationId` trong body.<br>R3. Không có endpoint xoá cổng: cổng đã có lịch sử check-in là dữ liệu đối soát, nên chỉ kích hoạt/vô hiệu hoá.<br>R4. `code` được chuẩn hoá và UNIQUE theo `(ShowId, Code)`.<br>R5. Tạo cổng và ghi audit nằm trong **cùng** transaction; audit lỗi thì cổng không tồn tại.<br>R6. `AK_gates_Id_ShowId` UNIQUE `(Id, ShowId)` là khoá cho FK composite của `check_ins`/`check_in_assignments`.<br>R7. `CreatedBy` là actor từ session, không lấy từ body. |
| Yêu cầu phi chức năng | P1. Yêu cầu đăng nhập + MFA + quyền.<br>P2. Transaction nguyên tử cho cả `gates` và audit.<br>P3. Không có rate limit riêng cho route này. |

### 3. Sequence diagram

Quy trình bắt đầu từ ban tổ chức có quyền, sau khi client gửi `POST /api/admission/internal/shows/{showId}/gates` kèm header `X-Organization-Id`. `AdmissionEndpoints.CreateGateAsync` gọi `DenyProvisioningAsync` để kiểm tra policy `PrivilegedMfa` cùng quyền `admission.gate.manage` theo phạm vi tổ chức, rồi `AuthorizeShowAsync` xác nhận show thuộc tổ chức suy ra từ header. `code` và `name` được kiểm tra rỗng, chuẩn hoá bằng `GateStore.NormalizeCode` và giới hạn độ dài trước khi mở transaction. `gates.CreateAsync` ghi dòng cổng mới với `Status = Active`; nhánh trùng mã ở tầng ứng dụng hoặc SQLSTATE `23505` đều rollback và trả `GATE_CODE_DUPLICATE`, còn nhánh thành công ghi audit `admission.gate.created` rồi commit trong cùng transaction.

![Sequence UC14-05 — Tạo cổng soát vé](../../diagrams/sequence/by-usecase/seq-UC14-05.png)

*File nguồn: [seq-UC14-05.drawio](../../diagrams/sequence/by-usecase/seq-UC14-05.drawio) — 60 message.*

### 4. Dữ liệu sử dụng

**`gates`** là bảng duy nhất được ghi mới. `Id` là khoá chính; `ShowId` tham chiếu suất diễn và cùng `Code` tạo thành UNIQUE `ux_gates_ShowId_Code` trên `(ShowId, Code)`, nên cùng một suất diễn không thể có hai cổng trùng mã sau khi chuẩn hoá; `Name` bị giới hạn ở `varchar(128)`; `Status` tại thời điểm tạo luôn là `Active`; `CreatedBy` là actor lấy từ session chứ không từ body; `CreatedAt` và `UpdatedAt` được đặt cùng lúc tạo. `AK_gates_Id_ShowId` là UNIQUE `(Id, ShowId)` và chính là khoá để `check_ins` cùng `check_in_assignments` tham chiếu bằng khoá ngoại composite; index `IX_gates_ShowId_Status` phục vụ truy vấn cổng theo suất diễn và trạng thái. Không có endpoint xoá cổng, nên các dòng này chỉ chuyển giữa trạng thái kích hoạt và vô hiệu hoá, còn `Code` giữ nguyên để đối soát lịch sử.

**`shows`** chỉ được đọc qua `IShowOrganizationResolver` và `ICatalogShowScheduleReader`: `Id` định danh suất diễn, `EventId` gắn suất diễn với sự kiện và `Status` cho biết suất diễn còn hiệu lực. Việc xác minh tổ chức dựa trên suất diễn chứ không dựa vào `organizationId` trong body; `gates.ShowId` là tham chiếu mềm tới `shows.Id`, không có ràng buộc khoá ngoại.

Audit được ghi qua `IAuditLogWriter` với loại `admission.gate.created` và entity `admission_gate`, chứa id cổng vừa tạo cùng `showId`, `code`, `name`, `status`; bảng audit vật lý chưa được xác định nên không đọc trực tiếp trong use case này. Quan hệ hướng xuống gồm `check_ins."GateId"` + `"ShowId"` và `check_in_assignments."GateId"` + `"ShowId"` đều trỏ tới `gates("Id","ShowId")` với hành vi RESTRICT, nhờ đó một cổng đã có lịch sử check-in không thể bị xoá.

### 5. API và phân quyền

`POST /api/admission/internal/shows/{showId}/gates` do `AdmissionEndpoints.CreateGateAsync` xử lý. Route được bảo vệ bởi `RequireAuthorization("PrivilegedMfa")`, và trong `DenyProvisioningAsync` còn kiểm tra quyền `admission.gate.manage` theo phạm vi tổ chức; tổ chức được suy ra từ show qua `X-Organization-Id`, không tin `organizationId` trong body, và actor ghi vào `CreatedBy` cũng lấy từ session. Không có rate limit riêng cho route này. Body gồm `code` và `name`; phản hồi thành công là `200 OK` với `GateView`, không gọi provider bên ngoài.

Các lỗi gồm `400` khi thiếu `code` hoặc `name`, `400` khi `code` dài quá 64 hoặc `name` dài quá 128 ký tự, `403 GATE_FORBIDDEN` khi chưa đăng nhập, thiếu MFA hoặc thiếu quyền, và `409 GATE_CODE_DUPLICATE` khi trùng mã. `code` được chuẩn hoá bằng `GateStore.NormalizeCode` trước khi so trùng, nên hai cách viết khác nhau của cùng một mã vẫn bị phát hiện ngay ở tầng ứng dụng.

Về concurrency, hai request đồng thời cùng `(ShowId, Code)` được phân xử bởi UNIQUE `ux_gates_ShowId_Code`: một request thắng ở tầng ứng dụng, request còn lại nhận `DbUpdateException` với SQLSTATE `23505` và được ánh xạ thành `409 GATE_CODE_DUPLICATE`. Chỉ SQLSTATE `23505` mới được coi là trùng mã; các lỗi cơ sở dữ liệu khác được ném lên để không báo nhầm. Việc ghi audit nằm trong cùng transaction với lệnh tạo cổng nên không tồn tại trạng thái cổng đã tạo mà thiếu audit, và mọi lỗi giữa transaction đều rollback.

---

## UC14-02 — Phân công nhân viên cho suất và cổng

### 1. Tóm tắt chức năng

Use case cấp cho một nhân viên đã là thành viên tổ chức quyền quét vé trong một cửa sổ thời gian, cho đúng một suất diễn và một cổng. Hệ thống kiểm tra quyền org-scoped, xác minh show và cổng thuộc đúng tổ chức, giới hạn cửa sổ hiệu lực theo lịch suất diễn, rồi ghi phân công kèm audit trong cùng transaction. Cổng được khoá lại dưới transaction để bảo đảm không tạo phân công cho cổng đã đóng.

### 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC14-02 |
| Tên | Phân công nhân viên cho suất và cổng |
| Mô tả | Cấp `check_in_assignments` cho nhân viên tổ chức theo `(staff, show, gate)` trong cửa sổ hiệu lực, có kiểm tra cổng, lịch suất diễn và audit nguyên tử. |
| Tác nhân | Ban tổ chức (owner/thành viên có quyền) |
| Mức độ ưu tiên | Cao |
| Tiền điều kiện | Người dùng đã đăng nhập, có quyền `admission.assignment.manage` trong tổ chức, vượt `PrivilegedMfa`. Show thuộc tổ chức. Cổng tồn tại, `Active`, thuộc đúng show. Nhân viên là thành viên đang hoạt động của tổ chức. |
| Hậu điều kiện | Tạo mới hoặc cập nhật `check_in_assignments` (một dòng hiệu lực cho `(staff, show, gate)`), kèm audit `admission.assignment.granted`. |
| Luồng chính | 1. Client gửi `POST /api/admission/internal/assignments` với header `X-Organization-Id`.<br>2. `DenyProvisioningAsync` kiểm tra MFA và quyền; thất bại → 403.<br>3. Kiểm tra `staffUserId`, `showId`, `gateId` khác rỗng.<br>4. Xác minh nhân viên là thành viên đang hoạt động của tổ chức → 422 nếu không.<br>5. Nếu body có `organizationId` khác header → 400.<br>6. `AuthorizeShowAsync` xác nhận show thuộc tổ chức.<br>7. Tra cổng: phải tồn tại, `Active`, thuộc đúng show.<br>8. Đọc lịch show; không có → 404; đã huỷ → 409.<br>9. Tính cửa sổ: `earliest = StartAt − 4 giờ`, `latest = EndAt + 24 giờ`; mặc định `validFrom = max(now, earliest)`, `validUntil = latest`.<br>10. Nếu cửa sổ vượt khung → đòi quyền `AssignmentScheduleOverride` và `overrideReason` 10..512 ký tự.<br>11. Mở transaction.<br>12. Khoá cổng (`GateRowLock`) và kiểm tra lại `Status = Active`.<br>13. Ghi phân công với `Permission = CheckInExecute`.<br>14. Nếu đã có phân công hiệu lực thuộc tổ chức khác → 403.<br>15. Ghi audit `admission.assignment.granted` rồi commit. |
| Luồng thay thế | A1. `organizationId` trong body khác header → 400, không âm thầm bỏ qua.<br>A2. Nhân viên không phải thành viên đang hoạt động → 422 `STAFF_NOT_ACTIVE_ORG_MEMBER`.<br>A3. Show đã huỷ → 409 `SHOW_CANCELLED`; không tồn tại → 404 `SHOW_NOT_FOUND`.<br>A4. Cổng không khớp show / đã đóng / không tồn tại → `GateDenied` với mã tương ứng.<br>A5. Cửa sổ ngoài `[StartAt − 4h, EndAt + 24h]`: có quyền override + lý do hợp lệ → chấp nhận kèm `scheduleOverride = true` trong audit.<br>A6. Không có quyền override → 403 `ASSIGNMENT_WINDOW_OVERRIDE_REQUIRED` kèm `allowedFrom`/`allowedUntil`.<br>A7. `validUntil <= validFrom` → 400. |
| Luồng ngoại lệ | E1. Chưa đăng nhập / thiếu MFA / thiếu quyền → 403.<br>E2. Thiếu `staffUserId`/`showId`/`gateId` → 400.<br>E3. `organizationId` lệch header → 400.<br>E4. Nhân viên không hợp lệ → 422.<br>E5. Show không tồn tại → 404; bị huỷ → 409.<br>E6. Cổng không dùng được → 403/404 theo `GateLookup`.<br>E7. Cửa sổ không hợp lệ hoặc thiếu lý do override → 400/403.<br>E8. Phân công đã tồn tại thuộc tổ chức khác → 403 `ASSIGNMENT_OWNED_BY_ANOTHER_ORGANIZATION`. |
| Quy tắc nghiệp vụ | R1. `PrivilegedMfa` bắt buộc — cấp quyền quét vé là thao tác nâng quyền.<br>R2. Quyền kiểm tra org-scoped; tổ chức lấy từ header `X-Organization-Id`, không tin body.<br>R3. Cổng phải tồn tại, `Active` và thuộc đúng show; kiểm tra lại **dưới khoá** trong transaction.<br>R4. Cửa sổ hiệu lực mặc định nằm trong `[StartAt − 4h, EndAt + 24h]`; vượt khung cần quyền riêng.<br>R5. UNIQUE partial `ux_check_in_assignments_active_staff_show_gate` trên `(StaffUserId, ShowId, GateId) WHERE RevokedAt IS NULL`: mỗi cặp chỉ có một phân công hiệu lực.<br>R6. Phân công và audit nằm trong **cùng** transaction; audit lỗi thì phân công không tồn tại.<br>R7. Không tạo dòng mới nếu đã có phân công hiệu lực của tổ chức khác — vì `IsAssignedAsync` không lọc tổ chức, hai dòng sẽ mở quyền cho cả hai.<br>R8. Audit chỉ chứa id và scope; không có PII, không có token.<br>R9. `Permission` luôn được ghi là `CheckInExecute`, không lấy từ body. |
| Yêu cầu phi chức năng | P1. Yêu cầu đăng nhập + MFA + quyền.<br>P2. Transaction nguyên tử cho phân công và audit.<br>P3. `GateRowLock` dùng khoá `FOR SHARE`/`FOR UPDATE` tuỳ ngữ cảnh để cổng đã đóng là một mốc xác định. |

### 3. Sequence diagram

Luồng bắt đầu từ ban tổ chức khi client gửi `POST /api/admission/internal/assignments` kèm header `X-Organization-Id`. `AdmissionEndpoints.GrantAssignmentAsync` gọi `DenyProvisioningAsync` để kiểm tra `PrivilegedMfa` và quyền `admission.assignment.manage`, rồi xác minh nhân viên là thành viên đang hoạt động, show thuộc tổ chức, và cổng tồn tại, `Active`, đúng show qua `gates.ResolveAsync`. Lịch suất diễn được đọc để tính cửa sổ `[StartAt − 4 giờ, EndAt + 24 giờ]`; nếu vượt khung thì phải có quyền `AssignmentScheduleOverride` kèm `overrideReason` dài 10..512 ký tự. Dưới transaction, `GateRowLock.LockAsync` khoá cổng, kiểm tra lại `Active`, rồi `assignments.GrantAsync` ghi phân công với `Permission = CheckInExecute` và audit `admission.assignment.granted` được commit cùng transaction.

![Sequence UC14-02 — Phân công nhân viên cho suất và cổng](../../diagrams/sequence/by-usecase/seq-UC14-02.png)

*File nguồn: [seq-UC14-02.drawio](../../diagrams/sequence/by-usecase/seq-UC14-02.drawio) — 96 message.*

### 4. Dữ liệu sử dụng

**`check_in_assignments`** là bảng duy nhất được ghi mới hoặc cập nhật. `Id` là khoá chính; `StaffUserId`, `ShowId`, `GateId`, `OrganizationId` đều NOT NULL, trong đó `OrganizationId` lấy từ header và `Permission` luôn được ghi là `CheckInExecute` chứ không lấy từ body; `ValidFrom` là NOT NULL và `ValidUntil` nullable cùng xác định cửa sổ hiệu lực; `RevokedAt` null nghĩa là còn hiệu lực; `GrantedBy` là actor, còn `CreatedAt` và `UpdatedAt` được cập nhật theo lần ghi. Ràng buộc quyết định là UNIQUE partial `ux_check_in_assignments_active_staff_show_gate (StaffUserId, ShowId, GateId) WHERE RevokedAt IS NULL`: mỗi bộ ba nhân viên – suất diễn – cổng chỉ có một phân công hiệu lực, nên cấp lại là cập nhật chứ không phải chèn dòng thứ hai. Index `IX_check_in_assignments_GateId_ShowId` và `IX_check_in_assignments_OrganizationId_ShowId` phục vụ truy vấn theo cổng và theo tổ chức.

**`gates`** được đọc và khoá dưới transaction: `Id` cùng `ShowId` là điều kiện tra cứu duy nhất theo `AK_gates_Id_ShowId`, `Status` phải là `Active`, còn `Code` và `Name` chỉ dùng để hiển thị. Vì cổng bị khoá qua `GateRowLock` (`FOR SHARE` hoặc `FOR UPDATE` tuỳ ngữ cảnh), trạng thái `Active` được kiểm tra lại sau khi đã có khoá, nên một lệnh vô hiệu hoá cổng không thể commit xen vào giữa. `check_in_assignments."GateId"` + `"ShowId"` trỏ tới `gates("Id","ShowId")` bằng khoá ngoại composite với hành vi RESTRICT.

**`shows`** được đọc để lấy `StartAt`, `EndAt`, cờ huỷ và xác minh tổ chức. Audit ghi qua `IAuditLogWriter` với loại `admission.assignment.granted` và entity `admission_assignment`, chỉ chứa id và scope, kèm `scheduleOverride` cùng `overrideReason` khi dùng quyền vượt khung; bảng audit vật lý chưa xác định. `check_in_assignments.StaffUserId` và `OrganizationId` là tham chiếu mềm sang hệ thống định danh, không có khoá ngoại.

### 5. API và phân quyền

`POST /api/admission/internal/assignments` do `AdmissionEndpoints.GrantAssignmentAsync` xử lý, bảo vệ bởi `RequireAuthorization("PrivilegedMfa")` và kiểm tra quyền `admission.assignment.manage` theo tổ chức trong `DenyProvisioningAsync`; quyền vượt khung cửa sổ là `AssignmentScheduleOverride`. Tổ chức được lấy từ header `X-Organization-Id`, không tin `organizationId` trong body. Không có rate limit riêng cho route này. Body gồm `staffUserId`, `showId`, `gateId`, `validFrom?`, `validUntil?`, `organizationId?` và `overrideReason?`; phản hồi là `200 OK` hoặc `201` với `AssignmentView`.

Các lỗi gồm `400` khi thiếu `staffUserId`, `showId` hoặc `gateId`, `400` khi `organizationId` lệch header hoặc khi `validUntil` không lớn hơn `validFrom`, `422 STAFF_NOT_ACTIVE_ORG_MEMBER` khi nhân viên không phải thành viên đang hoạt động, `403` khi thiếu đăng nhập, MFA hoặc quyền, `403 ASSIGNMENT_WINDOW_OVERRIDE_REQUIRED` kèm `allowedFrom` và `allowedUntil` khi cửa sổ vượt khung mà không có quyền, `403 ASSIGNMENT_OWNED_BY_ANOTHER_ORGANIZATION` khi đã tồn tại phân công hiệu lực của tổ chức khác, `404 SHOW_NOT_FOUND` khi không có lịch show, `409 SHOW_CANCELLED` khi show đã huỷ, cùng các mã từ chối theo `GateLookup` khi cổng không dùng được.

Về concurrency, `GateRowLock.LockAsync` được gọi trước khi ghi để tuần tự hoá theo từng cổng, và `assignments.GrantAsync` trả `null` nếu phát hiện phân công hiệu lực thuộc tổ chức khác — khi đó transaction rollback và trả 403, vì `IsAssignedAsync` không lọc tổ chức nên hai dòng hiệu lực sẽ mở quyền cho cả hai tổ chức. Use case không dùng idempotency key: request lặp lại cập nhật chính phân công hiệu lực theo UNIQUE partial trên. Phân công và audit `admission.assignment.granted` nằm trong cùng transaction nên audit lỗi thì phân công không tồn tại, và không có lệnh ghi nào ngoài `check_in_assignments` cùng audit.

---

## UC15-01 — Quét QR và ghi nhận check-in trực tuyến

### 1. Tóm tắt chức năng

Use case tiếp nhận một lần quét QR tại cổng, xác minh token, đối chiếu trạng thái vé dưới khoá, chống quét lặp và ghi nhận check-in. Mọi bước — kiểm tra cổng, phân công, idempotency, xác minh chữ ký, trạng thái vé, chống trùng — chạy trong cùng một transaction với lần ghi `check_ins`, nên hoặc tất cả được commit hoặc không có gì. Kết quả bị từ chối vẫn được ghi vào bản ghi idempotency và **commit**, để retry cùng key nhận lại đúng kết quả đó thay vì quét lại.

### 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC15-01 |
| Tên | Quét QR và ghi nhận check-in trực tuyến |
| Mô tả | Xác minh token QR ES256, kiểm tra cổng/phân công/quyền, chống quét lặp và ghi `check_ins` trong một transaction duy nhất, có idempotency theo `(staff, show, key)`. |
| Tác nhân | Nhân viên soát vé |
| Mức độ ưu tiên | Cao |
| Tiền điều kiện | Nhân viên đã đăng nhập. Cổng tồn tại, `Active`, thuộc đúng show. Nhân viên có phân công còn hiệu lực cho `(show, gate)`. Show không bị huỷ. |
| Hậu điều kiện | Nếu hợp lệ: thêm một dòng `check_ins` (`Outcome = Accepted`, `CheckedInAt = dbNow`), hoàn tất bản ghi idempotency và commit. Nếu từ chối: ghi kết quả vào idempotency, commit, trả lỗi tương ứng. |
| Luồng chính | 1. Client gửi `POST /api/admission/check-ins` với `{ showId, qrToken, gateId }` và header `Idempotency-Key`.<br>2. Endpoint yêu cầu actor; thiếu → 401 `UNAUTHENTICATED`.<br>3. Đọc `Idempotency-Key` từ header.<br>4. Kiểm tra `showId`, `gateId`, `qrToken` khác rỗng.<br>5. Kiểm tra idempotency key khác rỗng và ≤ 200 ký tự.<br>6. Tính `fingerprint` từ `(showId, gateId, qrToken)`.<br>7. Mở unit of work, lấy `dbNow`, enlist `AdmissionDbContext`.<br>8. Khoá cổng (`GateRowLock`, mức chia sẻ) và kiểm tra `Status = Active`.<br>9. `CheckInAuthorizationService.AuthorizeAsync` kiểm tra phân công.<br>10. Đọc lịch show; không có → 403; đã huỷ → 409 `SHOW_CANCELLED`.<br>11. `idempotency.TryBeginAsync` — replay/used/in-progress xử lý riêng.<br>12. Lấy public key từ key ring; lỗi cấu hình → rollback + 503 `QR_KEYS_UNAVAILABLE`.<br>13. `TicketQrVerifier.Verify` với issuer/audience/clock skew 60s.<br>14. Không hợp lệ → `ExpiredToken` hoặc `InvalidToken`, commit, trả 422.<br>15. Khoá vé (`ticketGuard.LockAsync`), kiểm tra `ShowId` khớp, `State != Revoked`, `TokenVersion` khớp.<br>16. Tra `check_ins` theo `TicketId`; đã có → `AlreadyUsed(firstCheckedInAt)`, commit, 409.<br>17. Thêm `check_ins` với snapshot ghế từ vé; lưu.<br>18. Ghi kết quả vào idempotency, commit.<br>19. Ghi `scan_attempts` (audit) và metric.<br>20. Trả `200 OK` với `CheckInResponse`. |
| Luồng thay thế | A1. Cùng key + cùng fingerprint, đã hoàn tất: trả lại response gốc (`Replayed`) với status/body đã lưu.<br>A2. Cùng key nhưng fingerprint khác → 409 `IDEMPOTENCY_KEY_REUSED`.<br>A3. Key đang được xử lý → 409 `IDEMPOTENCY_IN_PROGRESS` kèm header `Retry-After: 2`.<br>A4. Vé thuộc show khác → 422 `WRONG_SHOW` (kèm `verifiedTicketId`).<br>A5. Vé đã thu hồi → 409 `TICKET_REVOKED`.<br>A6. `TokenVersion` lệch (token cũ sau khi thu hồi/phát hành lại) → 422 `INVALID_TOKEN` với `reason = BadSignature`.<br>A7. Token hết hạn → 422 `EXPIRED_TOKEN`.<br>A8. Vé đã vào cổng trước đó → 409 `TICKET_ALREADY_USED` kèm `firstCheckedInAt`.<br>A9. Show đã huỷ → 409 `SHOW_CANCELLED`.<br>A10. Cổng không tồn tại/đã đóng hoặc không có phân công → 403 `CHECKIN_FORBIDDEN`.<br>A11. Key ring lỗi cấu hình → rollback (nhả reservation) + 503 `QR_KEYS_UNAVAILABLE`. |
| Luồng ngoại lệ | E1. Chưa đăng nhập → 401 `UNAUTHENTICATED`.<br>E2. Thiếu `showId`/`gateId`/`qrToken` → 400 `VALIDATION_ERROR`.<br>E3. Thiếu `Idempotency-Key` hoặc > 200 ký tự → 400.<br>E4. Token sai chữ ký/kid lạ/malformed → 422 `INVALID_TOKEN`.<br>E5. Token hết hạn → 422 `EXPIRED_TOKEN`.<br>E6. Vé không tồn tại dưới khoá → 422 `INVALID_TOKEN` (`Malformed`).<br>E7. Chưa có phân công → 403.<br>E8. Quá rate limit `AdmissionRateLimitPolicies.CheckIn` → 429.<br>E9. Vé đã dùng → 409. |
| Quy tắc nghiệp vụ | R1. 401 chỉ dành cho staff auth; thiếu session không tiết lộ gì thêm về vé.<br>R2. `staffId` luôn lấy từ session; **không** có nhánh nào tin `staffId`/`showId` từ client.<br>R3. Cổng kiểm tra **trước** phân công: "cổng bị đóng" không bị chẩn đoán nhầm thành "chưa được gán".<br>R4. Cổng được khoá ở mức chia sẻ (`FOR SHARE`) trong chính transaction, không chỉ đọc — để lệnh vô hiệu hoá cổng không commit xen vào giữa.<br>R5. Idempotency nằm trong **cùng** transaction với lần ghi check-in; key theo `(Scope, StaffUserId, ShowId, KeyHash)`.<br>R6. Xác minh chữ ký fail-closed nhưng **phục hồi được**: lỗi key ring rollback để nhả reservation, không ghi kết quả "denied".<br>R7. Trạng thái vé là nguồn sự thật (D11): vé `Revoked` không vào; `TokenVersion` lệch coi như token không còn hiệu lực.<br>R8. Chống quét lặp: UNIQUE `IX_check_ins_TicketId` là hàng rào cuối; kiểm tra `check_ins` trước đó cho thông điệp `AlreadyUsed` kèm mốc gốc.<br>R9. Kết quả bị từ chối vẫn commit idempotency — lỗi nghiệp vụ là **kết quả** của request, không phải sự cố.<br>R10. KHÔNG log token, chữ ký hay PII; chỉ log mã kết quả và id đã chuẩn hoá.<br>R11. `Retry-After: 2` khi `IdempotencyInProgress`.<br>R12. QR **không** chứa ghế; `SeatLabel` được chép từ snapshot của vé vào `check_ins` để scanner hiển thị tại cổng. |
| Yêu cầu phi chức năng | P1. Yêu cầu đăng nhập + rate limit `CheckIn`.<br>P2. Thuật toán xác minh `ES256`; `ClockSkewSeconds = 60`.<br>P3. Khoá vé dùng chung điểm serialize với lệnh thu hồi của Ticketing (`ITicketStateGuard`).<br>P4. Enlist trước khi kiểm tra assignment để cả kiểm tra quyền lẫn ghi dùng cùng một connection.<br>P5. Ghi `scan_attempts` sau khi có kết quả, kèm `DeviceId` (header `X-Scanner-Device-Id`), IP và `CorrelationId`. |

### 3. Sequence diagram

Luồng bắt đầu khi nhân viên soát vé gửi `POST /api/admission/check-ins` với `{ showId, gateId, qrToken }` và header `Idempotency-Key`. `CheckInService.ExecuteAsync` mở unit of work và enlist `AdmissionDbContext`; `GateRowLock` khoá cổng, `CheckInAuthorizationService.AuthorizeAsync` kiểm tra phân công, lịch show loại show huỷ, `idempotency.TryBeginAsync` xử lý nhánh replay hoặc in-progress. `TicketQrVerifier.Verify` kiểm tra chữ ký `ES256` với issuer, audience, clock skew 60 giây. Dưới khoá vé qua `ITicketStateGuard`, `ShowId` được đối chiếu, `Status != Revoked` và `TokenVersion` phải khớp payload; vé đã vào cổng trước đó trả `AlreadyUsed` kèm mốc gốc. Hợp lệ thì `check_ins` được ghi, idempotency chuyển `Completed` rồi commit; `scan_attempts` và metric ghi sau.

![Sequence UC15-01 — Quét QR và ghi nhận check-in trực tuyến](../../diagrams/sequence/by-usecase/seq-UC15-01.png)

*File nguồn: [seq-UC15-01.drawio](../../diagrams/sequence/by-usecase/seq-UC15-01.drawio) — 139 message.*

### 4. Dữ liệu sử dụng

**`check_ins`** là bảng được ghi mới khi kết quả là `Accepted`. `Id` là khoá chính; `TicketId` mang UNIQUE `IX_check_ins_TicketId` và là khoá ngoại thật tới `tickets(Id)` với `ON DELETE RESTRICT`, đóng vai trò hàng rào cuối chống quét lặp; `GateId` cùng `ShowId` tạo khoá ngoại composite tới `gates(Id, ShowId)` cũng với RESTRICT; `StaffUserId` là nhân viên thực hiện; `SeatLabel` và `SectionId` được chép từ snapshot của vé; `Outcome` nhận `Accepted`, `CheckedInAt` là `dbNow`, `CorrelationId` và `SourceEventId` nullable. Ba index `IX_check_ins_GateId_ShowId`, `IX_check_ins_ShowId_GateId_CheckedInAt` và `IX_check_ins_StaffUserId_CheckedInAt` phục vụ tra soát theo cổng, suất diễn, nhân viên.

**`check_in_idempotency_records`** ghi và cập nhật trong cùng transaction với `check_ins`. `Id` là khoá chính, còn khoá nghiệp vụ là `Scope` cùng `StaffUserId`, `ShowId` và `KeyHash` với UNIQUE `ux_check_in_idempotency_Scope_Staff_Show_Key`; `Fingerprint` là hash của `(showId, gateId, qrToken)`; `Status` đi từ `Processing` sang `Completed`; `StatusCode` và `ResponseBody` lưu status HTTP cùng body JSON để replay; `CreatedAt` NOT NULL, `CompletedAt` nullable. Vì bản ghi idempotency commit cả trong nhánh từ chối, lỗi nghiệp vụ là kết quả của request chứ không phải sự cố.

**`check_in_assignments`** chỉ đọc theo `StaffUserId`, `ShowId`, `GateId` với `Permission = CheckInExecute`, `ValidFrom`, `ValidUntil`, `RevokedAt` và UNIQUE partial `ux_check_in_assignments_active_staff_show_gate ... WHERE RevokedAt IS NULL`; **`gates`** đọc và khoá chia sẻ qua `Id`/`ShowId` với `Status` phải là `Active`; **`tickets`** được khoá qua `ITicketStateGuard` và đọc `Id`, `ShowId`, `ActorId`, `Status`, `TokenVersion` cùng snapshot `SeatLabel`, `SectionId`, `EventName`, `ShowStartAt`, `VenueName`. **`scan_attempts`** ghi sau mỗi lần quét với `Id` là khoá chính, `ShowId`, `GateId`, `StaffUserId`, `Outcome` là mã `CheckInResultCode`, `TokenFingerprint` NOT NULL, `TicketId` nullable và chỉ có khi token hợp lệ, `DeviceId` từ header `X-Scanner-Device-Id`, cùng `ClientIp`, `CorrelationId`, `AttemptedAt`. `check_in_assignments.(GateId, ShowId) → gates.(Id, ShowId)` cũng là khoá ngoại thật, RESTRICT.

### 5. API và phân quyền

`POST /api/admission/check-ins` do `AdmissionEndpoints.CheckInAsync` tiếp nhận và chuyển sang `CheckInService.ExecuteAsync`. Route yêu cầu đăng nhập qua `RequireAuthorization()` và chịu rate limit `RequireRateLimiting(AdmissionRateLimitPolicies.CheckIn)`; `staffId` luôn lấy từ session, không tin `staffId` do client gửi. Request gồm header `Idempotency-Key` bắt buộc, tối đa 200 ký tự, header tuỳ chọn `X-Scanner-Device-Id` để audit, và body `{ showId, gateId, qrToken }`. Phản hồi là `200 OK` với `{ ticketId, showId, gateId, seatLabel, sectionId, checkedInAt, outcome, eventName, showStartAt, venueName }`; nhánh `Replayed` trả lại đúng status và body gốc.

Các lỗi gồm `400 VALIDATION_ERROR` khi thiếu `showId`, `gateId`, `qrToken` hoặc idempotency key rỗng hay quá dài, `401 UNAUTHENTICATED`, `403 CHECKIN_FORBIDDEN` khi cổng không dùng được hoặc chưa có phân công, `409 IDEMPOTENCY_KEY_REUSED`, `409 IDEMPOTENCY_IN_PROGRESS` kèm `Retry-After: 2`, `409 TICKET_ALREADY_USED` kèm `firstCheckedInAt`, `409 TICKET_REVOKED`, `409 SHOW_CANCELLED`, `422 INVALID_TOKEN` (có `reason`, gồm `BadSignature` khi lệch `TokenVersion`), `422 EXPIRED_TOKEN`, `422 WRONG_SHOW` kèm `verifiedTicketId`, `503 QR_KEYS_UNAVAILABLE`, và `429` khi vượt rate limit `CheckIn`.

Về concurrency, mọi bước kiểm tra và ghi nằm trong cùng một transaction: cổng được khoá chia sẻ bằng `FOR SHARE` để lệnh vô hiệu hoá cổng không commit xen vào, vé được khoá qua `ITicketStateGuard` cùng điểm serialize với lệnh thu hồi của Ticketing, và idempotency theo `(Scope, StaffUserId, ShowId, KeyHash)` với `Fingerprint` xác định request. Hai request cùng key và cùng fingerprint được tuần tự hoá nên request sau nhận lại `ResponseBody` đã lưu; cùng key khác fingerprint trả `IDEMPOTENCY_KEY_REUSED`; key đang `Processing` trả `IDEMPOTENCY_IN_PROGRESS` kèm `Retry-After: 2`. Lỗi key ring rollback để nhả reservation; nhánh từ chối nghiệp vụ ghi kết quả vào idempotency rồi commit. `scan_attempts` và metric ghi sau commit.

---

## Ghi chú chung

- **Luồng offline không được đặc tả**: catalog đóng băng chỉ chọn `UC15-01`; các UC offline bị loại
  bằng tiêu chí L3 (mục 5.1 của catalog). Tài liệu này không mô tả chúng.
- **Chống quét lặp** có hai lớp: (1) kiểm tra `check_ins` theo `TicketId` trong transaction để trả
  `AlreadyUsed` kèm mốc gốc; (2) UNIQUE `IX_check_ins_TicketId` là hàng rào cuối nếu có race.
- **Chữ ký QR**: compact JWS `ES256` / P-256, header `{"alg":"ES256","typ":"JWT","kid":...}`, chữ ký
  IEEE P1363 64 byte. Token sinh theo yêu cầu, không lưu DB; `tokenVersion` tăng mỗi lần cấp để
  vô hiệu token cũ. Vé `Revoked` không được cấp token mới.
- **Quyền**: check-in yêu cầu đăng nhập + rate limit; provisioning yêu cầu `PrivilegedMfa` và quyền
  org-scoped (`admission.gate.manage` / `admission.assignment.manage`); chủ vé luôn resolve từ session.
- **Side effects thực tế**: `check_ins` (khi Accepted), `check_in_idempotency_records` (mọi nhánh),
  `scan_attempts` (mọi lần quét), `tickets` (khi cấp QR), `ticket_qr_issue_audits` (khi cấp QR),
  `gates` và `check_in_assignments` (khi provisioning), audit qua `IAuditLogWriter`.
- Các truy vấn được mô tả bằng lời; project dùng EF Core nên báo cáo không trích lại câu lệnh SQL
  do framework sinh ra.
- Ràng buộc FK thật đã kiểm tra trên database:
  `check_ins.TicketId → tickets.Id` (RESTRICT); `check_ins.(GateId, ShowId) → gates.(Id, ShowId)`
  (RESTRICT); `check_in_assignments.(GateId, ShowId) → gates.(Id, ShowId)` (RESTRICT);
  `ticket_qr_issue_audits.TicketId → tickets.Id` (RESTRICT);
  `tickets.OrderItemId → order_items.Id` (RESTRICT).
- `tickets.ShowId`, `check_ins.StaffUserId`, `check_in_assignments.StaffUserId/OrganizationId` là tham chiếu mềm.
- Những chỗ chưa đủ căn cứ đã được đánh dấu **Cần xác nhận** thay vì suy diễn: bảng audit vật lý,
  `GateView`/`AssignmentView` chi tiết, `GateStore.NormalizeCode` cụ thể.