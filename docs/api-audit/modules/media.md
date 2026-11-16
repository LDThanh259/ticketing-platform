# Media

## Chức năng

1. Upload file nhỏ trực tiếp hoặc tạo upload intent (`production/backend/src/Modules/Ticketing.Media/Api/Controllers/MediaController.cs:45-104`).
2. Confirm upload, đọc metadata, download/thumbnail và soft-delete (`production/backend/src/Modules/Ticketing.Media/Api/Controllers/MediaController.cs:106-187`).
3. Multipart chunk upload lifecycle (`production/backend/src/Modules/Ticketing.Media/Api/Controllers/LargeMediaUploadController.cs:34-150`).
4. Admin list assets và internal storage transport endpoints (`production/backend/src/Modules/Ticketing.Media/Api/Controllers/AdminMediaController.cs:43-69`; `production/backend/src/Modules/Ticketing.Media/Api/Controllers/MediaController.cs:189-249`).

Media xử lý hai nhóm dữ liệu khác nhau: metadata/lifecycle của asset nằm trong database, còn nội dung file nằm ở storage provider. Direct upload truyền file trong multipart request; upload intent trả URL ký số để client tải file trực tiếp; file lớn dùng session, part, complete/abort. Asset thường đi qua trạng thái pending/processing/ready hoặc failed/deleted. Download có thể trả redirect ký số hoặc stream; vì vậy response và khả năng tải còn phụ thuộc visibility, provider và trạng thái asset (`production/backend/src/Modules/Ticketing.Media/Api/Controllers/MediaController.cs:45-187`; `production/backend/src/Modules/Ticketing.Media/Api/Controllers/LargeMediaUploadController.cs:34-150`; `production/backend/src/Modules/Ticketing.Media/Application/Services/MediaService.cs:64-182,303-409,415-450`).

## Endpoints

Base `/api/media` ở `production/backend/src/Modules/Ticketing.Media/Api/Controllers/MediaController.cs:16`; multipart base `/api/media/large-upload` ở `production/backend/src/Modules/Ticketing.Media/Api/Controllers/LargeMediaUploadController.cs:11`; admin base `/api/admin/media` ở `production/backend/src/Modules/Ticketing.Media/Api/Controllers/AdminMediaController.cs:13`.

