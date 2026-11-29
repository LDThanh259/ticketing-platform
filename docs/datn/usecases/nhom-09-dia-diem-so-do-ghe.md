# Đặc tả backend — Nhóm 09: Quản lý địa điểm và sơ đồ ghế

Tài liệu thuộc gói đặc tả use case cốt lõi của báo cáo ĐATN. Danh mục UC chuẩn:
[10-core-usecase-catalog.md](../10-core-usecase-catalog.md). Chỉ dùng sequence có sẵn, không vẽ lại.

## Sơ đồ use case của nhóm

![Use case diagram nhóm 09 — Quản lý địa điểm và sơ đồ ghế](uc-09-1-dia-diem-so-do-ghe.png)

*Nguồn: trang `09.1 · Quản lý địa điểm và sơ đồ ghế` trong [uc-full-he-thong.drawio](../../diagrams/usecase/uc-full-he-thong.drawio).*

---

## UC09-01 — Tạo địa điểm tổ chức

### 1. Tóm tắt chức năng

Use case cho phép Ban tổ chức tạo mới một địa điểm (venue) thuộc tổ chức của mình để dùng chung cho nhiều sự kiện. Actor là người dùng đã đăng nhập, có quyền `catalog.events.create`, và phải có ngữ cảnh tổ chức. Hệ thống ghi một bản ghi `venues` với tên và địa chỉ hành chính; thao tác có idempotency theo `ClientId` để client gửi lại không tạo bản trùng.

### 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC09-01 |
| Tên | Tạo địa điểm tổ chức |
| Mô tả | Ban tổ chức khởi tạo một địa điểm mới (tên, tỉnh/phường/xã, địa chỉ chi tiết) thuộc tổ chức của mình, dùng làm `VenueId` cho sự kiện offline. |
| Tác nhân | Ban tổ chức (owner/thành viên có quyền) |
| Mức độ ưu tiên | Cao |
| Tiền điều kiện | Người dùng đã đăng nhập; có `catalog.events.create`; có ngữ cảnh tổ chức; `Name` khác rỗng. |
| Hậu điều kiện | Một bản ghi `venues` mới được lưu với `OrganizerId` và `OrganizationId` của actor; nếu `ClientId` trùng thì trả lại địa điểm đã có và không tạo thêm. |
| Luồng chính | 1. Client gửi `POST /api/catalog/venues` kèm `Name`, `Province`, `District`, `Ward`, `AddressDetail`, `ClientId`.<br>2. Controller đọc `userId`; thiếu → 401.<br>3. Controller đọc `organizationId`; thiếu → 403.<br>4. Handler kiểm tra `OrganizationId` khác rỗng.<br>5. Kiểm tra `Name` không rỗng; rỗng → `ValidationError`.<br>6. Nếu `ClientId` khác rỗng: tra `venues` theo `Id = ClientId`; nếu có và khác chủ sở hữu → 409 `Forbidden`; nếu có và cùng chủ sở hữu → trả lại bản ghi hiện có.<br>7. Gọi `Venue.Create(...)` với `id = ClientId`.<br>8. `ICatalogRepository.AddVenueAsync`.<br>9. Ghi log và trả `200 OK` kèm `VenueDto`, thông điệp `Venue created.` |
| Luồng thay thế | A1. `ClientId` đã tồn tại và cùng `OrganizerId`/`OrganizationId`: trả về venue hiện có, không ghi mới.<br>A2. Client không gửi `ClientId`: hệ thống sinh `Guid` mới. |
| Luồng ngoại lệ | E1. Chưa đăng nhập → 401.<br>E2. Không có ngữ cảnh tổ chức hoặc `OrganizationId` rỗng → 403 `Forbidden`.<br>E3. `Name` rỗng → 400 `ValidationError` ("Venue name is required.").<br>E4. `ClientId` đã thuộc tổ chức/người khác → 409 `Forbidden`. |
| Quy tắc nghiệp vụ | R1. Địa điểm luôn thuộc một tổ chức; không có địa điểm dùng chung giữa các tổ chức.<br>R2. `Name` là bắt buộc.<br>R3. `ClientId` đóng vai trò khoá idempotency và cũng là `Id` của thực thể.<br>R4. Việc sửa địa điểm sau khi tạo phải dùng `PUT /api/catalog/venues/{id}` để giữ nguyên `Id`, tránh mất liên kết `map_sections.CatalogVenueId`.<br>R5. Địa chỉ hành chính (`Province`/`District`/`Ward`/`AddressDetail`) không bắt buộc ở tầng application. |
| Yêu cầu phi chức năng | P1. Ghi log thông tin `VenueId`.<br>P2. Không có yêu cầu hiệu năng cụ thể được xác nhận trong mã nguồn — **Cần xác nhận**. |

