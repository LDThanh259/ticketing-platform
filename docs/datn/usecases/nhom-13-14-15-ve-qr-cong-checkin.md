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

![Sequence UC13-01 — Xem ví vé và chi tiết vé đã mua](../../diagrams/sequence/by-usecase/seq-UC13-01.png)

*File nguồn: [seq-UC13-01.drawio](../../diagrams/sequence/by-usecase/seq-UC13-01.drawio) — 38 message.*

### 4. Bảng dữ liệu liên quan

**`tickets`** — chỉ đọc.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` | `uuid` | PK |
| `OrderItemId` | `uuid` | NOT NULL, FK → `order_items(Id)` ON DELETE RESTRICT |
| `Ordinal` | `integer` | NOT NULL, CHECK `> 0`; UNIQUE `(OrderItemId, Ordinal)` |
| `ShowId` | `uuid` | NOT NULL, index `IX_tickets_ShowId` |
| `ActorId` | `uuid` | NOT NULL, index `IX_tickets_ActorId_CreatedAt` |
| `Status` | `varchar(32)` | NOT NULL, CHECK ∈ {`Issued`,`Revoked`} |
| `TokenVersion` | `integer` | NOT NULL, CHECK `>= 1` |
| `CreatedAt` | `timestamptz` | NOT NULL — khoá keyset |
| `InventoryUnitId` | `uuid` | NULL, UNIQUE partial `ux_tickets_ShowId_InventoryUnitId` |
| `SeatLabel` / `SectionId` | `text` / `uuid` | NULL — ghế nếu vé reserved |
| `MapVersionId` | `uuid` | NULL — snapshot sơ đồ lúc mua |
| `EventName` / `ShowStartAt` / `VenueName` | `varchar(300)` / `timestamptz` / `varchar(200)` | NULL — snapshot trên vé |
| `QrIssueCount` / `LastQrIssuedAt` | `bigint` / `timestamptz` | NOT NULL DEFAULT 0 / NULL |
| `RevokedAt` / `RevokeReason` | `timestamptz` / `varchar(64)` | NULL |

**`order_items`** — đọc gián tiếp qua `IBookingTicketDataReader` để lấy metadata đơn.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` | `uuid` | PK |
| `OrderId` | `uuid` | NOT NULL, FK → `orders(Id)` |

**`orders`** — đọc gián tiếp, cung cấp `OrderId`, `EventName`, `ShowStartAt`, `VenueName` khi vé chưa có snapshot.

Quan hệ: `tickets.OrderItemId → order_items.Id` (FK thật, RESTRICT); `tickets.ShowId` là tham chiếu mềm.

### 5. Mapping hành động người dùng và database

#### 5.1. GET /api/v1/me/tickets

- **Method/đường dẫn:** `GET /api/v1/me/tickets`
- **Handler:** `TicketingEndpoints.ListMyTickets` → `TicketQueries.ListMyTicketsAsync`
- **Quyền truy cập:** `RequireAuthorization()`; actor từ `ICurrentUserContext`.
- **Request (query):** `limit` (mặc định 20, tối đa 100), `cursor`.
- **Response:** `200 OK` với `{ items, nextCursor, hasMore }`.
- **Lỗi:** 401.

Các bước theo thứ tự:

1. **Actor và chuẩn hoá limit.**

```csharp
// Tương đương: bước 1
if (user.UserId is not Guid actor) return Results.Unauthorized();
var page = await queries.ListMyTicketsAsync(actor, limit, cursor, ct);

// trong TicketQueries
var effectiveLimit = limit is null or < 1 ? 20 : Math.Min(limit.Value, 100);
```

2. **Giải mã cursor và tra mốc (owner-scoped).**

```csharp
// Tương đương: bước 2
Guid? cursorId = null;
DateTime? cursorCreatedAt = null;
if (!string.IsNullOrWhiteSpace(cursor))
{
    if (!TryDecodeCursor(cursor, out var ticketId, out var createdAt)) return Empty();
    var anchor = await db.Tickets.AsNoTracking()
        .Where(x => x.ActorId == actorId && x.Id == ticketId)
        .Select(x => (DateTime?)x.CreatedAt)
        .SingleOrDefaultAsync(ct);
    if (anchor is null) return Empty();
    cursorId = ticketId;
    cursorCreatedAt = anchor;
}
```

3. **Nạp trang bằng keyset.**

```csharp
// Tương đương: bước 3
var scoped = db.Tickets.AsNoTracking().Where(x => x.ActorId == actorId);
if (cursorId is Guid id && cursorCreatedAt is DateTime created)
{
    scoped = scoped.Where(x => x.CreatedAt < created || (x.CreatedAt == created && x.Id < id));
}
// OrderByDescending(CreatedAt).ThenByDescending(Id).Take(effectiveLimit + 1)
```

4. **Cắt trang dư và tính `hasMore`.**

```csharp
// Tương đương: bước 4
var page = await LoadPageAsync(actorId, effectiveLimit + 1, cursorId, cursorCreatedAt, ct);
var hasMore = page.Count > effectiveLimit;
if (hasMore) page.RemoveAt(page.Count - 1);
if (page.Count == 0) return Empty();
```

5. **Bổ sung metadata đơn.**

```csharp
// Tương đương: bước 5
var itemIds = page.Select(p => p.OrderItemId).ToArray();
var orderDetails = await orderReader.GetDetailsByOrderItemIdsAsync(itemIds, ct);
```

6. **Ghép `TicketView`.**

```csharp
// Tương đương: bước 6
var items = page.Select(x =>
{
    orderDetails.TryGetValue(x.OrderItemId, out var order);
    return new TicketView(
        x.TicketId, order?.OrderId ?? Guid.Empty, x.OrderItemId, x.Ordinal, x.ShowId,
        x.Status.ToString(), x.TokenVersion, x.SeatLabel, x.SectionId, Utc(x.CreatedAt),
        x.EventName ?? order?.EventName,
        UtcNullable(x.ShowStartAt ?? order?.ShowStartAt),
        x.VenueName ?? order?.VenueName);
}).ToList();
```

