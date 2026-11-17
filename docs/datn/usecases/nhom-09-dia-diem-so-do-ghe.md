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

![Sequence UC09-01 — Tạo địa điểm tổ chức](../../diagrams/sequence/by-usecase/seq-UC09-01.png)

*File nguồn: [seq-UC09-01.drawio](../../diagrams/sequence/by-usecase/seq-UC09-01.drawio).*

### 4. Bảng dữ liệu liên quan

**`venues`** — lưu địa điểm tổ chức.

| Cột | Kiểu | Ràng buộc / mặc định |
|---|---|---|
| `Id` | `uuid` | PK |
| `Name` | `varchar(300)` | NOT NULL |
| `Province` | `varchar(100)` | NULL |
| `District` | `varchar(100)` | NULL |
| `Ward` | `varchar(100)` | NULL |
| `AddressDetail` | `varchar(500)` | NULL |
| `CreatedAt` / `UpdatedAt` | `timestamptz` | NOT NULL |
| `OrganizerId` | `uuid` | NULL — người tạo |
| `OrganizationId` | `uuid` | NOT NULL, FK → `organizations(id)` ON DELETE RESTRICT, index `IX_venues_OrganizationId` |

Index liên quan: `IX_venues_OrganizationId`, `IX_venues_OrganizerId`, `PK_venues`.

Quan hệ: `venues.OrganizationId → organizations(id)` (FK thật). `map_sections.CatalogVenueId`, `map_venue_images.CatalogVenueId`, `map_versions.CatalogVenueId` tham chiếu mềm tới `venues.Id` (không có FK trong database).

Bản ghi minh hoạ (tổng hợp, không phải dữ liệu thật):

| Id | Name | Province | OrganizationId |
|---|---|---|---|
| `22222222-2222-2222-2222-222222222222` | Nhà hát Demo | Hà Nội | `aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa` |

### 5. Mapping hành động người dùng và database

#### 5.1. POST /api/catalog/venues

- **Method/đường dẫn:** `POST /api/catalog/venues`
- **Handler:** `VenuesController.CreateVenue` → `CreateVenueCommandHandler.HandleAsync`
- **Quyền truy cập:** `RequirePermission("catalog.events.create")`; yêu cầu đăng nhập và có ngữ cảnh tổ chức.
- **Request:** `CreateVenueRequest` gồm `Name`, `Province`, `District`, `Ward`, `AddressDetail`, `ClientId`.
- **Response:** `200 OK` với `ApiResponse<VenueDto>`, thông điệp `Venue created.`
- **Lỗi:** 401, 403 `Forbidden`, 400 `ValidationError`, 409 `Forbidden` (khi `ClientId` đã bị chiếm).

Các bước theo thứ tự:

1. **Đọc ngữ cảnh.** Lấy `userId` từ `ICurrentUserContext`, `organizationId` từ `OrganizationContext.TryRead(HttpContext)`; thiếu lần lượt trả 401 và 403.
2. **Kiểm tra tham số.** `OrganizationId == Guid.Empty` → 403. `Name` rỗng (null hoặc whitespace) → `ValidationError`.
3. **Kiểm tra idempotency (chỉ đọc).**

```sql
-- Tương đương: bước 3
SELECT "Id", "OrganizerId", "OrganizationId"
FROM venues
WHERE "Id" = @clientId;
```

Nếu tồn tại và `OrganizerId`/`OrganizationId` khác actor hiện tại → 409. Nếu tồn tại và trùng chủ sở hữu → trả về ngay, kết thúc use case.

4. **Ghi `venues`.**

```sql
-- Tương đương: bước 4
INSERT INTO venues ("Id", "Name", "Province", "District", "Ward", "AddressDetail",
                    "CreatedAt", "UpdatedAt", "OrganizerId", "OrganizationId")
VALUES (@id, @name, @province, @district, @ward, @addressDetail,
        @now, @now, @organizerId, @organizationId);
```

5. **Rollback.** Nếu insert thất bại, không có bản ghi nào được tạo. Handler không mở transaction tường minh; transaction do `AddVenueAsync`/`SaveChangesAsync` của EF Core quản lý — **Cần xác nhận** chi tiết nếu cần kết luận về tính nguyên tử khi có nhiều lệnh ghi.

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

![Sequence UC09-06 — Thiết kế và lưu sơ đồ ghế](../../diagrams/sequence/by-usecase/seq-UC09-06.png)