### 3. Sequence diagram

Luồng bắt đầu khi Ban tổ chức gửi `POST /api/catalog/venues` kèm `Name`, `Province`, `District`, `Ward`, `AddressDetail` và `ClientId`. `VenuesController.CreateVenue` đọc `userId` từ `ICurrentUserContext` và `organizationId` từ `OrganizationContext.TryRead(HttpContext)`, rồi chuyển cho `CreateVenueCommandHandler.HandleAsync`. Handler kiểm tra `OrganizationId` khác rỗng, kiểm tra `Name` không rỗng, và nếu `ClientId` khác rỗng thì tra `venues` theo `Id = ClientId` để phân biệt hai nhánh: bản ghi đã tồn tại cùng `OrganizerId`/`OrganizationId` dẫn tới việc trả lại địa điểm hiện có, còn khác chủ sở hữu dẫn tới `409 Forbidden`. Nhánh thông thường gọi `Venue.Create(...)` với `id = ClientId` rồi `ICatalogRepository.AddVenueAsync`, ghi log và kết thúc bằng `200 OK` kèm `VenueDto`.

![Sequence UC09-01 — Tạo địa điểm tổ chức](../../diagrams/sequence/by-usecase/seq-UC09-01.png)

*File nguồn: [seq-UC09-01.drawio](../../diagrams/sequence/by-usecase/seq-UC09-01.drawio).*

### 4. Dữ liệu sử dụng

Use case chỉ ghi vào một bảng là `venues`, nơi lưu địa điểm tổ chức dùng chung cho nhiều sự kiện. Khóa chính là `Id` (`uuid`), và khi client gửi `ClientId` thì giá trị đó được dùng làm `Id` nên đồng thời là khóa idempotency. `Name` (`varchar(300)`) là `NOT NULL` và bắt buộc ở tầng nghiệp vụ; `Province`, `District`, `Ward` (`varchar(100)`) và `AddressDetail` (`varchar(500)`) đều `NULL`, tức địa chỉ hành chính không bắt buộc ở tầng application. `CreatedAt` và `UpdatedAt` (`timestamptz`) là `NOT NULL`; `OrganizerId` (`uuid`) là `NULL` và ghi người tạo, còn `OrganizationId` (`uuid`) là `NOT NULL`, đồng thời là FK tới `organizations(id)` với `ON DELETE RESTRICT` và có index `IX_venues_OrganizationId`. Các index liên quan còn có `IX_venues_OrganizerId` và khóa chính `PK_venues`. Về tham chiếu, `map_sections.CatalogVenueId`, `map_venue_images.CatalogVenueId` và `map_versions.CatalogVenueId` là tham chiếu mềm tới `venues.Id`, không có FK trong database; use case không ghi vào các bảng này. Về bất biến, database bảo đảm `venues.OrganizationId → organizations(id)` là FK thật với `ON DELETE RESTRICT`, nên không thể xóa tổ chức đang còn địa điểm; việc `Id` bất biến sau khi tạo, việc `Name` không rỗng và việc không chia sẻ địa điểm giữa các tổ chức là quy tắc do mã nguồn cưỡng chế. Việc sửa địa điểm phải dùng `PUT /api/catalog/venues/{id}` để giữ nguyên `Id` cũng là quy tắc ứng dụng, nhằm tránh mất liên kết `map_sections.CatalogVenueId`.

### 5. API và phân quyền

Use case có một endpoint duy nhất: `POST /api/catalog/venues`, do `VenuesController.CreateVenue` tiếp nhận rồi chuyển cho `CreateVenueCommandHandler.HandleAsync`. Quyền truy cập được kiểm bằng `RequirePermission("catalog.events.create")`, đồng thời yêu cầu đăng nhập và có ngữ cảnh tổ chức. Body là `CreateVenueRequest` gồm `Name`, `Province`, `District`, `Ward`, `AddressDetail`, `ClientId`. Thành công trả `200 OK` với `ApiResponse<VenueDto>` và thông điệp `Venue created.`. Các lỗi có thể xảy ra: `401` khi chưa đăng nhập; `403` `Forbidden` khi thiếu ngữ cảnh tổ chức hoặc `OrganizationId` rỗng; `400` `ValidationError` khi `Name` rỗng, với thông điệp "Venue name is required."; `409` `Forbidden` khi `ClientId` đã thuộc tổ chức hoặc người khác. Về idempotency, nếu `ClientId` khác rỗng thì handler tra `venues` theo `Id = ClientId` trước khi ghi: bản ghi tồn tại và cùng `OrganizerId`/`OrganizationId` sẽ được trả về ngay và use case kết thúc mà không ghi mới; bản ghi tồn tại nhưng khác chủ sở hữu bị từ chối bằng `409`. Nếu client không gửi `ClientId`, hệ thống sinh `Guid` mới. Handler không mở transaction tường minh; tính nguyên tử do `AddVenueAsync` và `SaveChangesAsync` của EF Core quản lý, và chi tiết này **Cần xác nhận** nếu cần kết luận cho trường hợp có nhiều lệnh ghi.