7. **Sinh cursor cho trang sau.**

```csharp
// Tương đương: bước 7
var last = page[^1];
return new TicketPageResponse(items, hasMore ? EncodeCursor(last.TicketId, last.CreatedAt) : null, hasMore);
```

8. **Đóng gói phản hồi.** `{ items, nextCursor, hasMore }`. Không có lệnh ghi nào.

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

![Sequence UC13-02 — Xem mã QR của vé thuộc sở hữu](../../diagrams/sequence/by-usecase/seq-UC13-02.png)

*File nguồn: [seq-UC13-02.drawio](../../diagrams/sequence/by-usecase/seq-UC13-02.drawio) — 62 message.*

### 4. Bảng dữ liệu liên quan

**`tickets`** — đọc + cập nhật (trong transaction).

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` | `uuid` | PK |
| `ActorId` | `uuid` | NOT NULL — owner scope |
| `ShowId` | `uuid` | NOT NULL — đưa vào payload token |
| `Status` | `varchar(32)` | NOT NULL, CHECK ∈ {`Issued`,`Revoked`}; `UPDATE` yêu cầu `Issued` |
| `TokenVersion` | `integer` | NOT NULL, CHECK `>= 1`; tăng mỗi lần cấp |
| `QrIssueCount` | `bigint` | NOT NULL DEFAULT 0; tăng mỗi lần cấp |
| `LastQrIssuedAt` | `timestamptz` | NULL; đặt `CURRENT_TIMESTAMP` |
| `SeatLabel` / `SectionId` | `text` / `uuid` | NULL — trả vào response |

**`ticket_qr_issue_audits`** — ghi mới mỗi lần cấp thành công.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` | `uuid` | PK |
| `TicketId` | `uuid` | NOT NULL, FK → `tickets(Id)` ON DELETE RESTRICT |
| `ActorId` | `uuid` | NOT NULL |
| `TokenVersion` | `integer` | NOT NULL — version đã ký |
| `IssuedAt` | `timestamptz` | NOT NULL |

Index: `IX_ticket_qr_issue_audits_TicketId_IssuedAt`, `IX_ticket_qr_issue_audits_ActorId_IssuedAt`.

**`shows`** — đọc qua `ICatalogShowScheduleReader` để lấy `EndAt` và trạng thái huỷ.

Quan hệ: `ticket_qr_issue_audits.TicketId → tickets.Id` (FK thật, RESTRICT).
`tickets.ShowId` là tham chiếu mềm tới `shows.Id`.

### 5. Mapping hành động người dùng và database

#### 5.1. GET /api/v1/me/tickets/{ticketId}/qr

- **Method/đường dẫn:** `GET /api/v1/me/tickets/{ticketId}/qr`
- **Handler:** `TicketingEndpoints.GetMyTicketQr` → `TicketQrQueries.IssueAsync` → `TicketQrSigner.Sign`
- **Quyền truy cập:** `RequireAuthorization()` + `RequireRateLimiting("ticket-qr")`.
- **Request (route):** `ticketId` kiểu `Guid`.
- **Response:** `200 OK` với `{ ticketId, showId, token, kid, expiresAt, seatLabel, sectionId }` và header `Cache-Control: no-store`, `Pragma: no-cache`.
- **Lỗi:** 401, 404 `NOT_FOUND`, 409 `TICKET_REVOKED` / `TICKET_SHOW_UNAVAILABLE` / `SHOW_CANCELLED`, 503 `QR_NOT_CONFIGURED`, 500 `INTERNAL_ERROR`.

Các bước theo thứ tự:

1. **Actor.**

```csharp
// Tương đương: bước 1
if (user.UserId is not Guid actor) return Results.Unauthorized();
var (outcome, view) = await queries.IssueAsync(actor, ticketId, ct);
if (outcome != QrIssueOutcome.Ok) return TicketingProblem.Result(http, outcome);
```

2. **Tra vé theo owner.**

```csharp
// Tương đương: bước 2
var ticket = await db.Tickets.AsNoTracking()
    .Where(t => t.Id == ticketId && t.ActorId == actorId)
    .Select(t => new { t.Id, t.ShowId, t.Status, t.TokenVersion, t.SeatLabel, t.SectionId })
    .SingleOrDefaultAsync(ct);

if (ticket is null) return (QrIssueOutcome.NotFound, null);
if (ticket.Status == TicketStatus.Revoked) return (QrIssueOutcome.Revoked, null);
```

3. **Kiểm tra cấu hình khoá ký.**

```csharp
// Tương đương: bước 3
if (!keyRing.IsConfigured) return (QrIssueOutcome.NotConfigured, null);
```

```csharp
// Tương đương: bước 3b — QrKeyRing.Load
if (string.IsNullOrWhiteSpace(_options.Issuer)) throw ...("Ticketing:Qr:Issuer is required.");
if (string.IsNullOrWhiteSpace(_options.Audience)) throw ...("Ticketing:Qr:Audience is required.");
if (_options.Keys.Count == 0) throw ...("No QR signing key configured. ...");
// mỗi key: Kid khác rỗng, không trùng Kid, NotAfter > NotBefore
// key không Active bắt buộc có NotAfter
var active = loaded.Count(k => k.Status == QrKeyStatus.Active);
if (active != 1) throw ...($"Exactly one QR key must be Active; found {active}. ...");
```

4. **Đọc lịch show và tính hạn token.**

```csharp
// Tương đương: bước 4
var show = await schedule.GetScheduleAsync(ticket.ShowId, ct);
if (show is null) return (QrIssueOutcome.ShowUnavailable, null);
if (show.IsCancelled) return (QrIssueOutcome.ShowCancelled, null);

var expiresAt = new DateTimeOffset(DateTime.SpecifyKind(show.EndAt, DateTimeKind.Utc))
    .Add(_options.ExpiryBuffer);   // mặc định 24 giờ
```

