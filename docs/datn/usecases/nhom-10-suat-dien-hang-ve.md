# Đặc tả backend — Nhóm 10: Quản lý suất diễn và hạng vé

Tài liệu thuộc gói đặc tả use case cốt lõi của báo cáo ĐATN. Danh mục UC chuẩn:
[10-core-usecase-catalog.md](../10-core-usecase-catalog.md). Chỉ dùng sequence có sẵn, không vẽ lại.

## Sơ đồ use case của nhóm

![Use case diagram nhóm 10 — Quản lý suất diễn và hạng vé](uc-10-1-suat-dien-hang-ve.png)

*Nguồn: trang `10.1 · Quản lý suất diễn và hạng vé` trong [uc-full-he-thong.drawio](../../diagrams/usecase/uc-full-he-thong.drawio).*

---

## UC10-01 — Tạo suất diễn

### 1. Tóm tắt chức năng

Use case cho phép Ban tổ chức tạo một suất diễn (show) mới cho sự kiện của mình, với thời gian bắt đầu/kết thúc nằm trong khoảng thời gian của sự kiện. Actor là người dùng đã đăng nhập, có quyền `catalog.shows.manage`, và sự kiện phải thuộc tổ chức của actor. Hệ thống ghi một bản ghi `shows` ở trạng thái khởi tạo, có idempotency theo `ClientId` để client gửi lại không tạo suất diễn trùng.

### 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC10-01 |
| Tên | Tạo suất diễn |
| Mô tả | Ban tổ chức thêm một suất diễn (ngày giờ cụ thể) vào sự kiện đang ở trạng thái `Draft`, thuộc đúng tổ chức của actor. |
| Tác nhân | Ban tổ chức (owner/thành viên có quyền) |
| Mức độ ưu tiên | Cao |
| Tiền điều kiện | Người dùng đã đăng nhập; có `catalog.shows.manage`; có ngữ cảnh tổ chức; sự kiện tồn tại, thuộc tổ chức actor và còn ở `Draft`; `StartAt`/`EndAt` nằm trong khoảng thời gian của sự kiện. |
| Hậu điều kiện | Một bản ghi `shows` mới thuộc `EventId`, ở trạng thái khởi tạo; nếu `ClientId` trùng thì trả lại suất diễn đã có và không tạo thêm. |
| Luồng chính | 1. Client gửi `POST /api/catalog/events/{eventId}/shows` kèm `StartAt`, `EndAt`, `ClientId`.<br>2. Controller đọc `userId`; thiếu → 401.<br>3. Controller đọc `organizationId`; thiếu → 403.<br>4. Handler kiểm tra `OrganizationId` khác rỗng → 403.<br>5. Đọc aggregate theo `EventId` + `OrganizerId` + `OrganizationId`; không thấy → 404.<br>6. Mở transaction, khoá `venues` (nếu có) rồi `events` bằng `FOR UPDATE`.<br>7. Kiểm tra lại quyền sở hữu; lệch → 403 `EventNotOwned`.<br>8. Nếu `ClientId` đã có trong `current.Shows` → trả về suất diễn đó, không ghi mới.<br>9. Gọi `current.AddShow(StartAt, EndAt, id: ClientId)`; lỗi miền chuyển thành 400/409.<br>10. `SaveChangesAsync`, ghi outbox (no-op trong use case này), `CommitAsync`.<br>11. Đọc lại và trả `200 OK` với `ShowDto` kèm `currency` của sự kiện, thông điệp `Show created.` |
| Luồng thay thế | A1. `ClientId` đã tồn tại trong `Shows` của sự kiện: trả lại suất diễn hiện có (idempotent replay).<br>A2. Client không gửi `ClientId`: hệ thống sinh `Guid` mới. |
| Luồng ngoại lệ | E1. Chưa đăng nhập → 401; thiếu ngữ cảnh tổ chức → 403.<br>E2. Không thấy sự kiện trong phạm vi → 404 `EventNotFound`.<br>E3. Sự kiện không thuộc actor → 403 `EventNotOwned`.<br>E4. Sự kiện không còn `Draft` (hoặc trạng thái không cho thêm show) → 409 `EventNotEditable`.<br>E5. `StartAt`/`EndAt` nằm ngoài khoảng thời gian sự kiện → 400 `ShowTimeOutOfEventRange`.<br>E6. Không tạo được show → 404 `ShowNotFound`. |
| Quy tắc nghiệp vụ | R1. Chỉ thêm suất diễn khi sự kiện còn `Draft`.<br>R2. Thời gian suất diễn phải nằm trong `Event.StartAt..Event.EndAt`.<br>R3. `ClientId` là khoá idempotency trong phạm vi một sự kiện.<br>R4. Mọi thay đổi nằm trong transaction có khoá `events` (và `venues` nếu sự kiện offline).<br>R5. Không có giới hạn số suất diễn mỗi sự kiện được xác nhận — **Cần xác nhận**. |
| Yêu cầu phi chức năng | P1. Khoá `venues` trước `events` theo thứ tự id tăng dần để tránh deadlock với luồng lưu sơ đồ.<br>P2. Thử lại tối đa 2 lần khi PostgreSQL trả `40001`/`40P01`.<br>P3. Không có yêu cầu hiệu năng cụ thể — **Cần xác nhận**. |