---

## UC09-06 — Thiết kế và lưu khu vực, hàng, ghế, ảnh nền

### 1. Tóm tắt chức năng

Use case cho phép Ban tổ chức chỉnh sửa toàn bộ sơ đồ ghế của một địa điểm theo cơ chế replace-all: gửi lên danh sách section kèm hàng và ghế, hệ thống xoá phần không còn dùng, upsert phần còn lại và tăng phiên bản live. Thao tác bắt buộc header `If-Match` chứa đúng version hiện tại, chạy trong transaction `Serializable`, và bị chặn nếu địa điểm còn sự kiện public chưa gắn map version bất biến.

### 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC09-06 |
| Tên | Thiết kế và lưu khu vực, hàng, ghế, ảnh nền |
| Mô tả | Ban tổ chức lưu toàn bộ sơ đồ ghế của địa điểm (section, hàng, ghế, ảnh nền, góc xoay) theo cơ chế replace-all, có kiểm soát xung đột bằng `If-Match` và tăng version live. |
| Tác nhân | Ban tổ chức (owner/thành viên có quyền) |
| Mức độ ưu tiên | Cao |
| Tiền điều kiện | Người dùng đã đăng nhập; có `catalog.events.update`; có ngữ cảnh tổ chức; địa điểm tồn tại và thuộc phạm vi; không còn event public chưa gắn map version; header `If-Match` là một version cụ thể. |
| Hậu điều kiện | `map_sections`, `map_rows`, `map_seat_definitions` phản ánh đúng payload; `map_venue_images` được thêm/sửa/xoá; `map_venue_revisions.Version` tăng thêm 1. Nếu lỗi, toàn bộ thay đổi bị rollback. |
| Luồng chính | 1. Client gửi `PUT /api/map/venues/{venueId}` kèm `If-Match: <version>`, body `SaveVenueMapRequest` (`Sections`, `MapImageUrl`, `MapImageRotation`, `RemoveMapImage`, `ExpectedVersion`).<br>2. Controller đọc `userId`, `organizationId`; thiếu → 401/403.<br>3. Kiểm tra `If-Match`: không có → 428; nhiều giá trị hoặc rỗng → 400; `*` hoặc `W/` → 400; không parse được `long ≥ 0` → 400; lệch `expectedVersion` trong body → 400.<br>4. Gán `ExpectedVersion = If-Match` rồi gọi `VenueMapService.SaveVenueMapAsync`.<br>5. Kiểm tra `organizationId` khác rỗng → 403.<br>6. Lấy write-lock theo venue (`ExecuteWithVenueWriteLockAsync`).<br>7. `EnsureWriteScopeAsync`: kiểm tra phạm vi venue, chặn nếu còn event public chưa gắn map version.<br>8. `Validate(request)`: kiểm tra số section/hàng/ghế, số đỉnh polygon, `SeatCount` từng hàng.<br>9. Mở transaction `Serializable`.<br>10. `INSERT ... ON CONFLICT DO NOTHING` vào `map_venue_revisions` để tạo hàng revision cho venue mới.<br>11. Đọc revision hiện tại; nếu `ExpectedVersion` lệch → 409.<br>12. Xử lý ảnh nền: kiểm tra URL là media nội bộ, tồn tại, thuộc venue; gắn quan hệ sở hữu; thêm mới / cập nhật / xoá theo `RemoveMapImage`.<br>13. Đọc section hiện có kèm hàng và ghế.<br>14. Xác định section cần giữ (theo `Id`, hoặc theo tên khi payload không có `Id`); `Id` lạ → lỗi validation.<br>15. Xoá section không còn trong payload; nếu section đang được `ticket_types` tham chiếu → 409.<br>16. Upsert từng section; nếu giảm `GaCapacity` xuống dưới capacity của `ticket_types` đang tham chiếu → 409.<br>17. Ghi hàng và ghế (`ApplyRows`, clamp số ghế mỗi hàng theo `MaxSeatsPerRow`).<br>18. Tăng `map_venue_revisions.Version = current + 1`, cập nhật `UpdatedAt`.<br>19. `SaveChangesAsync`.<br>20. `CommitAsync`; lỗi concurrency → rollback và 409.<br>21. Trả `200 OK` với `SaveVenueMapResult`. |
| Luồng thay thế | A1. Payload không chứa `Id` section: hệ thống so khớp theo tên để giữ `Id` cũ.<br>A2. `MapImageRotation = null`: giữ nguyên góc xoay hiện tại.<br>A3. `ExpectedVersion` không gửi trong body: chỉ dùng `If-Match`. |
| Luồng ngoại lệ | E1. Thiếu `If-Match` → 428 `Precondition Required`.<br>E2. `If-Match` không hợp lệ / wildcard / weak → 400 `ValidationError`.<br>E3. Chưa đăng nhập → 401; thiếu ngữ cảnh tổ chức hoặc không đủ quyền với venue → 403.<br>E4. Địa điểm không tồn tại → 404.<br>E5. Dữ liệu sơ đồ sai (quá số section/hàng/ghế, polygon quá nhiều đỉnh, `SeatCount` âm) → 422 `ValidationError`.<br>E6. Version xung đột → 409 `MapVersionConflict`.<br>E7. Còn event public chưa gắn map version → 409 `MapImmutable`.<br>E8. Section đang được `ticket_types` tham chiếu hoặc bị giảm capacity → 409 `Conflict`. |
| Quy tắc nghiệp vụ | R1. `If-Match` là bắt buộc và phải là một version cụ thể; không hỗ trợ wildcard/weak ETag.<br>R2. Không được sửa sơ đồ live khi còn event public chưa gắn map version bất biến.<br>R3. Replace-all: section không có trong payload sẽ bị xoá, trừ khi đang được `ticket_types` tham chiếu.<br>R4. `GaCapacity` chỉ có giá trị với section type `Ga`; section `Seated` phải để `NULL` (ràng buộc `chk_section_type_capacity`).<br>R5. Không được hạ capacity của section xuống dưới capacity lớn nhất mà `ticket_types` đang tham chiếu.<br>R6. Ảnh nền phải là URL media nội bộ, đã sẵn sàng và thuộc đúng venue.<br>R7. Mỗi lần lưu thành công làm tăng `Version` đúng 1.<br>R8. Giới hạn số lượng: `MaxTotalSections`, `MaxTotalRows`, `MaxTotalSeats`, `MaxRowsPerSection`, `MaxSeatsPerRow`, `MaxPolygonVertices` — giá trị cụ thể **Cần xác nhận**. |
| Yêu cầu phi chức năng | P1. Transaction `Serializable`; bắt `40001`/`23505` để trả 409 thay vì lỗi 500.<br>P2. `RequestSizeLimit` = `MapDefinitionLimits.MaxRequestBodyBytes`.<br>P3. Write-lock theo venue để tránh hai client lưu đồng thời.<br>P4. Không có ngưỡng thời gian phản hồi cụ thể — **Cần xác nhận**. |

