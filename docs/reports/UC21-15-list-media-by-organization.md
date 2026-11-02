# UC21-15 — Tra cứu danh sách media theo quyền / tổ chức

## Tóm tắt chức năng

Quản trị viên hoặc ban tổ chức đọc danh sách asset của organization đang chọn với phân trang và filter module/status tùy chọn. Endpoint yêu cầu đăng nhập, organization header và một trong hai quyền `media.assets.read.org` hoặc `media.assets.read.global`; cả hai nhánh đều chỉ đọc asset trong organization đó. Repository đếm tổng rồi tải page theo `CreatedAt DESC`, kèm variants, và map sang DTO không chứa storage key. Đây là luồng chỉ đọc.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC21-15 |
| Tên | Tra cứu danh sách media theo quyền / tổ chức |
| Mô tả | Liệt kê asset metadata của organization hiện tại, có paging và filter tùy chọn. |
| Actors | Quản trị viên / vận hành; ban tổ chức owner hoặc thành viên được cấp quyền org/global. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Người vận hành/organizer mở danh sách asset trong organization. |
| Preconditions | Đăng nhập; `X-Organization-Id`; permission `media.assets.read.org` hoặc `media.assets.read.global`; page >=1, size 1..100. |
| Postconditions | Trả `PagedResult<MediaAssetResponse>`; không đổi database. |
| Basic flow | 1. Validate actor, organization, permission và paging. 2. Đếm asset trong organization/filter. 3. Tải page theo CreatedAt giảm dần, Include variants. 4. Map response và trả paging metadata. |
| Alternative flow | Không có match trả Items rỗng và TotalCount 0. `module`/`status` rỗng hoặc whitespace không áp dụng filter. |
| Exception flow | 401 chưa đăng nhập; 403 thiếu org header/quyền; 400 paging ngoài giới hạn. |
| Business rules | Repository luôn filter `CreatedOrganizationId == organizationId`; quyền tên “global” không mở truy vấn mọi organization. `module` match OwnerModule; `status` so với enum name; không có filter sort tùy chọn. |
| Non-functional requirements | Page size tối đa 100 tại controller; sort ổn định theo CreatedAt descending; DTO không lộ `StorageKey`. Count và page là hai query riêng, không có transaction snapshot chung. |

## Sequence diagram

![SEQ-UC21-15 — Tra cứu danh sách media theo quyền / tổ chức](../diagrams/sequence/by-usecase/seq-UC21-15.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC21-15.drawio)

## Bảng dữ liệu liên quan

### `media_assets`

Query count, rồi ORM tải toàn bộ entity asset cho page. Các cột:

| Cột | Kiểu / constraint | Mục đích |
|---|---|---|
| `Id` | uuid PK | Response asset ID. |
| `OwnerModule` | varchar(64) NOT NULL | Filter `module`, response. |
| `OwnerEntityId` | uuid NULL | Response. |
| `FileName` | varchar(512) NOT NULL | Response. |
| `ContentType` | varchar(128) NOT NULL | Response. |
| `SizeBytes` | bigint NOT NULL | Response. |
| `Checksum` | varchar(64) NULL | Nạp entity, không trả DTO. |
| `FailureReason` | varchar(1000) NULL | Response. |
| `Kind` | varchar(32) NOT NULL | Response. |
| `StorageProvider` | varchar(32) NOT NULL | Response. |
| `StorageKey` | varchar(1024) NOT NULL | Nạp entity, không trả DTO. |
| `Status` | varchar(32) NOT NULL | Filter `status`, response. |
| `Visibility` | varchar(16) NULL | Nạp entity, không trả DTO. |
| `PublicMapVersionId` | uuid NULL | Nạp entity, không trả DTO; loose ref. |
| `CreatedBy` | uuid NULL | Nạp entity, không trả DTO. |
| `CreatedOrganizationId` | uuid NULL | Bắt buộc bằng organization filter. |
| `CreatedAt` | timestamptz NOT NULL | Sort và response. |
| `DeletedAt` | timestamptz NULL | Nạp entity. |

Indexes `(OwnerModule, OwnerEntityId)` và `Status`; không có index khai báo cho CreatedOrganizationId.

### `media_variants`

Included cho page items, không dùng filter: `Id uuid PK`; `MediaAssetId uuid NOT NULL` FK tới `media_assets.Id` cascade/index; `VariantType varchar(48) NOT NULL`; `StorageKey varchar(1024) NOT NULL`; `Width`, `Height integer NULL`; `SizeBytes bigint NOT NULL`. DTO trả type, dimensions và size, không trả key.

## Mapping hành động người dùng và database

### 1. Liệt kê assets — `GET /api/admin/media`

- **Handler:** `AdminMediaController.List` → `MediaRepository.GetAllAsync`.
- **Access:** `[Authorize]`; organization context; quyền `media.assets.read.org` hoặc `media.assets.read.global` evaluated theo organization.
- **Request:** query `page` default 1, `size` default 20, `module?`, `status?`.
- **Response:** 200 `ApiResponse<PagedResult<MediaAssetResponse>>`, gồm items, total count, page, page size, total pages và flags next/previous.
- **Errors:** 401 unauthenticated; 403 thiếu organization/quyền; 400 page <1, size <1 hoặc >100.
- **Database behavior theo thứ tự:** `LongCount` filter CreatedOrganizationId bắt buộc, optional exact OwnerModule và enum status string; sau đó query cùng filters `ORDER BY CreatedAt DESC`, `OFFSET (page-1)*size`, `LIMIT size`, `Include Variants`. Read-only; count và page chạy riêng.

SQL tương đương minh họa:

```sql
SELECT COUNT(*) FROM media_assets
WHERE "CreatedOrganizationId" = :organization_id
-- Append only when !string.IsNullOrWhiteSpace(module):
-- AND "OwnerModule" = :module
-- Append only when !string.IsNullOrWhiteSpace(status):
-- AND "Status" = :status
;
SELECT a.*, v.* FROM media_assets a
LEFT JOIN media_variants v ON v."MediaAssetId" = a."Id"
WHERE a."CreatedOrganizationId" = :organization_id
-- Append the same optional module/status predicates as in the count query.
-- AND a."OwnerModule" = :module
-- AND a."Status" = :status
ORDER BY a."CreatedAt" DESC
OFFSET :offset LIMIT :size;
```