### 3. Sequence diagram

![Sequence UC10-01 — Tạo suất diễn](../../diagrams/sequence/by-usecase/seq-UC10-01.png)

*File nguồn: [seq-UC10-01.drawio](../../diagrams/sequence/by-usecase/seq-UC10-01.drawio).*

### 4. Bảng dữ liệu liên quan

**`shows`** — suất diễn.

| Cột | Kiểu | Ràng buộc / mặc định |
|---|---|---|
| `Id` | `uuid` | PK |
| `EventId` | `uuid` | NOT NULL, FK → `events(Id)` ON DELETE CASCADE, index `IX_shows_EventId` |
| `StartAt` / `EndAt` | `timestamptz` | NOT NULL |
| `Status` | `varchar(32)` | NOT NULL |
| `CreatedAt` / `UpdatedAt` | `timestamptz` | NOT NULL |
| `MapVersionId` | `uuid` | NULL — gán ở UC10-03, index `IX_shows_MapVersionId` |
| `ConfigRevision` | `integer` | NOT NULL, DEFAULT `1` |

Index liên quan: `IX_shows_EventId`, `IX_shows_EventId_StartAt`, `IX_shows_MapVersionId`, `PK_shows`.

**`events`** — đọc để kiểm tra phạm vi và khoảng thời gian; khoá `FOR UPDATE`. Các cột liên quan: `Id`, `OrganizerId`, `OrganizationId`, `StartAt`, `EndAt`, `Status`, `VenueId`.

**`venues`** — chỉ đọc để lấy khoá khi sự kiện offline (`Id` PK).

Quan hệ: `shows.EventId → events(Id)` (FK thật, cascade). `shows.MapVersionId` là tham chiếu mềm tới `map_versions.Id`.

Bản ghi minh hoạ (tổng hợp, không phải dữ liệu thật):

| Id | EventId | StartAt | EndAt | Status | MapVersionId |
|---|---|---|---|---|---|
| `44444444-4444-4444-4444-444444444444` | `11111111-1111-1111-1111-111111111111` | 2026-06-01 19:00Z | 2026-06-01 21:00Z | Scheduled | NULL |

### 5. Mapping hành động người dùng và database

#### 5.1. POST /api/catalog/events/{eventId}/shows

- **Method/đường dẫn:** `POST /api/catalog/events/{eventId}/shows`
- **Handler:** `ShowsController.CreateShow` → `CreateShowCommandHandler.HandleAsync`
- **Quyền truy cập:** `RequirePermission("catalog.shows.manage")`; yêu cầu đăng nhập và có ngữ cảnh tổ chức.
- **Request:** `CreateShowRequest` gồm `StartAt`, `EndAt`, `ClientId`.
- **Response:** `200 OK` với `ApiResponse<ShowDto>` (đã kèm `currency` của sự kiện), thông điệp `Show created.`
- **Lỗi:** 401, 403 `Forbidden` / `EventNotOwned`, 404 `EventNotFound`, 400 `ShowTimeOutOfEventRange`, 409 `EventNotEditable`, 404 `ShowNotFound`.

Các bước theo thứ tự:

1. **Đọc ngữ cảnh.** `userId` từ `ICurrentUserContext`; `organizationId` từ `OrganizationContext.TryRead(HttpContext)`; thiếu lần lượt 401 và 403.
2. **Kiểm tra tham số.** `OrganizationId == Guid.Empty` → 403.
3. **Đọc aggregate (chỉ đọc).**

```sql
-- Tương đương: bước 3
SELECT "Id", "OrganizerId", "OrganizationId", "Status", "StartAt", "EndAt", "VenueId"
FROM events
WHERE "Id" = @eventId;
```

Không thấy → 404 `EventNotFound`.

4. **Mở transaction và khoá.**

```sql
-- Tương đương: bước 4
SELECT * FROM venues WHERE "Id" = @venueId FOR UPDATE;   -- nếu sự kiện offline
SELECT * FROM events  WHERE "Id" = @eventId FOR UPDATE;
```

5. **Kiểm tra lại quyền sở hữu trong transaction.** `OrganizerId`/`OrganizationId` lệch → 403 `EventNotOwned`.
6. **Kiểm tra idempotency.** Nếu `ClientId` khác rỗng và đã có trong `Shows` của aggregate → trả về suất diễn đó, kết thúc (không ghi).
7. **Thêm suất diễn.** `current.AddShow(StartAt, EndAt, id: ClientId)`. `ArgumentException` (thời gian ngoài khoảng sự kiện) → 400 `ShowTimeOutOfEventRange`; `InvalidOperationException` (sự kiện không còn `Draft`) → 409 `EventNotEditable`.
8. **Ghi `shows`.**

