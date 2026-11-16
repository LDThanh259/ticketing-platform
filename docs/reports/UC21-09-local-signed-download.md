# UC21-09 — Tải bytes qua URL local có chữ ký

## Tóm tắt chức năng

Storage provider Local phát URL download nội bộ để owner đã đăng nhập tải object bằng key. Endpoint xác minh token đã ký cho key, purpose `download` và method GET, rồi kiểm tra asset Local, Ready, actor tạo asset và organization nếu asset có organization. Sau khi các điều kiện hợp lệ, bytes được stream từ Local storage. Database chỉ được đọc.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC21-09 |
| Tên | Tải bytes qua URL local có chữ ký |
| Mô tả | Stream object Local từ signed internal-download URL cho owner đã xác thực. |
| Actors | Ban tổ chức: owner của asset. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Client GET URL Local được cấp trong upload flow. |
| Preconditions | Authenticated user là CreatedBy; signed token khớp key/purpose/method; provider Local; asset Ready; org header khớp nếu asset có org. |
| Postconditions | Trả object bytes; database không đổi. |
| Basic flow | 1. Kiểm tra auth/token/provider/path. 2. Tìm asset theo storage key. 3. Kiểm tra trạng thái, owner và tenant. 4. Đọc object và trả `application/octet-stream`. |
| Alternative flow | Provider không phải Local hoặc object mất trả 404. Legacy asset không có organization vẫn có thể tải nếu CreatedBy khớp. |
| Exception flow | 401 thiếu auth/token; 400 path/token format lỗi; 403 token/owner/org sai; 404 asset/status/object không hợp lệ; 500 lỗi I/O. |
| Business rules | Chỉ status Ready được download; Deleted hoặc Pending không được phục vụ. Organization check chỉ chạy nếu `CreatedOrganizationId` có giá trị. |
| Non-functional requirements | `no-store`, `no-referrer`; path traversal bị chặn; stream bytes không qua Media DB hoặc response metadata API. |

## Sequence diagram

![SEQ-UC21-09 — Tải bytes qua URL local có chữ ký](../diagrams/sequence/by-usecase/seq-UC21-09.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC21-09.drawio)

## Bảng dữ liệu liên quan

### `media_assets`

Query theo StorageKey tải full mapped entity, không Include variants; chỉ đọc.

| Cột | Kiểu / constraint | Mục đích |
|---|---|---|
| `Id` | uuid PK | Asset identity. |
| `OwnerModule` | varchar(64) NOT NULL | Nạp entity. |
| `OwnerEntityId` | uuid NULL | Nạp entity; loose owner reference. |
| `FileName` | varchar(512) NOT NULL | Không dùng response này. |
| `ContentType` | varchar(128) NOT NULL | Không dùng; endpoint cố định octet-stream. |
| `SizeBytes` | bigint NOT NULL | Nạp entity. |
| `Checksum` | varchar(64) NULL | Nạp entity. |
| `FailureReason` | varchar(1000) NULL | Nạp entity. |
| `Kind` | varchar(32) NOT NULL | Nạp entity. |
| `StorageProvider` | varchar(32) NOT NULL | Phải Local. |
| `StorageKey` | varchar(1024) NOT NULL | Filter và storage lookup. |
| `Status` | varchar(32) NOT NULL | Phải Ready. |
| `Visibility` | varchar(16) NULL | Nạp entity. |
| `PublicMapVersionId` | uuid NULL | Nạp entity; loose MapDefinition reference. |
| `CreatedBy` | uuid NULL | Phải khớp authenticated user. |
| `CreatedOrganizationId` | uuid NULL | Nếu khác NULL thì phải khớp org header. |
| `CreatedAt` | timestamptz NOT NULL | Nạp entity. |
| `DeletedAt` | timestamptz NULL | Nạp entity. |

Index `(OwnerModule, OwnerEntityId)` và `Status`; StorageKey không có index khai báo.

## Mapping hành động người dùng và database

### 1. Tải object bytes — `GET /api/media/internal-download/{**key}`

- **Handler:** `MediaController.InternalDownload` → `InternalTransfer(key, token, "download")`.
- **Access:** query signed token; authenticated asset creator; org match nếu có CreatedOrganizationId.
- **Request:** route key, query `token`; body rỗng.
- **Response:** 200 file `application/octet-stream`.
- **Errors:** 401 missing auth/token; 400 invalid path; 403 signature/owner/org mismatch; 404 non-Local, missing/non-Ready asset or file; 500 I/O.
- **Database behavior theo thứ tự:** validate key/token; SELECT asset by `StorageKey`; kiểm tra provider, status, actor và org; stream storage object. Read-only, không transaction và không DML để rollback.

SQL tương đương:

```sql
SELECT * FROM media_assets WHERE "StorageKey" = :key LIMIT 1;
-- Không có ghi database; đọc bytes từ Local storage.
```