### 3. Sequence diagram

Luồng bắt đầu khi Ban tổ chức gửi `PUT /api/map/venues/{venueId}` kèm header `If-Match` và body `SaveVenueMapRequest`. `VenueMapsController.SaveVenueMap` chuyển cho `VenueMapService.SaveVenueMapAsync`, service kiểm tra `If-Match` rồi lấy write-lock theo venue qua `ExecuteWithVenueWriteLockAsync`. Sau `EnsureWriteScopeAsync` và `Validate(request)`, service mở transaction `Serializable`, bảo đảm hàng `map_venue_revisions`, so `ExpectedVersion` với `Version` và dừng với `409 MapVersionConflict` khi lệch. Tiếp đó service xử lý ảnh nền qua `IMediaReader`, xoá section không còn trong payload sau khi kiểm tra `HasTicketTypeReferenceAsync`, upsert section còn lại, ghi lại hàng và ghế bằng `ApplyRows` rồi tăng `Version` thêm 1. Kết thúc bằng `CommitAsync` và trả `200 OK` với `SaveVenueMapResult`; lỗi concurrency dẫn tới rollback và `409`.

![Sequence UC09-06 — Thiết kế và lưu sơ đồ ghế](../../diagrams/sequence/by-usecase/seq-UC09-06.png)