```sql
-- Tương đương: bước 8
INSERT INTO shows ("Id", "EventId", "StartAt", "EndAt", "Status", "CreatedAt", "UpdatedAt", "ConfigRevision")
VALUES (@id, @eventId, @startAt, @endAt, @initialStatus, @now, @now, 1);
```

9. **Commit.** `SaveChangesAsync` → `CommitAsync`; callback ghi outbox là no-op (không phát sự kiện ở use case này). Mọi ngoại lệ → `RollbackAsync`, thử lại tối đa 2 lần với `40001`/`40P01`.
10. **Đọc lại và trả kết quả.** Nếu không tạo được show → 404 `ShowNotFound`.

---

## UC10-03 — Gán phiên bản sơ đồ cho suất diễn

### 1. Tóm tắt chức năng

Use case gắn một snapshot sơ đồ đã tạo (map version) vào một suất diễn cụ thể, làm cơ sở để validate và phân bổ ghế cho các hạng vé. Actor là Ban tổ chức có quyền `catalog.shows.manage`. Hệ thống kiểm tra snapshot thuộc đúng địa điểm của sự kiện, snapshot phải là bản live mới nhất, sự kiện chỉ ở `Draft`/`PendingReview`, sau đó ghi `shows.MapVersionId` trong transaction có khoá `events`.

### 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC10-03 |
| Tên | Gán phiên bản sơ đồ cho suất diễn |
| Mô tả | Ban tổ chức chọn một phiên bản snapshot sơ đồ để gán cho suất diễn, phục vụ kiểm tra sức chứa và phân bổ ghế của các hạng vé. |
| Tác nhân | Ban tổ chức (owner/thành viên có quyền) |
| Mức độ ưu tiên | Cao |
| Tiền điều kiện | Người dùng đã đăng nhập; có `catalog.shows.manage`; có ngữ cảnh tổ chức; suất diễn tồn tại và thuộc tổ chức actor; sự kiện ở `Draft` hoặc `PendingReview`; sự kiện có `VenueId`; map version tồn tại, thuộc đúng venue và trùng version live; suất diễn không ở `Cancelled`/`Completed`. |
| Hậu điều kiện | `shows.MapVersionId` được cập nhật; nếu suất diễn chưa từng gán map, các hạng vé chưa đóng phải hợp lệ với snapshot mới; nếu không, thay đổi bị rollback. |
| Luồng chính | 1. Client gửi `POST /api/catalog/shows/{showId}/map-version` kèm `MapVersionId`.<br>2. Controller đọc `userId`, `organizationId`; thiếu → 401/403.<br>3. Handler kiểm tra `OrganizationId` khác rỗng → 403.<br>4. Đọc aggregate theo `ShowId`; không thấy → 404 `ShowNotFound`.<br>5. Kiểm tra quyền sở hữu; lệch → 403 `EventNotOwned`.<br>6. Mở transaction, khoá `venues` rồi `events`.<br>7. Kiểm tra lại quyền sở hữu.<br>8. Kiểm tra trạng thái sự kiện phải là `Draft`/`PendingReview`, ngược lại → 409 `ShowNotEditable`.<br>9. Sự kiện không có `VenueId` → 400 `SeatMapSectionNotFound`.<br>10. Đọc map version; không tồn tại hoặc khác venue → 400 `SeatMapSectionNotFound`.<br>11. So sánh `map.Version` với live revision của venue; lệch → 409 `MapVersionConflict`.<br>12. Tìm suất diễn; không thấy → 404 `ShowNotFound`.<br>13. Suất diễn `Cancelled`/`Completed` → 409 `ShowNotEditable`.<br>14. Nếu suất diễn chưa gán map (hoặc gán lại cùng version): kiểm tra từng hạng vé chưa đóng và tổng phân bổ ghế; sai → 400.<br>15. Gọi `show.AssignMapVersion(MapVersionId)`.<br>16. `SaveChangesAsync`, `CommitAsync`.<br>17. Đọc lại aggregate và trả `200 OK` với `ShowDto`, thông điệp `Map version assigned.` |
| Luồng thay thế | A1. Suất diễn đã gán một map version khác: bỏ qua bước kiểm tra phân bổ, ghi đè trực tiếp (snapshot kế tiếp có thể loại bỏ ghế/section, việc sửa phân bổ để bước submit/review chặn).<br>A2. Gán lại đúng version đang dùng: coi như idempotent, vẫn chạy kiểm tra. |
| Luồng ngoại lệ | E1. Chưa đăng nhập → 401; thiếu ngữ cảnh tổ chức → 403.<br>E2. Không thấy suất diễn → 404 `ShowNotFound`.<br>E3. Ngoài phạm vi tổ chức → 403 `EventNotOwned`.<br>E4. Sự kiện không ở `Draft`/`PendingReview` → 409 `ShowNotEditable`.<br>E5. Sự kiện online (không có `VenueId`) → 400 `SeatMapSectionNotFound`.<br>E6. Map version không tồn tại hoặc không thuộc venue → 400 `SeatMapSectionNotFound`.<br>E7. Snapshot không phải bản live mới nhất → 409 `MapVersionConflict`.<br>E8. Suất diễn đã đóng → 409 `ShowNotEditable`.<br>E9. Hạng vé trỏ tới section ngoài snapshot → 400 `SeatMapSectionNotFound`.<br>E10. Capacity vượt section hoặc ghế trùng nhau → 400 `SeatMapSectionCapacityExceeded`. |
| Quy tắc nghiệp vụ | R1. Chỉ gán map khi sự kiện còn `Draft` hoặc `PendingReview` — đây là cổng chặn trước khi công bố.<br>R2. Sự kiện online không dùng sơ đồ ghế.<br>R3. Map version phải thuộc đúng venue của sự kiện.<br>R4. Map version phải trùng version live hiện tại của venue; nếu lệch phải tạo snapshot mới.<br>R5. Nếu suất diễn chưa gán map, mọi hạng vé chưa đóng phải dùng ghế riêng biệt và tổng capacity không vượt section.<br>R6. Suất diễn `Cancelled`/`Completed` không nhận map version mới.<br>R7. `MapVersionId` chỉ được đổi trước khi publish; sau publish, submit/review là cổng kiểm tra cuối. |
| Yêu cầu phi chức năng | P1. Ghi thay đổi trong transaction có khoá `events`/`venues`, giảm thiểu đua với luồng publish.<br>P2. Đọc map version qua `IMapVersionReader`, không truy vấn trực tiếp bảng của module MapDefinition.<br>P3. Không có yêu cầu hiệu năng cụ thể — **Cần xác nhận**. |