5. **Tăng version trong transaction.**

```csharp
// Tương đương: bước 5
await using var transaction = await db.Database.BeginTransactionAsync(ct);
await using var command = new NpgsqlCommand(
    """
    UPDATE "tickets"
    SET "TokenVersion" = "TokenVersion" + 1,
        "QrIssueCount" = "QrIssueCount" + 1,
        "LastQrIssuedAt" = CURRENT_TIMESTAMP
    WHERE "Id" = @ticket_id AND "ActorId" = @actor_id AND "Status" = 'Issued'
    RETURNING "TokenVersion", "LastQrIssuedAt"
    """, (NpgsqlConnection)db.Database.GetDbConnection(),
       (NpgsqlTransaction)transaction.GetDbTransaction());
```

6. **Không cập nhật được → coi như đã thu hồi.**

```csharp
// Tương đương: bước 6
if (!await reader.ReadAsync(ct))
{
    await reader.DisposeAsync();
    await transaction.RollbackAsync(ct);
    return (QrIssueOutcome.Revoked, null);
}
tokenVersion = reader.GetInt32(0);
issuedAt = DateTime.SpecifyKind(reader.GetDateTime(1), DateTimeKind.Utc);
```

7. **Ký token.**

```csharp
// Tương đương: bước 7 — TicketQrSigner.Sign
var key = keyRing.Active;
var issuedAt = DateTimeOffset.UtcNow;
var payload = new TicketQrPayload(
    ticketId.ToString("D"), showId.ToString("D"), tokenVersion, key.Kid,
    _options.Issuer, _options.Audience,
    issuedAt.ToUnixTimeSeconds(), expiresAt.ToUnixTimeSeconds());

var header = new QrHeader("ES256", "JWT", key.Kid);
var headerSegment = Encode(JsonSerializer.SerializeToUtf8Bytes(header, TicketQrVerifier.JsonOptions));
var payloadSegment = Encode(JsonSerializer.SerializeToUtf8Bytes(payload, TicketQrVerifier.JsonOptions));
var signingInput = $"{headerSegment}.{payloadSegment}";

var signature = key.PrivateKey.SignData(
    Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256,
    DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

return new SignedTicketQr($"{signingInput}.{Encode(signature)}", key.Kid, expiresAt);
```

8. **Ghi audit và commit.**

```csharp
// Tương đương: bước 8
db.TicketQrIssueAudits.Add(new TicketQrIssueAudit
{
    Id = Guid.NewGuid(), TicketId = ticket.Id, ActorId = actorId,
    TokenVersion = tokenVersion, IssuedAt = issuedAt
});
await db.SaveChangesAsync(ct);
await transaction.CommitAsync(ct);
```

9. **Đóng gói phản hồi.**

```csharp
// Tương đương: bước 9
http.Response.Headers.CacheControl = "no-store";
http.Response.Headers.Pragma = "no-cache";
return Results.Ok(view);   // TicketQrView
```

10. **Ánh xạ lỗi sang HTTP.**

| `QrIssueOutcome` | HTTP | `errorCode` |
|---|---|---|
| `Ok` | 200 | — |
| `NotFound` | 404 | `NOT_FOUND` |
| `Revoked` | 409 | `TICKET_REVOKED` |
| `ShowUnavailable` | 409 | `TICKET_SHOW_UNAVAILABLE` |
| `ShowCancelled` | 409 | `SHOW_CANCELLED` |
| `NotConfigured` | 503 | `QR_NOT_CONFIGURED` |
| khác | 500 | `INTERNAL_ERROR` |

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

![Sequence UC14-05 — Tạo cổng soát vé](../../diagrams/sequence/by-usecase/seq-UC14-05.png)

*File nguồn: [seq-UC14-05.drawio](../../diagrams/sequence/by-usecase/seq-UC14-05.drawio) — 60 message.*

### 4. Bảng dữ liệu liên quan

**`gates`** — ghi mới.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` | `uuid` | PK |
| `ShowId` | `uuid` | NOT NULL; UNIQUE `(Id, ShowId)` qua `AK_gates_Id_ShowId` |
| `Code` | `varchar(64)` | NOT NULL; UNIQUE `(ShowId, Code)` qua `ux_gates_ShowId_Code` |
| `Name` | `varchar(128)` | NOT NULL |
| `Status` | `varchar(32)` | NOT NULL — `Active` khi tạo |
| `CreatedBy` | `uuid` | NOT NULL — actor |
| `CreatedAt` / `UpdatedAt` | `timestamptz` | NOT NULL |

Index: `IX_gates_ShowId_Status`, `ux_gates_ShowId_Code`, `AK_gates_Id_ShowId`.

**`shows`** — đọc qua `IShowOrganizationResolver` và `ICatalogShowScheduleReader` để xác minh tổ chức.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` | `uuid` | PK |
| `EventId` | `uuid` | NOT NULL |
| `Status` | `varchar(32)` | NOT NULL |

**Audit** — ghi qua `IAuditLogWriter` với loại `admission.gate.created`, entity `admission_gate`.
Bảng audit cụ thể **Cần xác nhận** (không đọc trực tiếp trong use case này).

Quan hệ: `check_ins."GateId"` + `"ShowId"` → `gates("Id","ShowId")` (FK composite, RESTRICT);
`check_in_assignments."GateId"` + `"ShowId"` → `gates("Id","ShowId")` (FK composite, RESTRICT).
`gates.ShowId` là tham chiếu mềm tới `shows.Id`.

### 5. Mapping hành động người dùng và database

#### 5.1. POST /api/admission/internal/shows/{showId}/gates