*File nguồn: [seq-UC09-06.drawio](../../diagrams/sequence/by-usecase/seq-UC09-06.drawio).*

### 4. Dữ liệu sử dụng

Use case ghi vào năm bảng của module sơ đồ và chỉ đọc ba bảng khác. `map_sections` lưu khu vực với khóa chính `Id` (`uuid`), `CatalogVenueId` (`uuid`, `NOT NULL`, index `IX_map_sections_CatalogVenueId`), `Name` (`varchar(200)`, `NOT NULL`), `Type` (`varchar(32)`, `NOT NULL`, chỉ nhận `Seated` hoặc `Ga`), `PolygonPointsJson` (`jsonb`, `NULL`) và `Color` (`varchar(32)`, `NULL`); `GaCapacity` (`integer`, `NULL`) mang CHECK `chk_section_type_capacity` nên chỉ section `Ga` mới có capacity, còn section `Seated` phải để `NULL`. `map_rows` lưu hàng ghế với khóa chính `Id`, `SectionId` (`uuid`, `NOT NULL`, FK tới `map_sections(Id)` với `ON DELETE CASCADE`), `RowLabel` (`varchar(50)`, `NOT NULL`), `DisplayOrder` (`integer`, `NOT NULL`), kèm UNIQUE `(SectionId, RowLabel)` qua index `IX_map_rows_SectionId_RowLabel`. `map_seat_definitions` lưu ghế với khóa chính `Id`, `RowId` (`uuid`, `NOT NULL`, FK tới `map_rows(Id)` với `ON DELETE CASCADE`), `SeatNumber` (`varchar(50)`, `NOT NULL`), `PositionX`/`PositionY` (`numeric(18,4)`, `NULL`), `IsActive` (`boolean`, `NOT NULL`), kèm UNIQUE `(RowId, SeatNumber)` và index partial `IX_map_seat_definitions_IsActive` trên `IsActive = true`. `map_venue_images` lưu ảnh nền với khóa chính `Id`, `CatalogVenueId` (`uuid`, `NOT NULL`, UNIQUE index `IX_map_venue_images_CatalogVenueId` nên mỗi venue tối đa một ảnh nền), `MapImageUrl` (`varchar(1000)`, `NOT NULL`), `CreatedAt` (`timestamptz`, `NOT NULL`), `Rotation` (`integer`, `NOT NULL`, DEFAULT `0`). `map_venue_revisions` là version live với khóa chính `CatalogVenueId` (`uuid`), `Version` (`bigint`, `NOT NULL`), `UpdatedAt` (`timestamptz`, `NOT NULL`). Các bảng chỉ đọc gồm `ticket_types` (kiểm tra tham chiếu section qua `HasTicketTypeReferenceAsync`, `GetMaxTicketTypeCapacityAsync`), `events` (kiểm tra event public qua `HasLegacyPublicEventAsync`) và `media_assets` (qua `IMediaReader`). Về bất biến, database bảo đảm `map_rows.SectionId → map_sections.Id` và `map_seat_definitions.RowId → map_rows.Id` là FK thật có cascade, nên xoá section tự động xoá hàng và ghế; `map_sections.CatalogVenueId` chỉ là tham chiếu mềm tới `venues.Id`. Các quy tắc replace-all và việc mỗi lần lưu chỉ tăng `Version` đúng 1 do mã nguồn cưỡng chế, không phải ràng buộc cột.

### 5. API và phân quyền