### 3. Sequence diagram

![Sequence UC10-03 — Gán phiên bản sơ đồ cho suất diễn](../../diagrams/sequence/by-usecase/seq-UC10-03.png)

*File nguồn: [seq-UC10-03.drawio](../../diagrams/sequence/by-usecase/seq-UC10-03.drawio).*

### 4. Bảng dữ liệu liên quan

**`shows`** — đọc và cập nhật `MapVersionId`.

| Cột | Kiểu | Ràng buộc / thay đổi |
|---|---|---|
| `Id` | `uuid` | PK |
| `EventId` | `uuid` | NOT NULL, FK → `events(Id)` |
| `Status` | `varchar(32)` | NOT NULL — phải khác `Cancelled`/`Completed` |
| `MapVersionId` | `uuid` | NULL — **cột được cập nhật**, index `IX_shows_MapVersionId` |
| `ConfigRevision` | `integer` | NOT NULL, DEFAULT `1` — **Cần xác nhận** có tăng khi gán map hay không |

**`events`** — đọc và khoá `FOR UPDATE`; dùng `Id`, `OrganizerId`, `OrganizationId`, `Status`, `VenueId`.

**`venues`** — chỉ đọc để lấy khoá (`Id` PK).

**Bảng chỉ đọc (qua `IMapVersionReader` / aggregate):** `map_versions` (snapshot, `VersionNumber`, `SnapshotJson`), `map_venue_revisions` (version live), `ticket_types` (kiểm tra `SeatMapSectionId`, `Capacity`, `Status`), `ticket_type_seat_allocations` (ghế đã phân bổ).

Bản ghi minh hoạ (tổng hợp):

| Id | EventId | MapVersionId | Status |
|---|---|---|---|
| `44444444-4444-4444-4444-444444444444` | `11111111-1111-1111-1111-111111111111` | `33333333-3333-3333-3333-333333333333` | Scheduled |

### 5. Mapping hành động người dùng và database

#### 5.1. POST /api/catalog/shows/{showId}/map-version

- **Method/đường dẫn:** `POST /api/catalog/shows/{showId}/map-version`
- **Handler:** `ShowsController.AssignMapVersion` → `AssignMapVersionCommandHandler.HandleAsync`
- **Quyền truy cập:** `RequirePermission("catalog.shows.manage")`; yêu cầu đăng nhập và ngữ cảnh tổ chức.
- **Request:** `AssignMapVersionRequest` gồm `MapVersionId`.
- **Response:** `200 OK` với `ApiResponse<ShowDto>`, thông điệp `Map version assigned.`
- **Lỗi:** 401, 403, 404 `ShowNotFound`, 409 `ShowNotEditable` / `MapVersionConflict`, 400 `SeatMapSectionNotFound` / `SeatMapSectionCapacityExceeded`.

Các bước theo thứ tự:

1. **Kiểm tra ngữ cảnh.** `OrganizationId == Guid.Empty` → 403.
2. **Đọc aggregate theo show (chỉ đọc).**

```sql
-- Tương đương: bước 2
SELECT e.*, s.*
FROM events e
JOIN shows s ON s."EventId" = e."Id"
WHERE s."Id" = @showId;
```

Không thấy → 404 `ShowNotFound`; sai chủ sở hữu → 403 `EventNotOwned`.

3. **Mở transaction và khoá.**

```sql
-- Tương đương: bước 3
SELECT * FROM venues WHERE "Id" = @venueId FOR UPDATE;
SELECT * FROM events  WHERE "Id" = @eventId FOR UPDATE;
```