- **Method/đường dẫn:** `POST /api/admission/internal/shows/{showId}/gates`
- **Handler:** `AdmissionEndpoints.CreateGateAsync`
- **Quyền truy cập:** `RequireAuthorization("PrivilegedMfa")` + kiểm tra quyền `admission.gate.manage` (org-scoped) trong `DenyProvisioningAsync`.
- **Request (route + body):** `showId` (route); `{ code, name }`.
- **Response:** `200 OK` với `GateView`.
- **Lỗi:** 400, 403 `GATE_FORBIDDEN`, 409 `GATE_CODE_DUPLICATE`.

Các bước theo thứ tự:

1. **Kiểm tra MFA + quyền.**

```csharp
// Tương đương: bước 1
var allowed = await DenyProvisioningAsync(user, http, permissions, ct);
if (allowed is not var (actor, org)) return Forbidden("GATE_FORBIDDEN");
```

2. **Xác minh show thuộc tổ chức.**

```csharp
// Tương đương: bước 2
if (await AuthorizeShowAsync(showId, showOrganizations, org, ct) is { } denied) return denied;
```

3. **Kiểm tra và chuẩn hoá dữ liệu.**

```csharp
// Tương đương: bước 3
if (string.IsNullOrWhiteSpace(request.Code) || string.IsNullOrWhiteSpace(request.Name))
    return BadRequestRequest("code and name are required.");

var code = GateStore.NormalizeCode(request.Code);
var name = request.Name.Trim();
if (code.Length > 64) return BadRequestRequest("code must be at most 64 characters.");
if (name.Length > 128) return BadRequestRequest("name must be at most 128 characters.");
```

4. **Mở transaction trước khi ghi.**

```csharp
// Tương đương: bước 4
var transaction = await BeginAtomicAsync(db, ct);
```

5. **Tạo cổng.**

```csharp
// Tương đương: bước 5
var (outcome, gate) = await gates.CreateAsync(showId, code, name, actor, DateTime.UtcNow, ct);
if (outcome != GateCreateOutcome.Created || gate is null)
{
    await RollbackAsync(db, transaction, http);
    return Results.Json(new { error = "Conflict", errorCode = "GATE_CODE_DUPLICATE" },
        statusCode: StatusCodes.Status409Conflict);
}
```

6. **Ghi audit rồi commit.**

```csharp
// Tương đương: bước 6
await WriteAuditAndCommitAsync(
    db, transaction, audit, "admission.gate.created", "admission_gate", actor, gate.Id, new
    {
        showId = gate.ShowId, code = gate.Code, name = gate.Name, status = gate.Status.ToString()
    }, http, ct);
```

7. **Xử lý race ở tầng DB.**

```csharp
// Tương đương: bước 7
catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: "23505" })
{
    await RollbackAsync(db, transaction, http);
    return Results.Json(new { error = "Conflict", errorCode = "GATE_CODE_DUPLICATE" },
        statusCode: StatusCodes.Status409Conflict);
}
```

8. **Trả kết quả.** `200 OK` với `GateView(gate)`. Không gọi provider ngoài.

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

![Sequence UC14-02 — Phân công nhân viên cho suất và cổng](../../diagrams/sequence/by-usecase/seq-UC14-02.png)

*File nguồn: [seq-UC14-02.drawio](../../diagrams/sequence/by-usecase/seq-UC14-02.drawio) — 96 message.*

### 4. Bảng dữ liệu liên quan

**`check_in_assignments`** — ghi mới/cập nhật.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` | `uuid` | PK |
| `StaffUserId` | `uuid` | NOT NULL |
| `ShowId` | `uuid` | NOT NULL |
| `GateId` | `uuid` | NOT NULL |
| `OrganizationId` | `uuid` | NOT NULL — lấy từ header |
| `Permission` | `varchar(64)` | NOT NULL — `CheckInExecute` |
| `ValidFrom` | `timestamptz` | NOT NULL |
| `ValidUntil` | `timestamptz` | NULL |
| `RevokedAt` | `timestamptz` | NULL — `NULL` nghĩa là còn hiệu lực |
| `GrantedBy` | `uuid` | NOT NULL — actor |
| `CreatedAt` / `UpdatedAt` | `timestamptz` | NOT NULL |

UNIQUE partial `ux_check_in_assignments_active_staff_show_gate (StaffUserId, ShowId, GateId) WHERE RevokedAt IS NULL`;
index `IX_check_in_assignments_GateId_ShowId`, `IX_check_in_assignments_OrganizationId_ShowId`.

**`gates`** — đọc + khoá dưới transaction.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` / `ShowId` | `uuid` | UNIQUE `(Id, ShowId)` — điều kiện tra cứu |
| `Status` | `varchar(32)` | NOT NULL — phải `Active` |
| `Code` / `Name` | `varchar(64)` / `varchar(128)` | NOT NULL |

**`shows`** — đọc lịch (`StartAt`, `EndAt`, huỷ) và xác minh tổ chức.

**Audit** — `admission.assignment.granted`, entity `admission_assignment`. Bảng audit cụ thể **Cần xác nhận**.

Quan hệ: `check_in_assignments."GateId"` + `"ShowId"` → `gates("Id","ShowId")` (FK composite, RESTRICT).
`check_in_assignments.StaffUserId` và `OrganizationId` là tham chiếu mềm sang identity.

### 5. Mapping hành động người dùng và database

#### 5.1. POST /api/admission/internal/assignments

- **Method/đường dẫn:** `POST /api/admission/internal/assignments`
- **Handler:** `AdmissionEndpoints.GrantAssignmentAsync`
- **Quyền truy cập:** `RequireAuthorization("PrivilegedMfa")` + `admission.assignment.manage` (org-scoped).
- **Request (header + body):** `X-Organization-Id`; `{ staffUserId, showId, gateId, validFrom?, validUntil?, organizationId?, overrideReason? }`.
- **Response:** `200 OK`/`201` với `AssignmentView`; xem `WriteAuditAndCommitAsync` trả về.
- **Lỗi:** 400, 403, 404 `SHOW_NOT_FOUND`, 409 `SHOW_CANCELLED`, 422 `STAFF_NOT_ACTIVE_ORG_MEMBER`.

