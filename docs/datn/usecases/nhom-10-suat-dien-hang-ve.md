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

Luồng bắt đầu khi Ban tổ chức gửi `POST /api/catalog/events/{eventId}/shows` kèm `StartAt`, `EndAt`, `ClientId`. `ShowsController.CreateShow` đọc `userId` và `organizationId` từ ngữ cảnh phiên rồi chuyển cho `CreateShowCommandHandler.HandleAsync`. Handler đọc aggregate, mở transaction, khoá `venues` rồi `events` bằng `FOR UPDATE`, kiểm tra lại quyền sở hữu, lệch thì dừng với `403 EventNotOwned`. Handler tìm `ClientId` trong `Shows` của aggregate: đã có thì trả lại suất diễn đó và không ghi mới; chưa có thì gọi `current.AddShow(StartAt, EndAt, id: ClientId)`, thời gian ngoài khoảng sự kiện dẫn tới `400 ShowTimeOutOfEventRange` và sự kiện không còn `Draft` dẫn tới `409 EventNotEditable`. Kết thúc bằng `CommitAsync` và trả `200 OK` với `ShowDto`.

![Sequence UC10-01 — Tạo suất diễn](../../diagrams/sequence/by-usecase/seq-UC10-01.png)

*File nguồn: [seq-UC10-01.drawio](../../diagrams/sequence/by-usecase/seq-UC10-01.drawio).*

### 4. Dữ liệu sử dụng

Use case ghi vào một bảng duy nhất là `shows`, đồng thời đọc `events` để kiểm tra phạm vi và khoảng thời gian, đọc `venues` để lấy khóa khi sự kiện offline, và chỉ ghi `outbox` qua một callback no-op nên không phát sinh sự kiện tích hợp. Trên `shows`, khóa chính là `Id` (`uuid`) và cũng là `ClientId` do client cấp nên đóng vai trò khóa idempotency trong phạm vi một sự kiện. `EventId` (`uuid`, `NOT NULL`, FK tới `events(Id)` với `ON DELETE CASCADE`, index `IX_shows_EventId`) gắn suất diễn vào sự kiện; `StartAt` và `EndAt` (`timestamptz`, `NOT NULL`) là thời gian biểu diễn; `Status` (`varchar(32)`, `NOT NULL`) là trạng thái khởi tạo; `CreatedAt` và `UpdatedAt` (`timestamptz`, `NOT NULL`) là mốc thời gian; `MapVersionId` (`uuid`, `NULL`, index `IX_shows_MapVersionId`) được gán ở UC10-03; `ConfigRevision` (`integer`, `NOT NULL`, DEFAULT `1`) là số phiên bản cấu hình. Các index liên quan còn có `IX_shows_EventId_StartAt` và khóa chính `PK_shows`. Trên `events`, use case đọc `Id`, `OrganizerId`, `OrganizationId`, `StartAt`, `EndAt`, `Status`, `VenueId` và khoá bằng `FOR UPDATE`; bảng này không bị ghi trong use case. Trên `venues`, use case chỉ đọc khóa chính `Id` (`uuid`) để lấy khóa khi sự kiện offline. Về bất biến, database bảo đảm `shows.EventId → events(Id)` là FK thật với `ON DELETE CASCADE`, nên xoá sự kiện sẽ xoá toàn bộ suất diễn; `shows.MapVersionId` chỉ là tham chiếu mềm tới `map_versions.Id`. Các quy tắc chỉ thêm suất diễn khi sự kiện còn `Draft`, thời gian suất diễn phải nằm trong khoảng `Event.StartAt..Event.EndAt`, và thứ tự khoá `venues` trước `events` để tránh deadlock đều do aggregate và mã nguồn cưỡng chế.

### 5. API và phân quyền

Use case có một endpoint duy nhất: `POST /api/catalog/events/{eventId}/shows`, do `ShowsController.CreateShow` tiếp nhận rồi chuyển cho `CreateShowCommandHandler.HandleAsync`. Quyền truy cập được kiểm bằng `RequirePermission("catalog.shows.manage")`, kèm yêu cầu đăng nhập và ngữ cảnh tổ chức. Body là `CreateShowRequest` gồm `StartAt`, `EndAt`, `ClientId`. Thành công trả `200 OK` với `ApiResponse<ShowDto>` (đã kèm `currency` của sự kiện) và thông điệp `Show created.`. Các lỗi có thể xảy ra: `401` khi chưa đăng nhập; `403` `Forbidden` khi thiếu ngữ cảnh tổ chức hoặc `OrganizationId` rỗng; `403` `EventNotOwned` khi sự kiện không thuộc actor; `404` `EventNotFound` khi không thấy sự kiện trong phạm vi; `400` `ShowTimeOutOfEventRange` khi `StartAt`/`EndAt` nằm ngoài khoảng thời gian sự kiện; `409` `EventNotEditable` khi sự kiện không còn `Draft`; `404` `ShowNotFound` khi không tạo được suất diễn sau khi ghi. Về idempotency, nếu `ClientId` khác rỗng và đã có trong `Shows` của aggregate thì handler trả về suất diễn đó và kết thúc mà không ghi mới; nếu client không gửi `ClientId` thì hệ thống sinh `Guid` mới. Về đồng thời, handler dùng khoá bi quan bằng `FOR UPDATE` trên `venues` trước rồi `events`, theo thứ tự id tăng dần để tránh deadlock với luồng lưu sơ đồ; khi PostgreSQL trả `40001` hoặc `40P01` thì hệ thống thử lại tối đa 2 lần, còn mọi ngoại lệ khác gọi `RollbackAsync`.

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