4. **Kiểm tra trạng thái sự kiện.**

```sql
-- Tương đương: bước 4 (đọc)
SELECT "Status", "VenueId", "OrganizerId", "OrganizationId"
FROM events
WHERE "Id" = @eventId;
```

`Status` không thuộc `{Draft, PendingReview}` → 409 `ShowNotEditable`; `VenueId` rỗng → 400 `SeatMapSectionNotFound`.

5. **Đọc map version và version live (chỉ đọc, qua `IMapVersionReader`).** Map không tồn tại hoặc `VenueId` khác → 400 `SeatMapSectionNotFound`; `map.Version != liveRevision` → 409 `MapVersionConflict`.
6. **Kiểm tra trạng thái suất diễn.** `Cancelled`/`Completed` → 409 `ShowNotEditable`.
7. **Kiểm tra phân bổ ghế khi suất diễn chưa gán map.** Với mỗi hạng vé chưa đóng có `SeatMapSectionId`: section phải tồn tại trong snapshot (không → 400 `SeatMapSectionNotFound`); `Capacity` phải khớp số ghế đã phân bổ và không vượt sức chứa section (không → 400 `SeatMapSectionCapacityExceeded`); tổng phân bổ của cả suất diễn phải dùng ghế riêng biệt và không vượt section (không → 400 `SeatMapSectionCapacityExceeded`).
8. **Cập nhật `MapVersionId`.**

```sql
-- Tương đương: bước 8
UPDATE shows
SET "MapVersionId" = @mapVersionId,
    "UpdatedAt" = @now
WHERE "Id" = @showId;
```

9. **Commit hoặc rollback.** `SaveChangesAsync` → `CommitAsync`; ngoại lệ → `RollbackAsync`, thử lại tối đa 2 lần với `40001`/`40P01`. Callback ghi outbox là no-op.
10. **Đọc lại và trả kết quả.** Đọc lại aggregate theo `ShowId` và lấy `Shows` có `Id = showId`; không thấy → 404 `ShowNotFound`.

---

## UC10-04 — Tạo hạng vé

### 1. Tóm tắt chức năng

Use case cho phép Ban tổ chức tạo hạng vé cho một suất diễn, thuộc sự kiện đang ở `Draft`, kèm giá, sức chứa, giới hạn mua và (tuỳ chọn) phân bổ ghế theo section. Hệ thống kiểm tra giá theo số chữ số thập vị của tiền tệ, kiểm tra section/ghe với snapshot đã gán, rồi ghi `ticket_types` cùng `ticket_type_seat_allocations` trong transaction có khoá `events`.