Các bước theo thứ tự:

1. **Kiểm tra MFA + quyền.**

```csharp
// Tương đương: bước 1
var allowed = await DenyProvisioningAsync(user, http, permissions, ct);
if (allowed is not var (grantedBy, org)) return Forbidden();
```

2. **Kiểm tra dữ liệu bắt buộc.**

```csharp
// Tương đương: bước 2
if (request.StaffUserId == Guid.Empty || request.ShowId == Guid.Empty || request.GateId == Guid.Empty)
    return BadRequestRequest("staffUserId, showId and gateId are required.");
```

3. **Xác minh thành viên tổ chức.**

```csharp
// Tương đương: bước 3
if (!await staffDirectory.IsActiveAsync(org, request.StaffUserId, ct))
    return Results.Json(new { error = "ValidationError", errorCode = "STAFF_NOT_ACTIVE_ORG_MEMBER" },
        statusCode: StatusCodes.Status422UnprocessableEntity);
```

4. **Chặn `organizationId` lệch header.**

```csharp
// Tương đương: bước 4
if (request.OrganizationId != Guid.Empty && request.OrganizationId != org)
    return BadRequestRequest("organizationId must match the X-Organization-Id header, or be omitted.");
```

5. **Xác minh show và cổng.**

```csharp
// Tương đương: bước 5
if (await AuthorizeShowAsync(request.ShowId, showOrganizations, org, ct) is { } denied) return denied;

var gateLookup = await gates.ResolveAsync(request.ShowId, request.GateId, ct);
if (gateLookup != GateLookup.Usable) return GateDenied(gateLookup);
```

6. **Đọc lịch show.**

```csharp
// Tương đương: bước 6
var schedule = await showSchedule.GetScheduleAsync(request.ShowId, ct);
if (schedule is null) return Results.NotFound(new { errorCode = "SHOW_NOT_FOUND" });
if (schedule.IsCancelled) return Results.Conflict(new { errorCode = "SHOW_CANCELLED" });
```

7. **Tính cửa sổ hiệu lực.**

```csharp
// Tương đương: bước 7
var now = await ReadDatabaseNowAsync(db, ct);
var earliest = AsUtc(schedule.StartAt).AddHours(-4);
var latest = AsUtc(schedule.EndAt).AddHours(24);
var validFrom = request.ValidFrom == default
    ? (now > earliest ? now : earliest)
    : AsUtc(request.ValidFrom);
var validUntil = request.ValidUntil is null ? latest : AsUtc(request.ValidUntil.Value);
if (validUntil <= validFrom)
    return BadRequestRequest("validUntil must be later than validFrom.");
```

8. **Kiểm tra quyền override nếu vượt khung.**

```csharp
// Tương đương: bước 8
var outsideScheduleWindow = validFrom < earliest || validUntil > latest;
var overrideGranted = false;
if (outsideScheduleWindow)
{
    overrideGranted = user.UserId is Guid actor &&
        await permissions.HasPermissionAsync(actor, AdmissionPermissions.AssignmentScheduleOverride, org, ct);
    if (!overrideGranted)
        return Results.Json(new { errorCode = "ASSIGNMENT_WINDOW_OVERRIDE_REQUIRED",
                                  allowedFrom = earliest, allowedUntil = latest },
            statusCode: StatusCodes.Status403Forbidden);
    if (string.IsNullOrWhiteSpace(request.OverrideReason) ||
        request.OverrideReason.Trim().Length is < 10 or > 512)
        return BadRequestRequest("overrideReason must be 10 to 512 characters and explain the extended window.");
}
```

9. **Mở transaction trước khi ghi.**

```csharp
// Tương đương: bước 9
var transaction = await BeginAtomicAsync(db, ct);
```

10. **Khoá cổng và kiểm tra lại trạng thái.**

```csharp
// Tương đương: bước 10
if (transaction is not null && db.Database.IsRelational())
{
    var locked = await GateRowLock.LockAsync(
        (NpgsqlConnection)db.Database.GetDbConnection(),
        (NpgsqlTransaction)transaction.GetDbTransaction(),
        request.ShowId, request.GateId, http.RequestAborted);

    if (locked is null || !string.Equals(locked.Status, GateStatus.Active.ToString(), StringComparison.Ordinal))
    {
        await RollbackAsync(db, transaction, http);
        return GateDenied(await gates.ResolveAsync(request.ShowId, request.GateId, http.RequestAborted));
    }
}
```

11. **Ghi phân công.**

```csharp
// Tương đương: bước 11
var assignment = await assignments.GrantAsync(
    request with
    {
        OrganizationId = org,
        GrantedBy = grantedBy,
        Permission = AdmissionPermissions.CheckInExecute,
        ValidFrom = validFrom,
        ValidUntil = validUntil
    },
    now, ct);
```

12. **Xử lý phân công của tổ chức khác.**

```csharp
// Tương đương: bước 12
if (assignment is null)
{
    await RollbackAsync(db, transaction, http);
    return Results.Json(
        new { error = "Forbidden", errorCode = "ASSIGNMENT_OWNED_BY_ANOTHER_ORGANIZATION" },
        statusCode: StatusCodes.Status403Forbidden);
}
```

13. **Ghi audit và commit.**

```csharp
// Tương đương: bước 13
await WriteAuditAndCommitAsync(db, transaction, audit, "admission.assignment.granted",
    "admission_assignment", grantedBy, assignment.Id, new
    {
        staffUserId = assignment.StaffUserId,
        showId = assignment.ShowId,
        gateId = assignment.GateId,
        organizationId = assignment.OrganizationId,
        permission = assignment.Permission,
        validFrom = assignment.ValidFrom,
        validUntil = assignment.ValidUntil,
        scheduleOverride = overrideGranted,
        overrideReason = overrideGranted ? request.OverrideReason!.Trim() : null
    }, ...);
```