Luồng bắt đầu khi Ban tổ chức gửi `POST /api/catalog/shows/{showId}/map-version` kèm `MapVersionId`. `ShowsController.AssignMapVersion` chuyển cho `AssignMapVersionCommandHandler.HandleAsync`, handler đọc aggregate theo `ShowId`, mở transaction và khoá `venues` trước `events` bằng `FOR UPDATE`. Handler kiểm tra quyền sở hữu, yêu cầu `Status` thuộc `Draft`/`PendingReview` (ngược lại trả `409 ShowNotEditable`) và yêu cầu có `VenueId` (thiếu thì trả `400 SeatMapSectionNotFound`). Handler đọc map version qua `IMapVersionReader`, so `map.Version` với live revision và dừng với `409 MapVersionConflict` khi lệch. Nếu suất diễn chưa gán map, handler kiểm tra từng hạng vé chưa đóng và tổng phân bổ ghế, sai thì trả `400`; cuối cùng gọi `show.AssignMapVersion(MapVersionId)`, `CommitAsync` và trả `200 OK`.

![Sequence UC10-03 — Gán phiên bản sơ đồ cho suất diễn](../../diagrams/sequence/by-usecase/seq-UC10-03.png)

*File nguồn: [seq-UC10-03.drawio](../../diagrams/sequence/by-usecase/seq-UC10-03.drawio).*

### 4. Dữ liệu sử dụng

Use case đọc và cập nhật `shows`, đọc và khoá `events`, chỉ đọc `venues` để lấy khóa, và chỉ đọc `map_versions`, `map_venue_revisions`, `ticket_types`, `ticket_type_seat_allocations` qua `IMapVersionReader` và aggregate. Trên `shows`, cột được cập nhật là `MapVersionId` (`uuid`, `NULL`, index `IX_shows_MapVersionId`), tức suất diễn tham chiếu tới snapshot sơ đồ; khóa chính `Id` (`uuid`) là điều kiện xác định bản ghi; `EventId` (`uuid`, `NOT NULL`, FK tới `events(Id)`) là điều kiện nối với sự kiện; `Status` (`varchar(32)`, `NOT NULL`) phải khác `Cancelled` và `Completed` để nhận map mới; `ConfigRevision` (`integer`, `NOT NULL`, DEFAULT `1`) có thể tăng theo thay đổi cấu hình, nhưng việc cột này có tăng khi gán map hay không **Cần xác nhận**. Trên `events`, use case đọc và khoá `FOR UPDATE` với các cột `Id`, `OrganizerId`, `OrganizationId`, `Status`, `VenueId`; bảng này không bị ghi. Trên `venues`, use case chỉ đọc khóa chính `Id` (`uuid`) để lấy khóa. Các bảng chỉ đọc khác gồm `map_versions` (snapshot, `VersionNumber`, `SnapshotJson`), `map_venue_revisions` (version live), `ticket_types` (kiểm tra `SeatMapSectionId`, `Capacity`, `Status`) và `ticket_type_seat_allocations` (ghế đã phân bổ). Về bất biến, database bảo đảm `shows.EventId → events(Id)` là FK thật với `ON DELETE CASCADE` và `ticket_type_seat_allocations` có UNIQUE `(ShowId, SeatDefinitionId)` nên một ghế không thể được phân bổ cho hai hạng vé trong cùng suất diễn; `shows.MapVersionId` chỉ là tham chiếu mềm tới `map_versions.Id`. Các quy tắc chỉ gán map khi sự kiện còn `Draft` hoặc `PendingReview`, map version phải thuộc đúng venue và phải trùng version live, hạng vé chưa đóng phải dùng ghế riêng biệt và không vượt section đều do mã nguồn cưỡng chế.

### 5. API và phân quyền

