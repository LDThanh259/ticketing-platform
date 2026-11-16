# UC09-04 — Đọc sơ đồ đang chỉnh sửa

## Tóm tắt chức năng

Ban tổ chức đọc cấu hình sơ đồ live của venue để tiếp tục chỉnh sửa. API kiểm tra quyền `catalog.events.update`, organization context và quyền sở hữu venue trước khi đọc dữ liệu Map Definition. Sơ đồ gồm ảnh nền, khu vực, hàng, ghế và revision hiện tại; nếu chưa có ảnh lẫn khu vực thì API trả 404. Trên PostgreSQL, phần đọc Map Definition chạy trong transaction `SERIALIZABLE` và chỉ thực hiện `SELECT`.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC09-04 |
| Tên | Đọc sơ đồ đang chỉnh sửa |
| Mô tả | Đọc sơ đồ live chưa đóng băng thành snapshot của một venue thuộc organization của người gọi. |
| Actors | Ban tổ chức: owner hoặc thành viên có quyền `catalog.events.update`. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Người dùng yêu cầu tải sơ đồ live theo `venueId`. |
| Preconditions | Đã đăng nhập; gửi organization context hợp lệ; có quyền `catalog.events.update`; venue tồn tại và thuộc đúng actor/organization. |
| Postconditions | Trả `VenueMapDto`; không thay đổi dữ liệu. Venue chưa có ảnh và khu vực trả 404. |
| Basic flow | 1. Xác thực actor và quyền trong organization. 2. Đọc owner và organization của venue từ Catalog. 3. Đọc ảnh, section, row, seat và revision từ Map Definition. 4. Ghép thành DTO và trả 200. |
| Alternative flow | Nếu venue chưa có map, trả 404. Nếu chưa có revision row, DTO dùng revision `0`. Caller anonymous không đọc được live map theo venue ID. |
| Exception flow | 401 khi chưa xác thực; 403 khi thiếu organization context/quyền hoặc venue ngoài scope; 404 khi venue không tồn tại hoặc map chưa có ảnh và section. |
| Business rules | Chỉ đọc map của venue thuộc actor và organization hiện tại. Đây là live map có thể thay đổi; public viewer đọc snapshot theo show. Thứ tự ảnh chọn `CreatedAt DESC, Id DESC`; khu vực sắp tên không phân biệt hoa thường, hàng theo `DisplayOrder` rồi `RowLabel`, ghế theo số tự nhiên rồi chuỗi. |
| Non-functional requirements | Transaction đọc `SERIALIZABLE` trên database quan hệ; truy vấn không tracking; endpoint yêu cầu xác thực và permission. |

## Sequence diagram

![SEQ-UC09-04 — Đọc sơ đồ đang chỉnh sửa](../diagrams/sequence/by-usecase/seq-UC09-04.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC09-04.drawio)

## Bảng dữ liệu liên quan

Các cột trong Map Definition dùng kiểu PostgreSQL. `CatalogVenueId` là tham chiếu logic tới Catalog, không có FK xuyên module.

### `venues` (Catalog)

Đọc hai cột qua hai projection để kiểm tra scope; không tải entity đầy đủ. `Id uuid` là PK; `OrganizerId uuid NULL` có index; `OrganizationId uuid NOT NULL`. Không có ghi dữ liệu.

### `map_venue_images`

Một ảnh nền cho venue; API chỉ project `MapImageUrl` và `Rotation`, đồng thời dùng `CatalogVenueId`, `CreatedAt`, `Id` để lọc/sắp xếp.

| Cột | Kiểu | Mục đích và ràng buộc |
|---|---|---|
| `Id` | uuid | PK. |
| `CatalogVenueId` | uuid | NOT NULL, tham chiếu logic tới venue; UNIQUE index `IX_map_venue_images_CatalogVenueId`. |
| `MapImageUrl` | varchar(1000) | NOT NULL; URL media nội bộ. |
| `Rotation` | integer | NOT NULL; góc xoay ảnh. |
| `CreatedAt` | timestamptz | NOT NULL; dùng chọn ảnh mới nhất. |

### `map_sections`

API đọc ID trước, sau đó ORM tải entity đầy đủ gồm các cột sau. `CatalogVenueId` có index; không có FK sang Catalog.