### 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC10-04 |
| Tên | Tạo hạng vé |
| Mô tả | Ban tổ chức tạo hạng vé (GA hoặc có ghế) cho suất diễn, với giá, sức chứa, thời gian bán và phân bổ ghế hợp lệ theo snapshot. |
| Tác nhân | Ban tổ chức (owner/thành viên có quyền) |
| Mức độ ưu tiên | Cao |
| Tiền điều kiện | Người dùng đã đăng nhập; có `catalog.tickettypes.manage`; có ngữ cảnh tổ chức; suất diễn tồn tại, thuộc tổ chức actor, không `Cancelled`/`Completed`; sự kiện còn `Draft`; nếu có `SeatMapSectionId` thì suất diễn đã gán map version và section tồn tại trong snapshot. |
| Hậu điều kiện | Một bản ghi `ticket_types` mới thuộc suất diễn; nếu hạng vé có ghế thì có bản ghi `ticket_type_seat_allocations` tương ứng; nếu `ClientId` trùng và cùng nội dung thì trả lại hạng vé đã có. |
| Luồng chính | 1. Client gửi `POST /api/catalog/shows/{showId}/ticket-types` kèm `Name`, `Price`, `Capacity`, `MinPerOrder`, `MaxPerOrder`, `SeatMapSectionId?`, `SeatDefinitionIds?`, `SaleStartAt`, `SaleEndAt`, `SalesMode?`, `PlannedCapacity?`, `ClientId?`, `ImageMediaId?`, `Description?`.<br>2. Controller đọc `userId`, `organizationId`; thiếu → 401/403.<br>3. Handler đọc aggregate ban đầu theo `ShowId`, kiểm tra sở hữu.<br>4. Mở transaction, khoá `venues` rồi `events`.<br>5. Kiểm tra quyền sở hữu trong transaction.<br>6. Tìm suất diễn; không thấy → 404 `ShowNotFound`.<br>7. Suất diễn `Cancelled`/`Completed` → 409 `ShowNotEditable`.<br>8. Nếu `ClientId` đã tồn tại trong suất diễn: so khớp nội dung request; khác → 409 `EventNotEditable`; trùng → kiểm tra ảnh (nếu có) rồi trả về hạng vé cũ.<br>9. Kiểm tra sự kiện còn `Draft` → 409 `ShowNotEditable`.<br>10. Kiểm tra `SalesMode` hợp lệ, `PlannedCapacity ≥ 0`, `Capacity > 0`.<br>11. Kiểm tra `Price ≥ 0` và không vượt số chữ số thập vị của `Currency`.<br>12. Kiểm tra ảnh (nếu có) tồn tại và thuộc phạm vi.<br>13. Nếu có `SeatMapSectionId`: sự kiện phải offline, suất diễn đã gán map, map hợp lệ, section tồn tại; nếu `Seated` thì lấy `SeatDefinitionIds` (mặc định là toàn bộ ghế của section); nếu `Ga` mà có `SeatDefinitionIds` → 400; kiểm tra capacity theo section; kiểm tra tổng phân bổ của suất diễn.<br>14. Nếu không có `SeatMapSectionId` mà có `SeatDefinitionIds` → 400.<br>15. Gọi `show.AddTicketType(...)`, sau đó `ReplaceSeatAllocations(seatIds, incrementRevision: false)`.<br>16. Nếu có ảnh, `AttachOwnerAsync`.<br>17. `CommitAsync`.<br>18. Đọc lại và trả `200 OK` với `TicketTypeDto` kèm `currency`, thông điệp `Ticket type created.` |
| Luồng thay thế | A1. `ClientId` trùng và nội dung giống: trả lại hạng vé đã có, không tạo thêm.<br>A2. Không gửi `SeatMapSectionId`: hạng vé GA, không phân bổ ghế.<br>A3. `SeatMapSectionId` là section `Seated` mà không gửi `SeatDefinitionIds`: phân bổ toàn bộ ghế của section. |
| Luồng ngoại lệ | E1. Chưa đăng nhập → 401; thiếu ngữ cảnh tổ chức → 403.<br>E2. Không thấy suất diễn → 404 `ShowNotFound`.<br>E3. Ngoài phạm vi tổ chức → 403 `EventNotOwned`.<br>E4. Suất diễn đã đóng → 409 `ShowNotEditable`.<br>E5. `ClientId` trùng nhưng nội dung khác → 409 `EventNotEditable`.<br>E6. Sự kiện không còn `Draft` → 409 `ShowNotEditable`.<br>E7. `SalesMode` không hợp lệ, `PlannedCapacity` âm, `Capacity ≤ 0`, giá âm hoặc sai số chữ số thập phân → 400 `ValidationError`.<br>E8. Ảnh không tồn tại/chưa sẵn sàng → 400 `MediaBannerNotFound`.<br>E9. Sự kiện online dùng section → 400 `SeatMapSectionNotFound`; suất diễn chưa gán map → 400 `SeatMapSectionNotFound`; map không hợp lệ → 400 `SeatMapSectionNotFound`; section không có trong map → 400 `SeatMapSectionNotFound`.<br>E10. Hạng vé GA nhưng có `SeatDefinitionIds` → 400 `ValidationError`.<br>E11. Capacity không khớp ghế hoặc vượt section → 400 `SeatMapSectionCapacityExceeded`.<br>E12. Có `SeatDefinitionIds` nhưng không có section → 400 `ValidationError`. |
| Quy tắc nghiệp vụ | R1. Chỉ tạo hạng vé khi sự kiện còn `Draft`.<br>R2. `Capacity` phải lớn hơn 0; `PlannedCapacity` không âm.<br>R3. Giá không âm và không có nhiều chữ số thập phân hơn số chữ số của tiền tệ sự kiện.<br>R4. Sự kiện online không dùng sơ đồ ghế; muốn phân bổ ghế phải có section trong snapshot đã gán.<br>R5. Hạng vé GA không được phân bổ ghế lẻ.<br>R6. Nếu phân bổ ghế: capacity phải khớp số ghế đã chọn và không vượt sức chứa section.<br>R7. Các hạng vé chưa đóng của cùng suất diễn phải dùng ghế riêng biệt, tổng capacity không vượt section (UNIQUE `(ShowId, SeatDefinitionId)` ở DB).<br>R8. `ClientId` là khoá idempotency trong phạm vi suất diễn.<br>R9. Không thể tạo hạng vé sau khi sự kiện đã công bố. |
| Yêu cầu phi chức năng | P1. Ghi trong transaction có khoá `events`/`venues`; vi phạm UNIQUE của `ticket_types`/`ticket_type_seat_allocations` chuyển thành 409.<br>P2. Đọc map qua `IMapVersionReader`, kiểm tra ảnh qua `IMediaReader`.<br>P3. Không có yêu cầu hiệu năng cụ thể — **Cần xác nhận**. |

### 3. Sequence diagram

![Sequence UC10-04 — Tạo hạng vé](../../diagrams/sequence/by-usecase/seq-UC10-04.png)

*File nguồn: [seq-UC10-04.drawio](../../diagrams/sequence/by-usecase/seq-UC10-04.drawio).*

### 4. Bảng dữ liệu liên quan

**`ticket_types`** — hạng vé.