Use case có một endpoint duy nhất: `POST /api/catalog/shows/{showId}/map-version`, do `ShowsController.AssignMapVersion` tiếp nhận rồi chuyển cho `AssignMapVersionCommandHandler.HandleAsync`. Quyền truy cập được kiểm bằng `RequirePermission("catalog.shows.manage")`, kèm yêu cầu đăng nhập và ngữ cảnh tổ chức. Body là `AssignMapVersionRequest` gồm `MapVersionId`. Thành công trả `200 OK` với `ApiResponse<ShowDto>` và thông điệp `Map version assigned.`. Các lỗi có thể xảy ra: `401` khi chưa đăng nhập; `403` `EventNotOwned` khi ngoài phạm vi tổ chức hoặc `OrganizationId` rỗng; `404` `ShowNotFound` khi không thấy suất diễn; `409` `ShowNotEditable` khi sự kiện không ở `Draft`/`PendingReview` hoặc suất diễn đã `Cancelled`/`Completed`; `400` `SeatMapSectionNotFound` khi sự kiện online (không có `VenueId`), map version không tồn tại, khác venue, hoặc hạng vé trỏ tới section ngoài snapshot; `409` `MapVersionConflict` khi snapshot không phải bản live mới nhất; `400` `SeatMapSectionCapacityExceeded` khi capacity vượt section hoặc ghế trùng nhau. Về đồng thời, use case dùng khoá bi quan: khoá `venues` rồi `events` bằng `FOR UPDATE` nhằm giảm đua với luồng publish, đọc map qua `IMapVersionReader` thay vì truy vấn trực tiếp bảng của module MapDefinition, và kiểm tra `map.Version` khớp live revision để chặn snapshot cũ; khi PostgreSQL trả `40001` hoặc `40P01` thì hệ thống thử lại tối đa 2 lần. Việc gán lại đúng version đang dùng được coi là idempotent và vẫn chạy kiểm tra phân bổ.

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

Luồng bắt đầu khi Ban tổ chức gửi `POST /api/catalog/shows/{showId}/ticket-types` kèm `Name`, `Price`, `Capacity` và tuỳ chọn `SeatMapSectionId`, `SeatDefinitionIds`, `SalesMode`, `PlannedCapacity`, `ClientId`, `ImageMediaId`. `TicketTypesController.CreateTicketType` chuyển cho `CreateTicketTypeCommandHandler.HandleAsync`, handler đọc aggregate theo `ShowId`, mở transaction và khoá `venues` trước `events` bằng `FOR UPDATE`. Handler kiểm tra quyền sở hữu và trạng thái, xử lý idempotency bằng `MatchesCreateRequestAsync` (khác nội dung thì trả `409 EventNotEditable`, trùng thì trả lại hạng vé cũ), rồi kiểm tra `Status = Draft` của sự kiện và giá theo `CurrencyCatalog.MinorUnitDigits(Currency)`. Khi có `SeatMapSectionId`, handler đọc snapshot qua `IMapVersionReader`, phân biệt nhánh `Seated`/`Ga`, kiểm tra sức chứa; cuối cùng ghi hai bảng, `CommitAsync` và trả `200 OK`.

![Sequence UC10-04 — Tạo hạng vé](../../diagrams/sequence/by-usecase/seq-UC10-04.png)

*File nguồn: [seq-UC10-04.drawio](../../diagrams/sequence/by-usecase/seq-UC10-04.drawio).*

### 4. Dữ liệu sử dụng