*File nguồn: [seq-UC09-06.drawio](../../diagrams/sequence/by-usecase/seq-UC09-06.drawio).*

### 4. Bảng dữ liệu liên quan

**`map_sections`** — khu vực (section) của sơ đồ.

| Cột | Kiểu | Ràng buộc |
|---|---|---|
| `Id` | `uuid` | PK |
| `CatalogVenueId` | `uuid` | NOT NULL, index `IX_map_sections_CatalogVenueId` |
| `Name` | `varchar(200)` | NOT NULL |
| `Type` | `varchar(32)` | NOT NULL — `Seated` hoặc `Ga` |
| `PolygonPointsJson` | `jsonb` | NULL |
| `Color` | `varchar(32)` | NULL |
| `GaCapacity` | `integer` | NULL, CHECK `chk_section_type_capacity` |

**`map_rows`** — hàng ghế trong section.

| Cột | Kiểu | Ràng buộc |
|---|---|---|
| `Id` | `uuid` | PK |
| `SectionId` | `uuid` | NOT NULL, FK → `map_sections(Id)` ON DELETE CASCADE |
| `RowLabel` | `varchar(50)` | NOT NULL |
| `DisplayOrder` | `integer` | NOT NULL |

UNIQUE `(SectionId, RowLabel)` — index `IX_map_rows_SectionId_RowLabel`.

**`map_seat_definitions`** — ghế trong hàng.

| Cột | Kiểu | Ràng buộc |
|---|---|---|
| `Id` | `uuid` | PK |
| `RowId` | `uuid` | NOT NULL, FK → `map_rows(Id)` ON DELETE CASCADE |
| `SeatNumber` | `varchar(50)` | NOT NULL |
| `PositionX` | `numeric(18,4)` | NULL |
| `PositionY` | `numeric(18,4)` | NULL |
| `IsActive` | `boolean` | NOT NULL |

UNIQUE `(RowId, SeatNumber)`; index partial `IX_map_seat_definitions_IsActive` trên `IsActive = true`.

**`map_venue_images`** — ảnh nền của sơ đồ.

| Cột | Kiểu | Ràng buộc |
|---|---|---|
| `Id` | `uuid` | PK |
| `CatalogVenueId` | `uuid` | NOT NULL, UNIQUE index `IX_map_venue_images_CatalogVenueId` (mỗi venue tối đa một ảnh nền) |
| `MapImageUrl` | `varchar(1000)` | NOT NULL |
| `CreatedAt` | `timestamptz` | NOT NULL |
| `Rotation` | `integer` | NOT NULL, DEFAULT `0` |

**`map_venue_revisions`** — version live của sơ đồ, dùng cho kiểm soát xung đột.

| Cột | Kiểu | Ràng buộc |
|---|---|---|
| `CatalogVenueId` | `uuid` | PK |
| `Version` | `bigint` | NOT NULL |
| `UpdatedAt` | `timestamptz` | NOT NULL |

**Bảng đọc thêm:** `ticket_types` (kiểm tra tham chiếu section qua `HasTicketTypeReferenceAsync`, `GetMaxTicketTypeCapacityAsync`), `events` (kiểm tra event public qua `HasLegacyPublicEventAsync`), `media_assets` (qua `IMediaReader`).

Quan hệ: `map_rows.SectionId → map_sections.Id`, `map_seat_definitions.RowId → map_rows.Id` (FK thật, cascade). `map_sections.CatalogVenueId` là tham chiếu mềm tới `venues.Id`.

### 5. Mapping hành động người dùng và database

#### 5.1. PUT /api/map/venues/{venueId}

- **Method/đường dẫn:** `PUT /api/map/venues/{venueId}`
- **Handler:** `VenueMapsController.SaveVenueMap` → `VenueMapService.SaveVenueMapAsync` → `SaveVenueMapLockedAsync`
- **Quyền truy cập:** `RequirePermission("catalog.events.update")`; yêu cầu đăng nhập, ngữ cảnh tổ chức, và phạm vi ghi trên venue.
- **Request:** header `If-Match` (bắt buộc) + body `SaveVenueMapRequest` gồm `Sections[]` (mỗi section có `Id?`, `Name`, `Type`, `Points`, `Color`, `GaCapacity`, `Rows[]` với `RowLabel`, `SeatCount`, `Seats[]`), `MapImageUrl?`, `MapImageRotation?`, `RemoveMapImage`, `ExpectedVersion?`.
- **Response:** `200 OK` với `ApiResponse<SaveVenueMapResult>` (danh sách section đã lưu), thông điệp `Đã lưu sơ đồ chỗ ngồi.`
- **Lỗi:** 428 (thiếu `If-Match`), 400 (`If-Match` sai định dạng hoặc lệch body), 401, 403, 404, 422 (`VenueMapValidationException`), 409 (`MapVersionConflict`, `MapImmutable`, `Conflict`).