14. **Không có lệnh ghi nào ngoài `check_in_assignments` và audit.**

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

![Sequence UC15-01 — Quét QR và ghi nhận check-in trực tuyến](../../diagrams/sequence/by-usecase/seq-UC15-01.png)

*File nguồn: [seq-UC15-01.drawio](../../diagrams/sequence/by-usecase/seq-UC15-01.drawio) — 139 message.*

### 4. Bảng dữ liệu liên quan

**`check_ins`** — ghi mới khi Accepted.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` | `uuid` | PK |
| `TicketId` | `uuid` | NOT NULL, **UNIQUE** `IX_check_ins_TicketId`, FK → `tickets(Id)` ON DELETE RESTRICT |
| `ShowId` | `uuid` | NOT NULL |
| `GateId` | `uuid` | NOT NULL; FK composite `(GateId, ShowId)` → `gates(Id, ShowId)` |
| `StaffUserId` | `uuid` | NOT NULL |
| `SeatLabel` | `varchar(32)` | NULL — chép từ snapshot vé |
| `SectionId` | `uuid` | NULL |
| `Outcome` | `varchar(32)` | NOT NULL — `Accepted` |
| `CheckedInAt` | `timestamptz` | NOT NULL — `dbNow` |
| `CorrelationId` | `varchar(64)` | NULL |
| `SourceEventId` | `uuid` | NULL |

Index: UNIQUE `IX_check_ins_TicketId`; `IX_check_ins_GateId_ShowId`,
`IX_check_ins_ShowId_GateId_CheckedInAt`, `IX_check_ins_StaffUserId_CheckedInAt`.

**`check_in_assignments`** — đọc để kiểm tra quyền.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `StaffUserId` / `ShowId` / `GateId` | `uuid` | NOT NULL |
| `Permission` | `varchar(64)` | NOT NULL — `CheckInExecute` |
| `ValidFrom` / `ValidUntil` / `RevokedAt` | `timestamptz` | NOT NULL / NULL / NULL |

UNIQUE partial `ux_check_in_assignments_active_staff_show_gate ... WHERE RevokedAt IS NULL`.

**`gates`** — đọc + khoá chia sẻ.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` / `ShowId` | `uuid` | UNIQUE `(Id, ShowId)` |
| `Status` | `varchar(32)` | NOT NULL — phải `Active` |

**`tickets`** — khoá qua `ITicketStateGuard` và đọc snapshot.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` / `ShowId` / `ActorId` | `uuid` | NOT NULL |
| `Status` | `varchar(32)` | NOT NULL — `Revoked` chặn |
| `TokenVersion` | `integer` | NOT NULL — phải khớp payload |
| `SeatLabel` / `SectionId` | `text` / `uuid` | NULL — chép vào `check_ins` |
| `EventName` / `ShowStartAt` / `VenueName` | | NULL — trả trong response |

**`check_in_idempotency_records`** — ghi/cập nhật trong cùng transaction.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` | `uuid` | PK |
| `Scope` | `varchar(64)` | NOT NULL |
| `StaffUserId` / `ShowId` | `uuid` | NOT NULL |
| `KeyHash` | `varchar(64)` | NOT NULL |
| `Fingerprint` | `varchar(64)` | NOT NULL — hash của `(showId, gateId, qrToken)` |
| `Status` | `varchar(32)` | NOT NULL — `Processing` → `Completed` |
| `StatusCode` | `integer` | NULL — status HTTP đã lưu |
| `ResponseBody` | `text` | NULL — body JSON đã lưu |
| `CreatedAt` / `CompletedAt` | `timestamptz` | NOT NULL / NULL |

UNIQUE `ux_check_in_idempotency_Scope_Staff_Show_Key (Scope, StaffUserId, ShowId, KeyHash)`;
index `IX_check_in_idempotency_records_Status_CompletedAt`.

**`scan_attempts`** — ghi sau mỗi lần quét (audit).

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` | `uuid` | PK |
| `ShowId` / `GateId` / `StaffUserId` | `uuid` | NOT NULL |
| `TicketId` | `uuid` | NULL — chỉ có khi token hợp lệ |
| `Outcome` | `varchar(40)` | NOT NULL — mã `CheckInResultCode` |
| `TokenFingerprint` | `varchar(64)` | NOT NULL |
| `DeviceId` | `varchar(128)` | NULL — header `X-Scanner-Device-Id` |
| `ClientIp` | `varchar(64)` | NULL |
| `CorrelationId` | `varchar(64)` | NULL |
| `AttemptedAt` | `timestamptz` | NOT NULL |

Quan hệ: `check_ins.TicketId → tickets.Id` (FK thật, RESTRICT);
`check_ins.(GateId, ShowId) → gates.(Id, ShowId)` (FK composite, RESTRICT);
`check_in_assignments.(GateId, ShowId) → gates.(Id, ShowId)` (FK composite, RESTRICT).

### 5. Mapping hành động người dùng và database

#### 5.1. POST /api/admission/check-ins

- **Method/đường dẫn:** `POST /api/admission/check-ins`
- **Handler:** `AdmissionEndpoints.CheckInAsync` → `CheckInService.ExecuteAsync`
- **Quyền truy cập:** `RequireAuthorization()` + `RequireRateLimiting(AdmissionRateLimitPolicies.CheckIn)`.
- **Request (header + body):** `Idempotency-Key` (bắt buộc, ≤ 200 ký tự); `X-Scanner-Device-Id` (tuỳ chọn, để audit); `{ showId, gateId, qrToken }`.
- **Response:** `200 OK` với `{ ticketId, showId, gateId, seatLabel, sectionId, checkedInAt, outcome, eventName, showStartAt, venueName }`; `Replayed` trả lại status/body gốc.
- **Lỗi:** 400 `VALIDATION_ERROR`, 401 `UNAUTHENTICATED`, 403 `CHECKIN_FORBIDDEN`, 409 `IDEMPOTENCY_KEY_REUSED` / `IDEMPOTENCY_IN_PROGRESS` / `TICKET_ALREADY_USED` / `TICKET_REVOKED` / `SHOW_CANCELLED`, 422 `INVALID_TOKEN` / `EXPIRED_TOKEN` / `WRONG_SHOW`, 503 `QR_KEYS_UNAVAILABLE`.

Các bước theo thứ tự:

1. **Actor.**

```csharp
// Tương đương: bước 1
if (user.UserId is not Guid staffId)
    return Results.Json(new { error = "ValidationError", errorCode = "UNAUTHENTICATED" },
        statusCode: StatusCodes.Status401Unauthorized);