| Cột | Kiểu | Mục đích và ràng buộc |
|---|---|---|
| `Id` | uuid | PK. |
| `CatalogVenueId` | uuid | NOT NULL; venue sở hữu khu vực theo tham chiếu logic. |
| `Name` | varchar(200) | NOT NULL; tên khu vực. |
| `Type` | varchar(32) | NOT NULL; enum `Ga` hoặc `Seated`. |
| `PolygonPointsJson` | jsonb | NULL; tọa độ polygon hiển thị. |
| `Color` | varchar(32) | NULL. |
| `GaCapacity` | integer | NULL; CHECK `chk_section_type_capacity`: GA phải có capacity, Seated phải NULL. |

### `map_rows` và `map_seat_definitions`

ORM tải toàn bộ entity liên quan qua navigation `Section.Rows.Seats`.

| Bảng / cột | Kiểu | Mục đích và ràng buộc |
|---|---|---|
| `map_rows.Id` | uuid | PK. |
| `map_rows.SectionId` | uuid | NOT NULL, FK tới `map_sections.Id`, ON DELETE CASCADE. |
| `map_rows.RowLabel` | varchar(50) | NOT NULL; UNIQUE cùng `SectionId`. |
| `map_rows.DisplayOrder` | integer | NOT NULL. |
| `map_seat_definitions.Id` | uuid | PK. |
| `map_seat_definitions.RowId` | uuid | NOT NULL, FK tới `map_rows.Id`, ON DELETE CASCADE. |
| `map_seat_definitions.SeatNumber` | varchar(50) | NOT NULL; UNIQUE cùng `RowId`. |
| `map_seat_definitions.PositionX`, `PositionY` | numeric(18,4) | NULL; tọa độ ghế. |
| `map_seat_definitions.IsActive` | boolean | NOT NULL; có partial index khi `IsActive = true`. |

Quan hệ: `map_sections 1—N map_rows 1—N map_seat_definitions`. API không ghi các bảng này.

### `map_venue_revisions`

Đọc `Version bigint NOT NULL` theo `CatalogVenueId uuid` (PK); `UpdatedAt timestamptz NOT NULL` không được project trong use case này. Không có FK tới Catalog. Không có ghi dữ liệu.

## Mapping hành động người dùng và database

### 1. Đọc live map — `GET /api/map/venues/{venueId:guid}`

- **Handler:** `VenueMapsController.GetVenueMap` → `VenueMapService.GetVenueMapAsync`.
- **Access:** authenticated; permission `catalog.events.update`; organization context bắt buộc.
- **Request:** route `venueId` dạng GUID; không có body.
- **Response:** 200 `ApiResponse<VenueMapDto>` gồm `venueId`, `mapImageUrl`, `mapImageRotation`, `updatedAt` (null), `version`, `sections` và rows/seats lồng nhau.
- **Errors:** 401 chưa đăng nhập; 403 thiếu context/quyền hoặc sai scope; 404 venue không tồn tại hoặc chưa có ảnh và section.
- **Database behavior theo thứ tự:**
  1. Catalog đọc `venues.OrganizerId`, rồi `venues.OrganizationId`, theo `Id`; so sánh với actor và organization. Đây là hai projection đọc-only, không cùng transaction với Map Definition.
  2. Map Definition mở transaction `SERIALIZABLE`; đọc ảnh mới nhất từ `map_venue_images`, ID section từ `map_sections`, full entities section/row/seat, rồi revision. Nếu map rỗng, commit transaction đọc và trả null để controller tạo 404. Nếu có exception, transaction rollback; không có DML để rollback.
  3. Tạo DTO: ảnh mặc định rotation `0`; revision mặc định `0`; `SeatCount` đếm ghế active.

SQL dưới đây là tương đương minh họa cho các truy vấn EF/LINQ:

```sql
SELECT "OrganizerId" FROM venues WHERE "Id" = :venue_id;
SELECT "OrganizationId" FROM venues WHERE "Id" = :venue_id;

SELECT "MapImageUrl", "Rotation"
FROM map_venue_images
WHERE "CatalogVenueId" = :venue_id
ORDER BY "CreatedAt" DESC, "Id" DESC
LIMIT 1;

SELECT "Id" FROM map_sections WHERE "CatalogVenueId" = :venue_id;
SELECT s.*, r.*, seat.*
FROM map_sections AS s
LEFT JOIN map_rows AS r ON r."SectionId" = s."Id"
LEFT JOIN map_seat_definitions AS seat ON seat."RowId" = r."Id"
WHERE s."Id" = ANY(:section_ids);

SELECT "Version" FROM map_venue_revisions WHERE "CatalogVenueId" = :venue_id;
```