| Method / path | Handler; request → response | Quyền/lỗi và data effect |
|---|---|---|
| POST `/api/media` | `UploadDirect`; multipart fields `OwnerModule`, `OwnerEntityId`, `File` → metadata `MediaAssetResponse` (asset ID, owner, file metadata, kind/status and storage information) (`production/backend/src/Modules/Ticketing.Media/Api/Controllers/MediaController.cs:45-75`, DTO `production/backend/src/Modules/Ticketing.Media/Api/DTOs/MediaDtos.cs:6-10,31-60`). | File rỗng/thiếu trả 400; thiếu organization trả 403; giới hạn 10 MB. Service xác thực owner scope/content, lưu bytes vào storage rồi tạo metadata asset. |
| POST `/api/media/upload-intent` | `CreateUploadIntent`; JSON có `OwnerModule`, `OwnerEntityId`, tên file, MIME type khai báo và `SizeBytes`; trả `MediaId`, URL upload ký số, hạn URL và strategy upload (`production/backend/src/Modules/Ticketing.Media/Api/Controllers/MediaController.cs:77-104`, DTO `production/backend/src/Modules/Ticketing.Media/Api/DTOs/MediaDtos.cs:13-20,79-84`). | Thiếu organization trả 403; service kiểm tra MIME/size/owner scope. Tạo asset pending trước, sau đó cấp URL có thời hạn; client phải upload rồi gọi confirm. |
| POST `/api/media/{id}/confirm` | `ConfirmPresigned`; asset ID trên path, không body; xác nhận upload đã hoàn tất và trả metadata `MediaAssetResponse` với status/kind/checksum/variants nếu đã có (`production/backend/src/Modules/Ticketing.Media/Api/Controllers/MediaController.cs:106-114`; response DTO `production/backend/src/Modules/Ticketing.Media/Api/DTOs/MediaDtos.cs:31-60`). | Service kiểm tra object có thật và khớp khai báo; asset không tồn tại, upload chưa hoàn chỉnh hoặc provider verification lỗi được trả thành service error. UPDATE asset từ pending sang processing/ready/failed theo kết quả verification; có thể enqueue xử lý tiếp (`production/backend/src/Modules/Ticketing.Media/Application/Services/MediaService.cs:64-182`). |
| GET `/api/media/{id}` | `Get`; asset metadata DTO (`production/backend/src/Modules/Ticketing.Media/Api/Controllers/MediaController.cs:119-130`). | 404 if absent; response fields: owner module/entity, filename/content type/size, kind/status/failure, storage provider, created time and variants (`production/backend/src/Modules/Ticketing.Media/Api/DTOs/MediaDtos.cs:31-60`). |
| GET `/api/media/{id}/download` | `Download`; public image may return 302 to short-lived signed URL; otherwise file stream (`production/backend/src/Modules/Ticketing.Media/Api/Controllers/MediaController.cs:133-163`). | Missing stream 404; signed URL response no-store/no-referrer; storage signing/read external side effect. |
| GET `/api/media/{id}/thumbnail` | `DownloadThumbnail`; public thumbnail stream (`production/backend/src/Modules/Ticketing.Media/Api/Controllers/MediaController.cs:165-177`). | 404 if no public thumbnail; returns content stream, public cache 1 day and nosniff. |
| DELETE `/api/media/{id}` | `Delete`; path asset ID, không body; thành công trả boolean `{true}` (`production/backend/src/Modules/Ticketing.Media/Api/Controllers/MediaController.cs:179-187`). | Service đánh dấu asset deleted (soft-delete); response không khẳng định object bytes đã bị xóa vĩnh viễn. Dọn storage có thể do cleanup bất đồng bộ. |
| PUT `/api/media/internal-upload/{key}` | `InternalUpload`; raw body + signed query `token` → success envelope (`production/backend/src/Modules/Ticketing.Media/Api/Controllers/MediaController.cs:189-197`). | Authenticated owner, valid token/method/key, UploadOrg permission, Pending asset only; 100 MB limit. Writes local storage bytes (`production/backend/src/Modules/Ticketing.Media/Api/Controllers/MediaController.cs:207-239`). |
| GET `/api/media/internal-download/{key}` | `InternalDownload`; signed query token → byte stream (`production/backend/src/Modules/Ticketing.Media/Api/Controllers/MediaController.cs:199-205`). | Authenticated owner + valid signed token; Ready asset only; no-store/no-referrer. 400/403/404/500 sanitized transfer errors (`production/backend/src/Modules/Ticketing.Media/Api/Controllers/MediaController.cs:207-249`). |
| GET `/api/admin/media` | `AdminMediaController.List`; query `page,size,module,status` → `PagedResult<MediaAssetResponse>` (`production/backend/src/Modules/Ticketing.Media/Api/Controllers/AdminMediaController.cs:43-69`). | Authenticated; org header required; `media.assets.read.org` or `.read.global`; invalid page/size 400. Read-only. |
| POST `/api/media/large-upload/init` | `InitChunked`; JSON `{OwnerModule,OwnerEntityId,FileName,ContentType,SizeBytes}` → `{SessionId,MediaId,ChunkSizeBytes,TotalParts,ExpiresAt}` (`production/backend/src/Modules/Ticketing.Media/Api/Controllers/LargeMediaUploadController.cs:34-61`; request/response `production/backend/src/Modules/Ticketing.Media/Api/DTOs/MediaDtos.cs:22-28,87-93`). | Org required; service creates asset/session and starts provider multipart upload. |
| PUT `/api/media/large-upload/{sessionId}/parts/{partNumber}` | `UploadPart`; `sessionId` và số thứ tự part ở path; raw request body là bytes của part. Trả số part và byte count đã nhận (`production/backend/src/Modules/Ticketing.Media/Api/Controllers/LargeMediaUploadController.cs:64-103`). | Giới hạn request 100 MB; 404 nếu session không có, 409 nếu session không còn InProgress/hết hạn, 400 nếu part number hoặc size ngoài giới hạn. Provider nhận part trước, rồi DB ghi part number/ETag/size; nếu bước DB lỗi, trạng thái storage và DB có thể cần reconcile (`production/backend/src/Modules/Ticketing.Media/Api/Controllers/LargeMediaUploadController.cs:77-102`). |
| GET `/api/media/large-upload/{sessionId}/parts` | `ListParts`; session → uploaded part list (`production/backend/src/Modules/Ticketing.Media/Api/Controllers/LargeMediaUploadController.cs:105-123`). | 404 missing session, 409 not InProgress; DB read. |
| POST `/api/media/large-upload/{sessionId}/complete` | `Complete`; no body → `{SessionId,MediaId,Status}` (`production/backend/src/Modules/Ticketing.Media/Api/Controllers/LargeMediaUploadController.cs:125-140`). | Service validates/assembles provider parts, updates session/asset, may enqueue processing. |
| DELETE `/api/media/large-upload/{sessionId}` | `Abort`; no body → `{true}` (`production/backend/src/Modules/Ticketing.Media/Api/Controllers/LargeMediaUploadController.cs:142-150`). | Service aborts provider multipart upload and updates session/asset state. |

