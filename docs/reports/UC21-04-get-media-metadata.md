# UC21-04 — Xem thông tin media thuộc quyền truy cập

## Tóm tắt chức năng

Người dùng đã đăng nhập đọc metadata asset và các variant. Media tải entity `media_assets` cùng toàn bộ `media_variants`, sau đó cho phép actor tạo asset trong đúng organization hoặc người có quyền `media.assets.read.global` trong organization được chọn. Endpoint không lọc asset theo trạng thái Deleted trước khi trả metadata. Đây là thao tác chỉ đọc, không thực hiện DML.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC21-04 |
| Tên | Xem thông tin media thuộc quyền truy cập |
| Mô tả | Trả metadata của một asset và variants sau khi kiểm tra owner scope. |
| Actors | Ban tổ chức: owner hoặc thành viên có quyền `media.assets.read.global` trong organization. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Client yêu cầu metadata theo ID media. |
| Preconditions | Đăng nhập; asset tồn tại; actor là người tạo asset trong organization hiện tại hoặc được Identity xác nhận quyền global scoped tới organization. |
| Postconditions | Trả metadata asset và danh sách variants; không đổi trạng thái. |
| Basic flow | 1. Đọc asset và variants theo ID. 2. Xác thực owner/global permission. 3. Chuyển sang response DTO và trả 200. |
| Alternative flow | Asset status Deleted vẫn được trả về nếu người gọi có quyền; endpoint không lọc status. |
| Exception flow | 401 chưa đăng nhập; 403 ngoài owner/org scope; 404 asset không tồn tại. |
| Business rules | `media.assets.read.global` được đánh giá với `X-Organization-Id`; nếu không được quyền, chỉ người tạo trong đúng organization đọc được. `StorageKey` và `PublicMapVersionId` không được đưa vào DTO. |
| Non-functional requirements | EF tải asset và variants; API chỉ trả metadata cần thiết, không đọc object bytes. |

## Sequence diagram

![SEQ-UC21-04 — Xem thông tin media thuộc quyền truy cập](../diagrams/sequence/by-usecase/seq-UC21-04.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC21-04.drawio)

## Bảng dữ liệu liên quan

### `media_assets`

Repository tải toàn bộ entity; API project một phần cột sang DTO.

| Cột | Kiểu / ràng buộc | Mục đích |
|---|---|---|
| `Id` | uuid, PK | Route ID. |
| `OwnerModule` | varchar(64), NOT NULL | Response/scope. |
| `OwnerEntityId` | uuid NULL | Response; owner logic. |
| `FileName` | varchar(512), NOT NULL | Response. |
| `ContentType` | varchar(128), NOT NULL | Response. |
| `SizeBytes` | bigint, NOT NULL | Response. |
| `Checksum` | varchar(64) NULL | Tải bởi entity, không trả DTO. |
| `FailureReason` | varchar(1000) NULL | Response. |
| `Kind` | varchar(32), NOT NULL | Response enum. |
| `StorageProvider` | varchar(32), NOT NULL | Response. |
| `StorageKey` | varchar(1024), NOT NULL | Tải bởi entity, không trả DTO. |
| `Status` | varchar(32), NOT NULL | Response enum. |
| `Visibility` | varchar(16) NULL | Tải bởi entity, không trả DTO. |
| `PublicMapVersionId` | uuid NULL | Tham chiếu logic; không trả DTO. |
| `CreatedBy` | uuid NULL | Dùng owner check. |
| `CreatedOrganizationId` | uuid NULL | Dùng scope check. |
| `CreatedAt` | timestamptz, NOT NULL | Response. |
| `DeletedAt` | timestamptz NULL | Tải bởi entity, không trả DTO. |

Index `(OwnerModule, OwnerEntityId)` và `Status`.

### `media_variants`

ORM tải toàn bộ related entity. `Id uuid` PK; `MediaAssetId uuid NOT NULL` FK tới `media_assets.Id` ON DELETE CASCADE, index; `VariantType varchar(48) NOT NULL`; `StorageKey varchar(1024) NOT NULL`; `Width`, `Height integer NULL`; `SizeBytes bigint NOT NULL`. DTO chỉ trả variant type, dimensions và size.

## Mapping hành động người dùng và database

### 1. Đọc metadata — `GET /api/media/{id:guid}`

- **Handler:** `MediaController.Get` → `MediaService.GetAssetAsync` → `MediaRepository.GetByIdAsync`.
- **Access:** service yêu cầu authenticated actor; owner trong org hoặc quyền `media.assets.read.global` với org header.
- **Request:** route `id` GUID; không body.
- **Response:** 200 `ApiResponse<MediaAssetResponse>`; 404 khi repository không có row.
- **Errors:** 401 chưa đăng nhập; 403 asset ngoài scope; 404 asset không tồn tại.
- **Database behavior theo thứ tự:** SELECT asset theo PK, Include variants theo `MediaAssetId`; không filter `Status`, không ghi bảng. Không có DML để rollback.

SQL tương đương minh họa:

```sql
SELECT a.*, v.*
FROM media_assets AS a
LEFT JOIN media_variants AS v ON v."MediaAssetId" = a."Id"
WHERE a."Id" = :media_id;
```