| Cột | Kiểu | Ràng buộc / mặc định |
|---|---|---|
| `Id` | `uuid` | PK, UNIQUE `(Id, ShowId)` |
| `ShowId` | `uuid` | NOT NULL, FK → `shows(Id)` ON DELETE CASCADE, index `IX_ticket_types_ShowId` |
| `SeatMapSectionId` | `uuid` | NULL (GA), index `IX_ticket_types_SeatMapSectionId` |
| `Name` | `varchar(200)` | NOT NULL |
| `Price` | `numeric(18,2)` | NOT NULL |
| `Capacity` | `integer` | NOT NULL |
| `MinPerOrder` / `MaxPerOrder` | `integer` | NOT NULL |
| `SaleStartAt` / `SaleEndAt` | `timestamptz` | NOT NULL |
| `Status` | `varchar(32)` | NOT NULL |
| `CreatedAt` / `UpdatedAt` | `timestamptz` | NOT NULL |
| `Description` | `varchar(1000)` | NULL |
| `ImageMediaId` | `uuid` | NULL |
| `Revision` | `integer` | NOT NULL, DEFAULT `1` |
| `PlannedCapacity` | `integer` | NULL |
| `SalesMode` | `varchar(32)` | NOT NULL, DEFAULT `'Unconfigured'` |

UNIQUE `(Id, ShowId)` — `AK_ticket_types_Id_ShowId`; UNIQUE partial `(ShowId, SeatMapSectionId)` khi `SeatMapSectionId IS NOT NULL` và `Status <> 'Closed'` — `IX_ticket_types_ShowId_SeatMapSectionId` (mỗi section chỉ có một hạng vé đang mở).

**`ticket_type_seat_allocations`** — phân bổ ghế cho hạng vé.

| Cột | Kiểu | Ràng buộc |
|---|---|---|
| `ShowId` | `uuid` | NOT NULL, một phần PK |
| `SeatDefinitionId` | `uuid` | NOT NULL, một phần PK |
| `TicketTypeId` | `uuid` | NOT NULL, FK → `ticket_types(Id, ShowId)` ON DELETE CASCADE, index |

PK `(ShowId, SeatDefinitionId)` — đảm bảo một ghế không bị phân bổ cho hai hạng vé trong cùng suất diễn.

**Bảng đọc thêm:** `events` (khoá, kiểm tra `Status`, `VenueId`, `Currency`), `venues` (khoá), `shows` (kiểm tra `MapVersionId`), `map_versions`/`map_sections`/`map_rows`/`map_seat_definitions` (qua `IMapVersionReader`), `media_assets` (qua `IMediaReader`).

Quan hệ: `ticket_types.ShowId → shows(Id)`; `ticket_type_seat_allocations.(TicketTypeId, ShowId) → ticket_types(Id, ShowId)`; `ticket_type_seat_allocations.SeatDefinitionId` tham chiếu mềm tới `map_seat_definitions.Id`.

Bản ghi minh hoạ (tổng hợp):

| Id | ShowId | SeatMapSectionId | Name | Price | Capacity | SalesMode |
|---|---|---|---|---|---|---|
| `55555555-5555-5555-5555-555555555555` | `44444444-4444-4444-4444-444444444444` | NULL | Vé thường | 500000.00 | 100 | Unconfigured |

### 5. Mapping hành động người dùng và database

#### 5.1. POST /api/catalog/shows/{showId}/ticket-types

- **Method/đường dẫn:** `POST /api/catalog/shows/{showId}/ticket-types`
- **Handler:** `TicketTypesController.CreateTicketType` → `CreateTicketTypeCommandHandler.HandleAsync`
- **Quyền truy cập:** `RequirePermission("catalog.tickettypes.manage")`; yêu cầu đăng nhập và ngữ cảnh tổ chức.
- **Request:** `CreateTicketTypeRequest` gồm `SeatMapSectionId?`, `Name`, `Price`, `Capacity`, `MinPerOrder`, `MaxPerOrder`, `Description?`, `ImageMediaId?`, `SaleStartAt`, `SaleEndAt`, `ClientId?`, `SeatDefinitionIds?`, `SalesMode?`, `PlannedCapacity?`.
- **Response:** `200 OK` với `ApiResponse<TicketTypeDto>` (kèm `currency` lấy từ sự kiện), thông điệp `Ticket type created.`
- **Lỗi:** 401, 403, 404 `ShowNotFound` / `EventNotFound`, 409 `ShowNotEditable` / `EventNotEditable`, 400 `ValidationError` / `MediaBannerNotFound` / `SeatMapSectionNotFound` / `SeatMapSectionCapacityExceeded`.

Các bước theo thứ tự:

1. **Đọc ngữ cảnh.** `userId`, `organizationId`; thiếu lần lượt 401 và 403.
2. **Đọc aggregate ban đầu (chỉ đọc).**

```sql
-- Tương đương: bước 2
SELECT e.*, s.*
FROM events e
JOIN shows s ON s."EventId" = e."Id"
WHERE s."Id" = @showId;
```

3. **Mở transaction và khoá.**

