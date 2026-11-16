# UC09-05 — Xem snapshot phiên bản sơ đồ

## Tóm tắt chức năng

API trả về snapshot bất biến theo `versionId`, sau khi kiểm tra snapshot hợp lệ và quyền xem. Ban tổ chức đã đăng nhập cần permission `catalog.events.update` cùng organization context và scope venue; người chưa đăng nhập chỉ đọc được version đang gắn với show public. Snapshot JSON được kiểm tra schema version, kích thước, venue, section, row và seat trước khi trả về. Đây là luồng chỉ đọc, không thực hiện DML.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC09-05 |
| Tên | Xem snapshot phiên bản sơ đồ |
| Mô tả | Đọc một snapshot map đã lưu, cho organizer trong scope venue hoặc viewer của show public được gắn snapshot. |
| Actors | Ban tổ chức có quyền `catalog.events.update`; khách chưa đăng nhập xem show public. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Client yêu cầu map theo `versionId`. |
| Preconditions | Organizer: đăng nhập, organization context và permission hợp lệ. Anonymous: version được gán cho show của event offline Published/Completed, show chưa Cancelled. |
| Postconditions | Trả DTO đã deserialize và validate; dữ liệu không đổi. Không tìm thấy hoặc snapshot sai schema/shape trả 404. |
| Basic flow | 1. Chọn nhánh authenticated hoặc anonymous. 2. Đọc projection snapshot từ Map Definition. 3. Với authenticated, kiểm tra owner/organization của venue; với anonymous, kiểm tra version đang được show public tham chiếu. 4. Validate snapshot và trả 200. |
| Alternative flow | Anonymous chỉ được xem snapshot gắn với show public; live map không được mở qua endpoint này. |
| Exception flow | 403 nếu user đã đăng nhập nhưng thiếu organization context/quyền hoặc sai scope; 404 version không tồn tại, không public, hoặc snapshot không hợp lệ. |
| Business rules | Chỉ schema version `1` được đọc; `SnapshotJson` không vượt giới hạn cấu hình; `VenueId` trong JSON phải khớp `CatalogVenueId`; dữ liệu con phải duy nhất và đúng shape. `map_versions` bất biến sau khi tạo. |
| Non-functional requirements | Đọc không tracking; snapshot cũ không phụ thuộc trạng thái live map; không thực hiện ghi database. |

## Sequence diagram

![SEQ-UC09-05 — Xem snapshot phiên bản sơ đồ](../diagrams/sequence/by-usecase/seq-UC09-05.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC09-05.drawio)

## Bảng dữ liệu liên quan

### `map_versions`

Reader chỉ project `CatalogVenueId`, `SnapshotJson`, `SchemaVersion` theo `Id`. Entity có các cột:

| Cột | Kiểu | Mục đích và ràng buộc |
|---|---|---|
| `Id` | uuid | PK, version ID. |
| `CatalogVenueId` | uuid | NOT NULL; tham chiếu logic tới Catalog venue, không có FK xuyên module. |
| `VersionNumber` | integer | NOT NULL; UNIQUE cùng `CatalogVenueId`. |
| `SchemaVersion` | integer | NOT NULL; reader hiện hỗ trợ `1`. |
| `SnapshotJson` | jsonb | NOT NULL; payload snapshot. |
| `CreatedAt` | timestamptz | NOT NULL. |

DB trigger `map_versions_immutable` chặn UPDATE/DELETE; application cũng chặn sửa/xóa entity. Không có write trong UC này.

### `venues` (Catalog, nhánh authenticated)

Chỉ đọc `OrganizerId` và `OrganizationId` theo `Id`. `Id uuid` là PK; `OrganizerId uuid NULL` có index; `OrganizationId uuid NOT NULL`. Không tải toàn entity, không ghi.

### `events` và `shows` (Catalog, nhánh anonymous)

Đọc dạng `Any` để xác nhận version được gắn vào show chưa hủy của event offline công khai.

| Bảng / cột | Kiểu | Mục đích và ràng buộc |
|---|---|---|
| `events.Id` | uuid | PK; join logic với `shows.EventId`. |
| `events.VenueId` | uuid NULL | Venue của event; cột lọc, tham chiếu Catalog. |
| `events.Mode` | varchar(32) | Chỉ nhận `Offline` trong điều kiện public snapshot. |
| `events.Status` | varchar(32) | Chỉ `Published` hoặc `Completed`. |
| `shows.Id` | uuid | PK. |
| `shows.EventId` | uuid | NOT NULL, FK tới `events.Id`, ON DELETE CASCADE. |
| `shows.MapVersionId` | uuid NULL | Tham chiếu logic tới map version; có index. |
| `shows.Status` | varchar(32) | Điều kiện phải khác `Cancelled`. |

Quan hệ: `events 1—N shows`; `shows.MapVersionId` không có FK tới `map_versions` do khác module/database boundary.

## Mapping hành động người dùng và database

### 1. Đọc snapshot — `GET /api/map/versions/{versionId:guid}`

- **Handler:** `VenueMapsController.GetMapVersion` → `VenueMapService.GetMapVersionAsync` hoặc `GetPublicMapVersionAsync` → `DbMapVersionReader.GetMapAsync`.
- **Access:** `[AllowAnonymous]`; authenticated caller cần permission `catalog.events.update` và organization context. Anonymous chỉ được xem version gắn với show public.
- **Request:** route `versionId` GUID; không body.
- **Response:** 200 `ApiResponse<VenueMapDto>` chứa ảnh, revision tại lúc snapshot, khu vực, hàng, ghế.
- **Errors:** 403 khi user đăng nhập thiếu context/quyền hoặc ngoài venue scope; 404 version không tồn tại, chưa public cho anonymous, hoặc snapshot không hợp lệ.
- **Database behavior theo thứ tự:**
  1. Reader SELECT projection từ `map_versions` theo `Id`.
  2. Anonymous: Catalog kiểm tra `events` và `shows` theo event offline Published/Completed, version được gán, show chưa Cancelled; sau đó reader validate snapshot. Authenticated: reader lấy `VenueId` từ snapshot đã validate rồi kiểm tra `venues.OrganizerId` và `OrganizationId`.
  3. Deserialize/validate trong memory. Không ghi bảng nào; không có DML hoặc DML rollback.

SQL dưới đây là tương đương minh họa cho EF/LINQ:

```sql
SELECT "CatalogVenueId", "SnapshotJson", "SchemaVersion"
FROM map_versions
WHERE "Id" = :version_id
LIMIT 1;

-- Chỉ nhánh anonymous: xác nhận tồn tại assignment công khai.
SELECT EXISTS (
    SELECT 1
    FROM events AS e
    JOIN shows AS s ON s."EventId" = e."Id"
    WHERE e."Status" IN ('Published', 'Completed')
      AND e."Mode" = 'Offline'
      AND e."VenueId" IS NOT NULL
      AND s."MapVersionId" = :version_id
      AND s."Status" <> 'Cancelled'
);

-- Chỉ nhánh authenticated:
SELECT "OrganizerId" FROM venues WHERE "Id" = :snapshot_venue_id;
SELECT "OrganizationId" FROM venues WHERE "Id" = :snapshot_venue_id;
```