## Luồng xử lý

Controllers đọc user/organization và gọi `IMediaService`; admin list gọi `IMediaRepository.GetAllAsync` với paging/filter. Multipart controller cũng đi qua service/repository/provider tương ứng (`production/backend/src/Modules/Ticketing.Media/Api/Controllers/MediaController.cs:27-34,61-74`; `production/backend/src/Modules/Ticketing.Media/Api/Controllers/AdminMediaController.cs:62-69`; `production/backend/src/Modules/Ticketing.Media/Api/Controllers/LargeMediaUploadController.cs:14-31`). Service xác thực content type, size, owner scope; ghi object vào provider và lưu `MediaAsset`, `MediaVariant`, upload session/part metadata qua repository/`MediaDbContext` (`production/backend/src/Modules/Ticketing.Media/Application/Services/MediaService.cs:64-182,303-409,415-450`). Khi cần xử lý video, service gửi job RabbitMQ vào queue `media.video.transcode`; worker tạo output variant và cập nhật lifecycle sau đó (`production/backend/src/Modules/Ticketing.Media/Infrastructure/RabbitMq/MediaQueues.cs:6-15`).

## Schema hiện hành

MediaDbContext sở hữu asset, variant và upload-session metadata. Dấu ? nghĩa nullable; object bytes nằm ở storage provider, không nằm trong các bảng SQL này (production/backend/src/Modules/Ticketing.Media/Infrastructure/Persistence/MediaDbContext.cs:12-85).

| Bảng | Cột và kiểu dữ liệu | Khóa, quan hệ, constraint/index |
|---|---|---|
| **media_assets** | Id UUID; OwnerModule varchar(64); OwnerEntityId UUID?; CreatedBy UUID?; FileName varchar(512); ContentType varchar(128); SizeBytes bigint; Checksum varchar(64)?; FailureReason varchar(1000)?; Kind/Status enum string; StorageProvider varchar(32); StorageKey varchar(1024); Visibility varchar(16)?; PublicMapVersionId, CreatedOrganizationId UUID? | PK Id; index (OwnerModule,OwnerEntityId), Status; owner/map/org IDs là liên kết logic cross-module (MediaDbContext.cs:27-45). |
| **media_variants** | Id, MediaAssetId UUID; VariantType varchar(48); StorageKey varchar(1024); Width, Height integer?; SizeBytes bigint | PK Id; FK MediaAssetId tới media_assets; index asset (MediaDbContext.cs:49-60). |
| **media_upload_sessions** | Id, MediaAssetId UUID; UploadId varchar(1024); Status; ChunkSize, TotalParts integer; ExpiresAt, CreatedAt timestamp | PK Id; FK tới asset (MediaDbContext.cs:64-76). |
| **media_upload_parts** | Id, UploadSessionId UUID; PartNumber integer; ETag varchar(128)?; SizeBytes bigint | PK Id; FK UploadSessionId tới session; unique (UploadSessionId,PartNumber) (MediaDbContext.cs:78-85). |

Upload flow: asset/session là metadata SQL; file/chunk nằm ở external object storage. Quan hệ asset→variants/session và session→parts; Catalog/Map media IDs là tham chiếu logic, không khai báo FK cross-module. Snapshot schema ở production/backend/src/Modules/Ticketing.Media/Infrastructure/Persistence/Migrations/MediaDbContextModelSnapshot.cs.

### Sơ đồ quan hệ bảng