Các bước theo thứ tự:

1. **Kiểm tra `If-Match` (chưa chạm database).**
   - Không có header → 428.
   - `ifMatch.Count != 1` hoặc giá trị rỗng → 400.
   - Bằng `*` hoặc bắt đầu bằng `W/` → 400.
   - Bỏ dấu `"` bao quanh; còn dấu `"` bên trong → 400.
   - `long.TryParse` thất bại hoặc giá trị âm → 400.
   - `request.ExpectedVersion` có giá trị và khác `If-Match` → 400.
2. **Lấy write-lock theo venue.** `scope.ExecuteWithVenueWriteLockAsync(venueId, ...)`, khoá ở tầng ứng dụng để hai lần lưu không chạy song song.
3. **Kiểm tra phạm vi.** `EnsureVenueScopeAsync` (venue thuộc tổ chức actor); nếu còn event public chưa gắn map version → 409 `MapImmutable`.
4. **Validate payload.** Số section ≤ `MaxTotalSections`; tổng hàng ≤ `MaxTotalRows`; tổng ghế ≤ `MaxTotalSeats`; hàng mỗi section ≤ `MaxRowsPerSection`; ghế mỗi hàng ≤ `MaxSeatsPerRow`; số đỉnh polygon ≤ `MaxPolygonVertices`. Vi phạm → 422.
5. **Mở transaction `Serializable`.**
6. **Tạo hàng revision nếu chưa có.**

```sql
-- Tương đương: bước 6
INSERT INTO map_venue_revisions ("CatalogVenueId", "Version", "UpdatedAt")
VALUES (@venueId, 0, @now)
ON CONFLICT ("CatalogVenueId") DO NOTHING;
```

7. **Đọc version hiện tại và so khớp.**

```sql
-- Tương đương: bước 7
SELECT "CatalogVenueId", "Version", "UpdatedAt"
FROM map_venue_revisions
WHERE "CatalogVenueId" = @venueId;
```

Nếu `ExpectedVersion` khác `Version` → 409 `MapVersionConflict`.

8. **Xử lý ảnh nền.** Kiểm tra URL là media nội bộ (`TryParseMapImageUrl`) và `ExistsImageAsync(mediaId, "MapDefinition", actorId, organizationId, venueId)`; sau đó `AttachOwnerAsync`. Nếu `RemoveMapImage` → xoá `map_venue_images` của venue. Nếu có URL mới và chưa có bản ghi → insert; nếu URL hoặc góc xoay đổi → cập nhật `MapImageUrl`, `Rotation`, `CreatedAt`.

```sql
-- Tương đương: bước 8 (trường hợp cập nhật)
UPDATE map_venue_images
SET "MapImageUrl" = @url, "Rotation" = @rotation, "CreatedAt" = @now
WHERE "CatalogVenueId" = @venueId;
```

9. **Đọc section hiện có kèm hàng và ghế.**

```sql
-- Tương đương: bước 9
SELECT s.*, r.*, d.*
FROM map_sections s
LEFT JOIN map_rows r ON r."SectionId" = s."Id"
LEFT JOIN map_seat_definitions d ON d."RowId" = r."Id"
WHERE s."CatalogVenueId" = @venueId;
```

10. **Xác định section giữ lại.** Section có `Id` trong payload chỉ so khớp theo `Id` (không thuộc venue → 422). Section không có `Id` so khớp theo `Name` (không phân biệt hoa thường).
11. **Xoá section không còn dùng.** Với mỗi section cũ không nằm trong danh sách giữ: nếu `HasTicketTypeReferenceAsync(sectionId)` → 409; ngược lại cascade xoá `map_rows` và `map_seat_definitions`.

```sql
-- Tương đương: bước 11 (khi không còn tham chiếu)
DELETE FROM map_sections WHERE "Id" = @staleSectionId;
```