Use case có một endpoint duy nhất: `PUT /api/map/venues/{venueId}`, do `VenueMapsController.SaveVenueMap` tiếp nhận rồi chuyển cho `VenueMapService.SaveVenueMapAsync` và `SaveVenueMapLockedAsync`. Quyền truy cập được kiểm bằng `RequirePermission("catalog.events.update")`, kèm yêu cầu đăng nhập, ngữ cảnh tổ chức và phạm vi ghi trên venue. Header `If-Match` là bắt buộc và phải là một version cụ thể; body là `SaveVenueMapRequest` gồm `Sections[]` (mỗi section có `Id?`, `Name`, `Type`, `Points`, `Color`, `GaCapacity`, `Rows[]` với `RowLabel`, `SeatCount`, `Seats[]`), `MapImageUrl?`, `MapImageRotation?`, `RemoveMapImage`, `ExpectedVersion?`; kích thước request bị giới hạn bởi `RequestSizeLimit` bằng `MapDefinitionLimits.MaxRequestBodyBytes`. Thành công trả `200 OK` với `ApiResponse<SaveVenueMapResult>` và thông điệp `Đã lưu sơ đồ chỗ ngồi.`. Các lỗi gồm `428` khi thiếu `If-Match`; `400` khi `If-Match` sai định dạng (nhiều giá trị, rỗng, `*`, `W/`, còn dấu `"` bên trong, không parse được `long` không âm) hoặc lệch `ExpectedVersion` trong body; `401`, `403`, `404`; `422` `VenueMapValidationException` khi vượt giới hạn section, hàng, ghế, đỉnh polygon hoặc `SeatCount` âm; `409` với các mã `MapVersionConflict`, `MapImmutable`, `Conflict`. Về đồng thời, use case dùng write-lock ở tầng ứng dụng theo venue để hai lần lưu không chạy song song, kết hợp transaction `Serializable` và so sánh `ExpectedVersion` với `Version` trong `map_venue_revisions`; `DbUpdateConcurrencyException` và vi phạm UNIQUE của `map_venue_revisions` dẫn tới rollback và `409 MapVersionConflict`, còn lỗi tuần tự hoá `40001` và trùng khoá `23505` được bắt để trả `409` thay vì `500`.

---

## UC09-07 — Tạo phiên bản snapshot của sơ đồ

### 1. Tóm tắt chức năng

Use case đóng băng trạng thái hiện tại của sơ đồ thành một bản snapshot bất biến để sự kiện có thể tham chiếu lâu dài. Actor là Ban tổ chức có quyền `catalog.events.update`. Hệ thống ghi một bản ghi `map_versions` với `VersionNumber` tăng dần và `SnapshotJson` là ảnh chụp của sơ đồ; thao tác idempotent theo `resourceId` do client cấp, chạy trong transaction `Serializable`.

### 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC09-07 |
| Tên | Tạo phiên bản snapshot của sơ đồ |
| Mô tả | Ban tổ chức tạo một phiên bản snapshot bất biến từ sơ đồ live (hoặc từ payload thay thế), đánh số liên tục trong phạm vi venue, để gán cho suất diễn. |
| Tác nhân | Ban tổ chức (owner/thành viên có quyền) |
| Mức độ ưu tiên | Cao |
| Tiền điều kiện | Người dùng đã đăng nhập; có `catalog.events.update`; có ngữ cảnh tổ chức; venue tồn tại và thuộc phạm vi; `resourceId` khác rỗng; `expectedVersion` ≥ 0 (nếu có). |
| Hậu điều kiện | Một bản ghi `map_versions` mới với `VersionNumber = max + 1`, `SchemaVersion = 1`, `SnapshotJson` là ảnh chụp; ảnh nền (nếu có) được đánh dấu public; nếu `resourceId` đã tồn tại thì trả lại phiên bản cũ và không tạo thêm. |
| Luồng chính | 1. Client gửi `POST /api/map/venues/{venueId}/versions` kèm `ResourceId`, `ExpectedVersion`, `Snapshot?`, `SourceEventId?`.<br>2. Controller đọc `userId`, `organizationId`; thiếu → 401/403.<br>3. Service kiểm tra `organizationId`, `resourceId`, `expectedVersion`.<br>4. `EnsureVenueScopeAsync` (kiểm tra phạm vi, không chặn ghi).<br>5. Mở transaction `Serializable`.<br>6. Tra `map_versions` theo `Id = resourceId`; nếu đã tồn tại: kiểm tra đúng venue, kiểm tra revision, commit, đánh dấu ảnh public, trả về.<br>7. Đọc sơ đồ live `GetVenueMapCoreAsync`.<br>8. Nếu không có `Snapshot`: dùng sơ đồ live; không tồn tại → 404; `ExpectedVersion` lệch → 409.<br>9. Nếu có `Snapshot`: validate payload, kiểm tra version (trừ khi có `SourceEventId`), kiểm tra ảnh, dựng map từ snapshot.<br>10. Tính `VersionNumber = max(VersionNumber) + 1`.<br>11. Serialize `SnapshotJson`; kiểm tra kích thước ≤ `MaxSnapshotBytes`.<br>12. `MapVersion.Create(resourceId, venueId, number, 1, snapshotJson, UtcNow, sourceEventId)` rồi `SaveChangesAsync`.<br>13. Nếu `DbUpdateException`: rollback, tra lại `resourceId`; nếu có → trả về bản đã tạo; nếu không → 409.<br>14. `CommitAsync`.<br>15. Đánh dấu ảnh nền của snapshot là public.<br>16. Trả `201 Created` với `MapVersionView`. |
| Luồng thay thế | A1. Có `SourceEventId` và `ExpectedVersion` lệch: bỏ qua kiểm tra version, cho phép tạo snapshot cho event mới.<br>A2. `resourceId` đã tồn tại (replay): trả lại phiên bản cũ.<br>A3. Snapshot vượt `MaxSnapshotBytes` → 422. |
| Luồng ngoại lệ | E1. Chưa đăng nhập → 401; thiếu ngữ cảnh tổ chức → 403.<br>E2. Không đủ quyền với venue → 403.<br>E3. `resourceId` rỗng → 422.<br>E4. `expectedVersion` âm → 422.<br>E5. Venue/sơ đồ không tồn tại → 404.<br>E6. `ExpectedVersion` lệch → 409 `MapVersionConflict`.<br>E7. `resourceId` đã dùng cho venue khác → 409 `Conflict`.<br>E8. Tạo đồng thời thất bại → 409 `Conflict`. |
| Quy tắc nghiệp vụ | R1. Snapshot là bất biến: đã tạo thì không sửa; muốn thay đổi phải tạo phiên bản mới.<br>R2. `resourceId` do client cấp là khoá idempotency.<br>R3. `VersionNumber` liên tục trong phạm vi venue; UNIQUE `(CatalogVenueId, VersionNumber)`.<br>R4. `SchemaVersion` khởi tạo bằng `1`.<br>R5. Tạo snapshot là thao tác chỉ đọc với sơ đồ live; không bị chặn bởi `MapImmutable`.<br>R6. Ảnh nền trong snapshot phải được đánh dấu public để client xem được.<br>R7. Kích thước snapshot ≤ `MaxSnapshotBytes`. |
| Yêu cầu phi chức năng | P1. Transaction `Serializable`; xử lý `DbUpdateException` do đua `resourceId`.<br>P2. `RequestSizeLimit` = `MapDefinitionLimits.MaxRequestBodyBytes`.<br>P3. Không có ngưỡng thời gian phản hồi cụ thể — **Cần xác nhận**. |