Use case ghi vào `ticket_types` và `ticket_type_seat_allocations`, đồng thời đọc `events`, `venues`, `shows`, `map_versions`, `map_sections`, `map_rows`, `map_seat_definitions` và `media_assets`. `ticket_types` có khóa chính `Id` (`uuid`) và UNIQUE `(Id, ShowId)` qua `AK_ticket_types_Id_ShowId`; `ShowId` (`uuid`, `NOT NULL`, FK tới `shows(Id)` với `ON DELETE CASCADE`, index `IX_ticket_types_ShowId`) gắn hạng vé vào suất diễn; `SeatMapSectionId` (`uuid`, `NULL` cho hạng vé GA, index `IX_ticket_types_SeatMapSectionId`) trỏ tới section trong snapshot. Các cột `NOT NULL` gồm `Name`, `Price` (`numeric(18,2)`), `Capacity`, `MinPerOrder`, `MaxPerOrder`, `SaleStartAt`, `SaleEndAt`, `Status`, `CreatedAt`, `UpdatedAt`, `Revision` (DEFAULT `1`) và `SalesMode` (DEFAULT `'Unconfigured'`); `Description`, `ImageMediaId` và `PlannedCapacity` đều `NULL`. Ràng buộc UNIQUE partial `(ShowId, SeatMapSectionId)` khi `SeatMapSectionId IS NOT NULL` và `Status <> 'Closed'`, qua index `IX_ticket_types_ShowId_SeatMapSectionId`, bảo đảm mỗi section chỉ có một hạng vé đang mở. `ticket_type_seat_allocations` có khóa chính là cặp `(ShowId, SeatDefinitionId)` gồm hai cột `uuid` `NOT NULL` nên một ghế không thể được phân bổ cho hai hạng vé trong cùng suất diễn; `TicketTypeId` (`uuid`, `NOT NULL`, FK tới `ticket_types(Id, ShowId)` với `ON DELETE CASCADE`) trỏ về hạng vé sở hữu. Các bảng chỉ đọc gồm `events` (kiểm tra `Status`, `VenueId`, `Currency`), `venues`, `shows` (kiểm tra `MapVersionId`), `map_versions`, `map_sections`, `map_rows`, `map_seat_definitions` qua `IMapVersionReader` và `media_assets` qua `IMediaReader`. Về tham chiếu, `ticket_types.ShowId → shows(Id)` và `ticket_type_seat_allocations.(TicketTypeId, ShowId) → ticket_types(Id, ShowId)` là FK thật, còn `SeatMapSectionId` và `SeatDefinitionId` là tham chiếu mềm. Các quy tắc `Capacity > 0`, `PlannedCapacity >= 0`, giá không âm và không dư chữ số thập phân so với tiền tệ, hạng vé GA không phân bổ ghế lẻ, cùng tổng phân bổ không vượt section đều do mã nguồn cưỡng chế.

### 5. API và phân quyền

Use case có một endpoint duy nhất: `POST /api/catalog/shows/{showId}/ticket-types`, do `TicketTypesController.CreateTicketType` tiếp nhận rồi chuyển cho `CreateTicketTypeCommandHandler.HandleAsync`. Quyền truy cập được kiểm bằng `RequirePermission("catalog.tickettypes.manage")`, kèm yêu cầu đăng nhập và ngữ cảnh tổ chức. Body là `CreateTicketTypeRequest` với các trường đã liệt kê ở mục 2. Thành công trả `200 OK` với `ApiResponse<TicketTypeDto>` (kèm `currency` lấy từ sự kiện) và thông điệp `Ticket type created.`. Các lỗi: `401` khi chưa đăng nhập; `403` khi thiếu ngữ cảnh tổ chức hoặc `EventNotOwned`; `404` `ShowNotFound` hoặc `EventNotFound`; `409` `ShowNotEditable` hoặc `EventNotEditable` khi suất diễn đã đóng, sự kiện không còn `Draft`, hoặc `ClientId` trùng nhưng nội dung khác; `400` `ValidationError` khi `SalesMode` không xác định, `PlannedCapacity` âm, `Capacity <= 0`, giá âm hoặc sai số chữ số thập phân, và khi có `SeatDefinitionIds` mà thiếu `SeatMapSectionId`; `400` `MediaBannerNotFound` khi ảnh không tồn tại hoặc chưa sẵn sàng; `400` `SeatMapSectionNotFound` khi sự kiện online dùng section, suất diễn chưa gán map, map không hợp lệ, hoặc section không có trong map; `400` `SeatMapSectionCapacityExceeded` khi capacity không khớp ghế hoặc vượt section. Về idempotency, nếu `ClientId` đã có trong `TicketTypes` của suất diễn thì `MatchesCreateRequestAsync` so khớp giá, capacity, thời gian bán và section: khác thì trả `409 EventNotEditable`, trùng thì kiểm tra ảnh rồi trả lại hạng vé cũ. Về đồng thời, handler dùng khoá bi quan `FOR UPDATE` trên `venues` trước rồi `events`, và vi phạm UNIQUE của `ticket_types` hoặc `ticket_type_seat_allocations` được chuyển thành `409` với thông điệp "A ticket type with the same id or seat-map section already exists for this show."; PostgreSQL trả `40001`/`40P01` thì hệ thống thử lại tối đa 2 lần. Ảnh gắn qua `AttachOwnerAsync` nằm ngoài transaction chính.

---

## Ghi chú chung

- Các câu SQL là **tương đương/minh hoạ**, không phải SQL ghi lại từ runtime; project dùng EF Core.
- Ràng buộc FK thật: `shows.EventId → events(Id)`, `ticket_types.ShowId → shows(Id)`, `ticket_type_seat_allocations.(TicketTypeId, ShowId) → ticket_types(Id, ShowId)`.
- `shows.MapVersionId`, `ticket_types.SeatMapSectionId`, `ticket_type_seat_allocations.SeatDefinitionId` là tham chiếu mềm (không có FK) — đã kiểm tra trong database thật.
- Hằng số `MapDefinitionLimits` và `ShowStatus` khởi tạo chưa trích xuất — đã đánh dấu **Cần xác nhận**.