```

2. **Đọc idempotency key và gọi service.**

```csharp
// Tương đương: bước 2
var idempotencyKey = http.Request.Headers.TryGetValue("Idempotency-Key", out var raw)
    ? raw.FirstOrDefault() : null;

var started = Stopwatch.GetTimestamp();
var result = await service.ExecuteAsync(request, idempotencyKey, staffId, http.TraceIdentifier, ct);
```

3. **Kiểm tra request và idempotency key.**

```csharp
// Tương đương: bước 3
if (request.ShowId == Guid.Empty || request.GateId == Guid.Empty || string.IsNullOrWhiteSpace(request.QrToken))
    return CheckInOutcomeResult.Validation("showId, gateId and qrToken are required.");

if (string.IsNullOrWhiteSpace(idempotencyKey))
    return CheckInOutcomeResult.Validation("Idempotency-Key header is required.");
if (idempotencyKey.Length > 200)
    return CheckInOutcomeResult.Validation("Idempotency-Key is too long.");

var fingerprint = CheckInIdempotencyStore.Fingerprint(request.ShowId, request.GateId, request.QrToken);
```

4. **Mở unit of work và enlist.**

```csharp
// Tương đương: bước 4
await using var unit = uow;
var dbNow = await unit.BeginAsync(ct);
unit.Enlist(db);
```

5. **Khoá cổng và kiểm tra trạng thái.**

```csharp
// Tương đương: bước 5
var lockedGate = await GateRowLock.LockAsync(unit, request.ShowId, request.GateId, ct);
if (lockedGate is null) { await unit.RollbackAsync(ct); return CheckInOutcomeResult.Forbidden(); }
if (!string.Equals(lockedGate.Status, GateStatus.Active.ToString(), StringComparison.Ordinal))
{ await unit.RollbackAsync(ct); return CheckInOutcomeResult.Forbidden(); }
```

6. **Kiểm tra phân công.**

```csharp
// Tương đương: bước 6
if (await authorization.AuthorizeAsync(request.ShowId, request.GateId, dbNow, ct)
    != CheckInAuthorization.Allowed)
{
    await unit.RollbackAsync(ct);
    return CheckInOutcomeResult.Forbidden();
}
```

7. **Kiểm tra lịch show.**

```csharp
// Tương đương: bước 7
var schedule = await showSchedule.GetScheduleAsync(request.ShowId, ct);
if (schedule is null) { await unit.RollbackAsync(ct); return CheckInOutcomeResult.Forbidden(); }
if (schedule.IsCancelled) { await unit.RollbackAsync(ct); return CheckInOutcomeResult.ShowCancelled(); }
```

8. **Bắt đầu idempotency.**

```csharp
// Tương đương: bước 8
var reservation = await idempotency.TryBeginAsync(staffUserId, request.ShowId, idempotencyKey, fingerprint, dbNow, ct);

switch (reservation.Outcome)
{
    case IdempotencyOutcome.Replay when !reservation.FingerprintMatches:
        await unit.RollbackAsync(ct);
        return CheckInOutcomeResult.IdempotencyKeyReused();

    case IdempotencyOutcome.Replay:
        await unit.RollbackAsync(ct);
        return CheckInOutcomeResult.Replay(reservation.StatusCode ?? StatusCodes.Status200OK, reservation.ResponseBody!);

    case IdempotencyOutcome.InProgress:
        await unit.RollbackAsync(ct);
        return CheckInOutcomeResult.IdempotencyInProgress();
}
```

9. **Lấy public key (fail-closed, phục hồi được).**

```csharp
// Tương đương: bước 9
IReadOnlyList<TicketQrPublicKey> verificationKeys;
try
{
    verificationKeys = await keys.GetVerificationKeysAsync(ct);
}
catch (Exception ex) when (ex is TicketQrKeyUnavailableException or InvalidOperationException)
{
    await unit.RollbackAsync(ct);
    logger.LogError(ex, "QR verification keys unavailable for check-in ...");
    return CheckInOutcomeResult.QrKeysUnavailable();
}
```

10. **Xác minh token.**

```csharp
// Tương đương: bước 10
var verification = TicketQrVerifier.Verify(
    request.QrToken, verificationKeys,
    qrOptions.Value.Issuer, qrOptions.Value.Audience,
    timeProvider.GetUtcNow(), TimeSpan.FromSeconds(qrOptions.Value.ClockSkewSeconds));

if (verification.Outcome != TicketQrVerificationOutcome.Valid)
{
    var result = verification.Outcome == TicketQrVerificationOutcome.Expired
        ? CheckInOutcomeResult.ExpiredToken()
        : CheckInOutcomeResult.InvalidToken(verification.Outcome);
    await CompleteAsync(unit, reservation.RecordId, result, dbNow, ct);
    await unit.CommitAsync(ct);
    LogDenied(staffUserId, request, result.Code, correlationId);
    return result;
}
```

11. **Khoá vé và kiểm tra trạng thái dưới khoá.**

```csharp
// Tương đương: bước 11
var payload = verification.Payload!;
if (!Guid.TryParse(payload.TicketId, out var ticketId))
    return await DenyAsync(unit, reservation.RecordId, staffUserId, request, correlationId, dbNow,
        CheckInOutcomeResult.InvalidToken(TicketQrVerificationOutcome.Malformed), ct);