```sql
-- Tương đương: bước 3
SELECT * FROM venues WHERE "Id" = @venueId FOR UPDATE;
SELECT * FROM events  WHERE "Id" = @eventId FOR UPDATE;
```

4. **Kiểm tra quyền sở hữu và tồn tại suất diễn.** Lệch chủ → 403 `EventNotOwned`; không thấy show → 404 `ShowNotFound`; show `Cancelled`/`Completed` → 409 `ShowNotEditable`.
5. **Xử lý idempotency.** Nếu `ClientId` đã có trong `TicketTypes` của show: `MatchesCreateRequestAsync` kiểm tra giá, capacity, thời gian bán, section…; khác → 409 `EventNotEditable`; trùng → kiểm tra ảnh rồi trả lại hạng vé cũ.
6. **Kiểm tra trạng thái sự kiện.** `Status != Draft` → 409 `ShowNotEditable`.
7. **Kiểm tra tham số.** `SalesMode` không xác định → 400; `PlannedCapacity < 0` → 400; `Capacity <= 0` → 400; `Price < 0` hoặc dư chữ số thập phân so với `CurrencyCatalog.MinorUnitDigits(Currency)` → 400.
8. **Kiểm tra ảnh (nếu có).** `ExistsImageAsync(imageId, "Catalog", OrganizerId, OrganizationId, ownerEntityId: EventId)`; sai → 400 `MediaBannerNotFound`.
9. **Kiểm tra sơ đồ ghế (nếu có `SeatMapSectionId`).**

```sql
-- Tương đương: bước 9 (đọc)
SELECT v."Id", v."VersionNumber", v."SnapshotJson"
FROM map_versions v
WHERE v."Id" = @showMapVersionId;
```

Sự kiện online → 400 `SeatMapSectionNotFound`; show chưa gán map → 400 `SeatMapSectionNotFound`; map không hợp lệ hoặc khác venue → 400 `SeatMapSectionNotFound`; section không có trong snapshot → 400 `SeatMapSectionNotFound`; section `Seated` → lấy `SeatDefinitionIds` (mặc định toàn bộ ghế); section `Ga` mà có `SeatDefinitionIds` → 400; capacity không khớp ghế hoặc vượt section → 400 `SeatMapSectionCapacityExceeded`; tổng phân bổ của show không hợp lệ → 400 `SeatMapSectionCapacityExceeded`.
10. **Kiểm tra `SeatDefinitionIds` khi không có section.** Có `SeatDefinitionIds` mà thiếu `SeatMapSectionId` → 400 `ValidationError`.
11. **Ghi `ticket_types`.**

```sql
-- Tương đương: bước 11
INSERT INTO ticket_types (
    "Id", "ShowId", "SeatMapSectionId", "Name", "Price", "Capacity",
    "MinPerOrder", "MaxPerOrder", "SaleStartAt", "SaleEndAt", "Status",
    "CreatedAt", "UpdatedAt", "Description", "ImageMediaId", "Revision",
    "PlannedCapacity", "SalesMode"
) VALUES (
    @id, @showId, @seatMapSectionId, @name, @price, @capacity,
    @minPerOrder, @maxPerOrder, @saleStartAt, @saleEndAt, @status,
    @now, @now, @description, @imageMediaId, 1,
    @plannedCapacity, @salesMode
);
```

12. **Ghi phân bổ ghế (nếu có).**

```sql
-- Tương đương: bước 12
INSERT INTO ticket_type_seat_allocations ("ShowId", "SeatDefinitionId", "TicketTypeId")
VALUES (@showId, @seatDefinitionId, @ticketTypeId);
```

13. **Gắn ảnh (nếu có).** `AttachOwnerAsync(imageId, "Catalog", EventId, OrganizerId, OrganizationId)` — nằm ngoài transaction chính.
14. **Commit hoặc rollback.** `SaveChangesAsync` → `CommitAsync`; vi phạm UNIQUE của `ticket_types`/`ticket_type_seat_allocations` → 409 `ShowNotEditable` ("A ticket type with the same id or seat-map section already exists for this show."); `40001`/`40P01` → thử lại tối đa 2 lần.
15. **Đọc lại và trả kết quả.** Đọc aggregate theo `ShowId`, lấy hạng vé vừa tạo; không thấy → 404.

---

## Ghi chú chung

- Các câu SQL là **tương đương/minh hoạ**, không phải SQL ghi lại từ runtime; project dùng EF Core.
- Ràng buộc FK thật: `shows.EventId → events(Id)`, `ticket_types.ShowId → shows(Id)`, `ticket_type_seat_allocations.(TicketTypeId, ShowId) → ticket_types(Id, ShowId)`.
- `shows.MapVersionId`, `ticket_types.SeatMapSectionId`, `ticket_type_seat_allocations.SeatDefinitionId` là tham chiếu mềm (không có FK) — đã kiểm tra trong database thật.
- Hằng số `MapDefinitionLimits` và `ShowStatus` khởi tạo chưa trích xuất — đã đánh dấu **Cần xác nhận**.