12. **Upsert section.** Kiểm tra `GaCapacity` hiện tại không nhỏ hơn capacity lớn nhất của `ticket_types` đang tham chiếu (nếu có) → 409 khi vi phạm. Section mới: insert với `Id` mới. Section cũ: cập nhật `Name`, `Type`, `PolygonPointsJson`, `Color`, `GaCapacity`.

```sql
-- Tương đương: bước 12 (section cũ)
UPDATE map_sections
SET "Name" = @name, "Type" = @type, "PolygonPointsJson" = @points,
    "Color" = @color, "GaCapacity" = @gaCapacity
WHERE "Id" = @sectionId;
```

13. **Ghi hàng và ghế.** `ApplyRows` xoá hàng/ghế không còn dùng và upsert phần còn lại; `SeatCount` được clamp về `[0, MaxSeatsPerRow]`; thứ tự hàng theo `DisplayOrder`; ghế theo `SeatNumber` (UNIQUE theo từng hàng).

```sql
-- Tương đương: bước 13
INSERT INTO map_rows ("Id", "SectionId", "RowLabel", "DisplayOrder")
VALUES (@rowId, @sectionId, @rowLabel, @displayOrder);

INSERT INTO map_seat_definitions ("Id", "RowId", "SeatNumber", "PositionX", "PositionY", "IsActive")
VALUES (@seatId, @rowId, @seatNumber, @x, @y, true);
```

14. **Tăng version.**

```sql
-- Tương đương: bước 14
UPDATE map_venue_revisions
SET "Version" = @currentVersion + 1, "UpdatedAt" = @now
WHERE "CatalogVenueId" = @venueId;
```

15. **Lưu và commit.** `SaveChangesAsync` → `CommitAsync`. `DbUpdateConcurrencyException` → rollback + 409 `MapVersionConflict`; vi phạm UNIQUE của `map_venue_revisions` → rollback + 409. Mọi ngoại lệ khác → rollback.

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

![Sequence UC09-07 — Tạo phiên bản snapshot của sơ đồ](../../diagrams/sequence/by-usecase/seq-UC09-07.png)

*File nguồn: [seq-UC09-07.drawio](../../diagrams/sequence/by-usecase/seq-UC09-07.drawio).*

### 4. Bảng dữ liệu liên quan

**`map_versions`** — lưu snapshot bất biến.

| Cột | Kiểu | Ràng buộc |
|---|---|---|
| `Id` | `uuid` | PK, cũng là `resourceId` của client |
| `CatalogVenueId` | `uuid` | NOT NULL |
| `VersionNumber` | `integer` | NOT NULL |
| `SchemaVersion` | `integer` | NOT NULL — khởi tạo `1` |
| `SnapshotJson` | `jsonb` | NOT NULL — ảnh chụp toàn bộ sơ đồ |
| `CreatedAt` | `timestamptz` | NOT NULL |
| `SourceEventId` | `uuid` | NULL |

UNIQUE `(CatalogVenueId, VersionNumber)` — index `IX_map_versions_CatalogVenueId_VersionNumber`; index `IX_map_versions_SourceEventId`.

**Bảng chỉ đọc:** `map_sections`, `map_rows`, `map_seat_definitions`, `map_venue_images`, `map_venue_revisions` (đọc version live), `venues` (kiểm tra phạm vi qua `EnsureVenueScopeAsync`).

Quan hệ: `map_versions.CatalogVenueId` tham chiếu mềm tới `venues.Id`; `map_versions.SourceEventId` tham chiếu mềm tới `events.Id`; `shows.MapVersionId` tham chiếu mềm tới `map_versions.Id`.

Bản ghi minh hoạ (tổng hợp):

| Id | CatalogVenueId | VersionNumber | SchemaVersion | SourceEventId |
|---|---|---|---|---|
| `33333333-3333-3333-3333-333333333333` | `22222222-2222-2222-2222-222222222222` | 1 | 1 | NULL |

### 5. Mapping hành động người dùng và database

#### 5.1. POST /api/map/venues/{venueId}/versions