var snapshot = await ticketGuard.LockAsync(unit, ticketId, ct);
if (snapshot is null)
    return await DenyAsync(..., CheckInOutcomeResult.InvalidToken(TicketQrVerificationOutcome.Malformed)
        with { VerifiedTicketId = ticketId }, ct);

if (snapshot.ShowId != request.ShowId)
    return await DenyAsync(..., CheckInOutcomeResult.WrongShow() with { VerifiedTicketId = ticketId }, ct);

if (snapshot.State == TicketState.Revoked)
    return await DenyAsync(..., CheckInOutcomeResult.Revoked() with { VerifiedTicketId = ticketId }, ct);

if (snapshot.TokenVersion != payload.TokenVersion)
    return await DenyAsync(..., CheckInOutcomeResult.InvalidToken(TicketQrVerificationOutcome.BadSignature)
        with { VerifiedTicketId = ticketId }, ct);
```

12. **Chống quét lặp.**

```csharp
// Tương đương: bước 12
var firstCheckedInAt = await db.CheckIns.AsNoTracking()
    .Where(c => c.TicketId == ticketId)
    .Select(c => (DateTime?)c.CheckedInAt)
    .SingleOrDefaultAsync(ct);

if (firstCheckedInAt is DateTime usedAt)
    return await DenyAsync(..., CheckInOutcomeResult.AlreadyUsed(usedAt) with { VerifiedTicketId = ticketId }, ct);
```

13. **Ghi check-in.**

```csharp
// Tương đương: bước 13
var checkIn = new CheckIn
{
    Id = Guid.NewGuid(),
    TicketId = ticketId,
    ShowId = request.ShowId,
    GateId = request.GateId,
    StaffUserId = staffUserId,
    SeatLabel = snapshot.SeatLabel,
    SectionId = snapshot.SectionId,
    Outcome = CheckInOutcome.Accepted,
    CheckedInAt = dbNow,
    CorrelationId = correlationId
};
db.CheckIns.Add(checkIn);
await db.SaveChangesAsync(ct);
```

14. **Hoàn tất idempotency và commit.**

```csharp
// Tương đương: bước 14
var accepted = CheckInOutcomeResult.Accepted(new CheckInResponse(
    ticketId, request.ShowId, request.GateId,
    snapshot.SeatLabel, snapshot.SectionId, dbNow, "accepted",
    snapshot.EventName, snapshot.ShowStartAt, snapshot.VenueName));
await CompleteAsync(unit, reservation.RecordId, accepted, dbNow, ct);
await unit.CommitAsync(ct);
```

```csharp
// Tương đương: bước 14b — CompleteAsync
var (status, body) = result.ToStatusAndBody();
return idempotency.CompleteAsync(recordId, status, body, dbNow, ct);
```

15. **Ghi audit scan và metric (ngoài transaction nghiệp vụ).**

```csharp
// Tương đương: bước 15
await attempts.RecordAsync(request, result, staffId,
    http.Request.Headers["X-Scanner-Device-Id"].FirstOrDefault(),
    http.Connection.RemoteIpAddress?.ToString(),
    http.TraceIdentifier, ct);

metrics.RecordScan(result.Code);
metrics.RecordDuration(result.Code, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
if (result.Code is not (CheckInResultCode.ValidationError or CheckInResultCode.Unauthenticated
    or CheckInResultCode.Forbidden))
    metrics.RecordScanByGate(result.Code, request.GateId);

if (result.Code == CheckInResultCode.IdempotencyInProgress)
    http.Response.Headers.RetryAfter = "2";

return Results.Json(result.Body, statusCode: result.Status);
```

16. **Bảng mã kết quả.**

| `CheckInResultCode` | HTTP | `errorCode` |
|---|---|---|
| `Accepted` | 200 | — |
| `Replayed` | status gốc | body gốc |
| `AlreadyUsed` | 409 | `TICKET_ALREADY_USED` |
| `Revoked` | 409 | `TICKET_REVOKED` |
| `ShowCancelled` | 409 | `SHOW_CANCELLED` |
| `IdempotencyKeyReused` | 409 | `IDEMPOTENCY_KEY_REUSED` |
| `IdempotencyInProgress` | 409 | `IDEMPOTENCY_IN_PROGRESS` (+ `Retry-After: 2`) |
| `Forbidden` | 403 | `CHECKIN_FORBIDDEN` |
| `ValidationError` | 400 | `VALIDATION_ERROR` |
| `InvalidToken` | 422 | `INVALID_TOKEN` (+ `reason`) |
| `ExpiredToken` | 422 | `EXPIRED_TOKEN` |
| `WrongShow` | 422 | `WRONG_SHOW` |
| `QrKeysUnavailable` | 503 | `QR_KEYS_UNAVAILABLE` |
| `Unauthenticated` | 401 | `UNAUTHENTICATED` |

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
- Các câu SQL là **tương đương/minh hoạ** lấy từ mã nguồn, không phải SQL ghi lại từ runtime.
  Phần EF Core được diễn đạt bằng LINQ/lambda tương ứng.
- Ràng buộc FK thật đã kiểm tra trên database:
  `check_ins.TicketId → tickets.Id` (RESTRICT); `check_ins.(GateId, ShowId) → gates.(Id, ShowId)`
  (RESTRICT); `check_in_assignments.(GateId, ShowId) → gates.(Id, ShowId)` (RESTRICT);
  `ticket_qr_issue_audits.TicketId → tickets.Id` (RESTRICT);
  `tickets.OrderItemId → order_items.Id` (RESTRICT).
- `tickets.ShowId`, `check_ins.StaffUserId`, `check_in_assignments.StaffUserId/OrganizationId` là tham chiếu mềm.
- Những chỗ chưa đủ căn cứ đã được đánh dấu **Cần xác nhận** thay vì suy diễn: bảng audit vật lý,
  `GateView`/`AssignmentView` chi tiết, `GateStore.NormalizeCode` cụ thể.