### 3. Sequence diagram

Luồng bắt đầu khi Ban tổ chức gửi `POST /api/map/venues/{venueId}/versions` kèm `ResourceId` và tuỳ chọn `ExpectedVersion`, `Snapshot`, `SourceEventId`. `VenueMapsController.CreateVersion` chuyển cho `VenueMapService.CreateMapVersionAsync`, service gọi `EnsureVenueScopeAsync` rồi mở transaction `Serializable`. Handler tra `map_versions` theo `resourceId`: nếu đã tồn tại đúng venue thì trả lại phiên bản cũ, còn thuộc venue khác thì trả `409 Conflict`. Nhánh thông thường đọc sơ đồ live bằng `GetVenueMapCoreAsync`, hoặc dựng map từ `Snapshot`, tính `VersionNumber = max(VersionNumber) + 1`, serialize `SnapshotJson` và kiểm tra `MaxSnapshotBytes`, rồi gọi `MapVersion.Create`. Khi có `DbUpdateException`, handler rollback và tra lại `resourceId` để phân biệt trả về bản đã tạo hay `409`; cuối cùng `CommitAsync` và trả `201 Created`.

![Sequence UC09-07 — Tạo phiên bản snapshot của sơ đồ](../../diagrams/sequence/by-usecase/seq-UC09-07.png)

*File nguồn: [seq-UC09-07.drawio](../../diagrams/sequence/by-usecase/seq-UC09-07.drawio).*

### 4. Dữ liệu sử dụng