```mermaid
erDiagram
    MEDIA_ASSETS ||--o{ MEDIA_VARIANTS : media_asset_id
    MEDIA_ASSETS ||--o{ MEDIA_UPLOAD_SESSIONS : media_asset_id
    MEDIA_UPLOAD_SESSIONS ||--o{ MEDIA_UPLOAD_PARTS : upload_session_id
    MEDIA_ASSETS {
        uuid id PK
        string owner_module
        uuid owner_entity_id
        string status
        string storage_key
        uuid created_organization_id
    }
    MEDIA_VARIANTS {
        uuid id PK
        uuid media_asset_id FK
        string variant_type
        string storage_key
    }
    MEDIA_UPLOAD_SESSIONS {
        uuid id PK
        uuid media_asset_id FK
        string upload_id
        int total_parts
        timestamptz expires_at
    }
    MEDIA_UPLOAD_PARTS {
        uuid id PK
        uuid upload_session_id FK
        int part_number
        string etag
        bigint size_bytes
    }
```

Ba mũi tên là FK SQL nội bộ. Byte của file/chunk/variant nằm ở object storage theo `storage_key`, không phải trong các bảng này; các owner ID là tham chiếu logic tới module gọi Media.

### Diễn biến schema qua migrations

Migrations nằm trong production/backend/src/Modules/Ticketing.Media/Infrastructure/Persistence/Migrations/.

| Mốc | Thay đổi cấu trúc |
|---|---|
| Khởi tạo | **Trước:** chưa có bảng Media. **Sau:** tạo media_assets, media_variants, media_upload_sessions, media_upload_parts; thêm FK asset/session/part và unique (UploadSessionId,PartNumber) (20260820162948_InitialMediaSchema.cs:14-121). |
| Organization scope | **Trước:** asset chưa có organization owner scope. **Sau:** thêm CreatedOrganizationId nullable vào media_assets; migration kế tiếp backfill giá trị theo owner hiện có (20260924052353_AddMediaOrganizationScope.cs:14-22; 20260924060000_BackfillMediaOrganizationScope.cs:20-34). |
| Map version công khai | **Trước:** asset chưa lưu snapshot map được phép public. **Sau:** thêm PublicMapVersionId nullable để gắn asset với map snapshot được công khai (20260925100000_AddMediaMapVersionReference.cs:19-26). |
| Lý do thất bại | **Trước:** asset có trạng thái lỗi nhưng không có chỗ lưu lý do xử lý. **Sau:** thêm FailureReason nullable, varchar(1000), để lưu thông tin lỗi upload/processing (20261024110000_AddMediaFailureReason.cs:15-22). |

## Thay đổi dữ liệu / transaction / side effect

| Luồng API | Bảng/cột thay đổi | Nguồn giá trị, điều kiện và ranh giới |
|---|---|---|
| Direct upload | INSERT media_assets: owner, file metadata, kind/status, storage provider/key; UPDATE checksum/status sau upload | Owner/file/content từ request; object được ghi lên storage provider riêng trước/sau bước SQL theo service path (MediaService.cs:64-182). |
| Upload intent/confirm | INSERT media_assets + media_upload_sessions; confirm UPDATE status/checksum/kind/size | Service kiểm tra content type, size, owner scope và object tồn tại; signed URL/provider state không ở DB (MediaService.cs:303-409). |
| Multipart init/part/complete | INSERT/update upload session; INSERT media_upload_parts theo part number/ETag/size; complete cập nhật session/asset | Upload ID/parts do provider trả; unique session+part chống ghi trùng; complete yêu cầu provider assemble parts (MediaService.cs:415-450; MediaDbContext.cs:64-85). |
| Abort/delete | UPDATE session/asset lifecycle status; có thể hủy provider upload; delete vật lý dọn bất đồng bộ | Chỉ session/asset thuộc owner và trạng thái hợp lệ; object cleanup không đồng bộ với SQL. |
| Video processing | Worker INSERT media_variants, UPDATE media_assets status/failure | Job được gửi vào RabbitMQ media.video.transcode; worker tạo output variant rồi lưu kết quả (MediaQueues.cs:6-15). |

SQL và object storage/RabbitMQ không cùng transaction. Nếu storage action thành công nhưng DB/job action lỗi, cần retry hoặc cleanup; DB rollback không tự xóa object provider (MediaService.cs:64-182,303-409,415-450).

## Chưa rõ

Exact authorization annotations are action-specific and several internal actions rely on storage-provider validation; their full error status/body is not fully returned by the source excerpt. Provider bucket/key retention and cleanup timing depend on runtime configuration.