- **Method/đường dẫn:** `POST /api/map/venues/{venueId}/versions`
- **Handler:** `VenueMapsController.CreateVersion` → `VenueMapService.CreateMapVersionAsync`
- **Quyền truy cập:** `RequirePermission("catalog.events.update")`; yêu cầu đăng nhập, ngữ cảnh tổ chức, và phạm vi trên venue.
- **Request:** `CreateMapVersionRequest` gồm `ResourceId` (bắt buộc), `ExpectedVersion?`, `Snapshot?` (khi không có, dùng sơ đồ live), `SourceEventId?`.
- **Response:** `201 Created` với `ApiResponse<MapVersionView>` gồm `Id`, `CatalogVenueId`, `VersionNumber`, `SchemaVersion`, `CreatedAt`.
- **Lỗi:** 401, 403, 404, 409 (`MapVersionConflict`, `Conflict`), 422 (`VenueMapValidationException`).

Các bước theo thứ tự:

1. **Kiểm tra tham số (chưa chạm database).** `organizationId` rỗng → 403; `resourceId` rỗng → 422 ("resourceId là bắt buộc để đảm bảo idempotency"); `expectedVersion < 0` → 422.
2. **Kiểm tra phạm vi.** `EnsureVenueScopeAsync(venueId, actorId, organizationId)`. Thao tác này chỉ đọc, không chặn theo `MapImmutable`.
3. **Mở transaction `Serializable`.**
4. **Tra replay (chỉ đọc).**

```sql
-- Tương đương: bước 4
SELECT "Id", "CatalogVenueId", "VersionNumber", "SchemaVersion", "SnapshotJson", "CreatedAt"
FROM map_versions
WHERE "Id" = @resourceId;
```

Nếu tồn tại và `CatalogVenueId` khác `venueId` → 409. Nếu tồn tại và đúng venue → commit, đánh dấu ảnh public, trả về `MapVersionView` của bản ghi cũ.

5. **Đọc sơ đồ live.**

```sql
-- Tương đương: bước 5
SELECT s.*, r.*, d.*
FROM map_sections s
LEFT JOIN map_rows r ON r."SectionId" = s."Id"
LEFT JOIN map_seat_definitions d ON d."RowId" = r."Id"
WHERE s."CatalogVenueId" = @venueId;
```

6. **Chọn nguồn dữ liệu.**
   - Không có `Snapshot`: dùng sơ đồ live; nếu không có → 404; nếu `ExpectedVersion` lệch với version live → 409.
   - Có `Snapshot`: validate payload; nếu `SourceEventId` rỗng và `ExpectedVersion` lệch → 409; kiểm tra và gắn ảnh; dựng map từ snapshot với `sourceVersion` là version live hiện tại.
7. **Tính số phiên bản.**

```sql
-- Tương đương: bước 7
SELECT MAX("VersionNumber") FROM map_versions WHERE "CatalogVenueId" = @venueId;
```

8. **Tạo snapshot.**

```sql
-- Tương đương: bước 8
INSERT INTO map_versions ("Id", "CatalogVenueId", "VersionNumber", "SchemaVersion", "SnapshotJson", "CreatedAt", "SourceEventId")
VALUES (@resourceId, @venueId, @nextNumber, 1, @snapshotJson, @now, @sourceEventId);
```

9. **Xử lý đua.** Nếu `SaveChangesAsync` ném `DbUpdateException`: rollback, tra lại `map_versions` theo `Id = resourceId` và `CatalogVenueId = venueId`; nếu có → kiểm tra revision, đánh dấu ảnh public, trả về bản đó; nếu không → 409.
10. **Commit và hậu xử lý.** `CommitAsync`, sau đó `MarkMapImagePublicAsync` để ảnh nền của snapshot hiển thị được cho client.
11. **Rollback.** Mọi ngoại lệ chưa xử lý → rollback; không có bản ghi `map_versions` nào được tạo.

---

## Ghi chú chung

- Các câu SQL là **tương đương/minh hoạ**, không phải SQL ghi lại từ runtime; project dùng EF Core (một số chỗ dùng `ExecuteSqlInterpolatedAsync`).
- Ràng buộc FK thật: `map_rows.SectionId → map_sections(Id)`, `map_seat_definitions.RowId → map_rows(Id)`, `venues.OrganizationId → organizations(id)`.
- `map_sections.CatalogVenueId`, `map_venue_images.CatalogVenueId`, `map_venue_revisions.CatalogVenueId`, `map_versions.CatalogVenueId` là tham chiếu mềm (không có FK) — đã kiểm tra trong database thật.
- Giá trị cụ thể của các giới hạn `MapDefinitionLimits` chưa trích xuất — đã đánh dấu **Cần xác nhận**.