Use case chỉ ghi vào một bảng là `map_versions`, nơi lưu snapshot bất biến của sơ đồ. Khóa chính là `Id` (`uuid`) và cũng chính là `resourceId` do client cấp, nên khóa này đồng thời là khóa idempotency. `CatalogVenueId` (`uuid`, `NOT NULL`) xác định venue sở hữu snapshot; `VersionNumber` (`integer`, `NOT NULL`) là số phiên bản liên tục trong phạm vi venue; `SchemaVersion` (`integer`, `NOT NULL`) khởi tạo bằng `1`; `SnapshotJson` (`jsonb`, `NOT NULL`) là ảnh chụp toàn bộ sơ đồ; `CreatedAt` (`timestamptz`, `NOT NULL`) là thời điểm tạo; `SourceEventId` (`uuid`, `NULL`) ghi nguồn sự kiện khi có. Ràng buộc đáng chú ý là UNIQUE `(CatalogVenueId, VersionNumber)` qua index `IX_map_versions_CatalogVenueId_VersionNumber`, bảo đảm không hai snapshot cùng venue có cùng số phiên bản; ngoài ra còn index `IX_map_versions_SourceEventId`. Các bảng chỉ đọc gồm `map_sections`, `map_rows`, `map_seat_definitions`, `map_venue_images`, `map_venue_revisions` (đọc version live) và `venues` (kiểm tra phạm vi qua `EnsureVenueScopeAsync`); use case không ghi vào các bảng này. Về tham chiếu, `map_versions.CatalogVenueId` là tham chiếu mềm tới `venues.Id`, `map_versions.SourceEventId` là tham chiếu mềm tới `events.Id`, và `shows.MapVersionId` là tham chiếu mềm tới `map_versions.Id`. Về bất biến, database bảo đảm `Id` là khóa chính và cặp `(CatalogVenueId, VersionNumber)` là duy nhất, còn tính bất biến của snapshot, việc `SchemaVersion` khởi tạo bằng `1` và giới hạn kích thước `MaxSnapshotBytes` do mã nguồn cưỡng chế chứ không phải ràng buộc cột.

### 5. API và phân quyền

Use case có một endpoint duy nhất: `POST /api/map/venues/{venueId}/versions`, do `VenueMapsController.CreateVersion` tiếp nhận rồi chuyển cho `VenueMapService.CreateMapVersionAsync`. Quyền truy cập được kiểm bằng `RequirePermission("catalog.events.update")`, kèm yêu cầu đăng nhập, ngữ cảnh tổ chức và phạm vi trên venue. Body là `CreateMapVersionRequest` gồm `ResourceId` (bắt buộc), `ExpectedVersion?`, `Snapshot?` (khi không có thì dùng sơ đồ live) và `SourceEventId?`; kích thước request bị giới hạn bởi `RequestSizeLimit` bằng `MapDefinitionLimits.MaxRequestBodyBytes`. Thành công trả `201 Created` với `ApiResponse<MapVersionView>` gồm `Id`, `CatalogVenueId`, `VersionNumber`, `SchemaVersion`, `CreatedAt`. Các lỗi có thể xảy ra: `401` khi chưa đăng nhập; `403` khi thiếu ngữ cảnh tổ chức hoặc không đủ quyền với venue; `422` khi `resourceId` rỗng (thông điệp "resourceId là bắt buộc để đảm bảo idempotency"), khi `expectedVersion` âm, hoặc khi snapshot vượt `MaxSnapshotBytes`; `404` khi venue hoặc sơ đồ không tồn tại; `409` `MapVersionConflict` khi `ExpectedVersion` lệch với version live, và `409` `Conflict` khi `resourceId` đã dùng cho venue khác hoặc khi tạo đồng thời thất bại. Về idempotency, `resourceId` do client cấp là khóa idempotency: nếu đã tồn tại và đúng venue thì handler commit, đánh dấu ảnh nền là public và trả về `MapVersionView` của bản ghi cũ thay vì tạo thêm; khi có `SourceEventId` thì việc kiểm tra version được bỏ qua để cho phép tạo snapshot cho event mới. Về đồng thời, transaction `Serializable` kết hợp UNIQUE `(CatalogVenueId, VersionNumber)` bảo đảm `VersionNumber` không bị trùng; `DbUpdateException` do đua `resourceId` được xử lý bằng cách rollback, tra lại `map_versions` theo `Id = resourceId` và `CatalogVenueId = venueId`, rồi trả về bản đã tạo nếu có, ngược lại trả `409`.

---

## Ghi chú chung

- Các câu SQL là **tương đương/minh hoạ**, không phải SQL ghi lại từ runtime; project dùng EF Core (một số chỗ dùng `ExecuteSqlInterpolatedAsync`).
- Ràng buộc FK thật: `map_rows.SectionId → map_sections(Id)`, `map_seat_definitions.RowId → map_rows(Id)`, `venues.OrganizationId → organizations(id)`.
- `map_sections.CatalogVenueId`, `map_venue_images.CatalogVenueId`, `map_venue_revisions.CatalogVenueId`, `map_versions.CatalogVenueId` là tham chiếu mềm (không có FK) — đã kiểm tra trong database thật.
- Giá trị cụ thể của các giới hạn `MapDefinitionLimits` chưa trích xuất — đã đánh dấu **Cần xác nhận**.