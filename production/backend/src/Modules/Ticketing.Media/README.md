# Ticketing.Media

Module lưu trữ & xử lý media: upload trực tiếp (≤10MB), presigned single (10–100MB), chunked upload (≥100MB), download, xoá, xử lý ảnh và transcode video nền.

## Kiến trúc

```
Api/Controllers/    MediaController, LargeMediaUploadController, AdminMediaController
Api/DTOs/           MediaDtos (requests/responses)
Application/        IMediaService, MediaService, IMediaReader (cross-module contract),
                    UploadStrategyResolver, ImageProcessingService, MagicByteSniffer
Domain/             MediaAsset, MediaUploadSession (+ parts), enums (MediaStatus, MediaType, UploadStrategy)
Infrastructure/     Storage/Local + Storage/Minio (IStorageProvider, IChunkedStorageProvider),
                    Persistence/MediaDbContext, Services/MediaReader,
                    Workers/VideoTranscodeWorker, UploadSessionCleanupWorker
Options/            MediaOptions, MediaModuleOptions
```

## Chiến lược upload (UploadStrategyResolver)

| Strategy | Kích thước | Mô tả |
|---|---|---|
| `DirectUpload` | ≤ `DirectUploadMaxMb` (10MB) | POST multipart trực tiếp `/api/media` |
| `PresignedSingle` | 10–100MB (`PresignedSingleMaxMb`) | `POST /api/media/upload-intent` → upload tới URL (MinIO presigned / Local internal endpoint) → `POST /api/media/{id}/confirm` |
| `ChunkedUpload` | ≥ `ChunkedUploadMinMb` (100MB) | Init → upload từng part → complete |

## Endpoints

### Media core
| Method | Route | Mô tả |
|---|---|---|
| POST | `/api/media` | Direct upload (multipart, ≤10MB) |
| POST | `/api/media/upload-intent` | Tạo presigned upload URL (10–100MB) |
| POST | `/api/media/{id}/confirm` | Xác nhận presigned upload hoàn tất |
| GET | `/api/media/{id}` | Thông tin asset |
| GET | `/api/media/{id}/download` | Download (redirect presigned hoặc stream) |
| GET | `/api/media/{id}/thumbnail` | Thumbnail public cho ảnh Catalog |
| DELETE | `/api/media/{id}` | Soft delete |
| PUT | `/api/media/internal-upload/{**key}` | Internal upload cho Local provider (raw bytes, ≤100MB) |
| GET | `/api/media/internal-download/{**key}` | Internal download cho Local provider |

### Large upload (chunked)
| Method | Route | Mô tả |
|---|---|---|
| POST | `/api/media/large-upload/init` | Khởi tạo session (chunk size, total parts) |
| PUT | `/api/media/large-upload/{sessionId}/parts/{partNumber}` | Upload 1 part (≤100MB) |
| GET | `/api/media/large-upload/{sessionId}/parts` | Danh sách part (resume) |
| POST | `/api/media/large-upload/{sessionId}/complete` | Hoàn tất → asset Ready |
| DELETE | `/api/media/large-upload/{sessionId}` | Huỷ session |

### Admin
| Method | Route | Mô tả |
|---|---|---|
| GET | `/api/admin/media?page&size&module&status` | Danh sách asset (phân trang, filter) |

## Storage providers

Chọn qua `Media:StorageProvider`:

- **Local** (mặc định): lưu vào `Media:Local:RootPath` (vd `C:\TicketingMediaStorage`). Upload lớn dùng internal endpoints.
- **MinIO**: S3-compatible; presigned URLs thật cho upload/download. Cấu hình `Media:MinIO` (internal `Endpoint`, optional browser-reachable `PublicEndpoint`, credentials, bucket, `PresignedUrlExpiryMinutes`).

Cả hai đều implement `IStorageProvider` + `IChunkedStorageProvider`.

## Background workers

| Worker | Chức năng |
|---|---|
| `VideoTranscodeWorker` | Transcode video nền (qua `MediaTranscodeService`, message `VideoTranscodeRequest` trên RabbitMQ `MediaQueues`) |
| `UploadSessionCleanupWorker` | Dọn session upload quá hạn (`SessionExpiryHours`) |

## Cấu hình

```json
"Media": {
  "StorageProvider": "Local",
  "MaxFileSizeGb": 5,
  "AllowedImageContentTypes": ["image/jpeg", "image/png", "image/webp"],
  "AllowedDocumentContentTypes": ["application/pdf"],
  "AllowedVideoContentTypes": ["video/mp4", "video/quicktime", "video/webm"],
  "DirectUploadMaxMb": 10,
  "PresignedSingleMaxMb": 100,
  "ChunkedUploadMinMb": 100,
  "ChunkSizeMb": 8,
  "SessionExpiryHours": 24,
  "Local": { "RootPath": "C:\\TicketingMediaStorage" },
  "MinIO": { "Endpoint": "localhost:9000", "PublicEndpoint": "localhost:9000", "AccessKey": "minioadmin", "SecretKey": "minioadmin",
             "BucketName": "ticketing-media", "UseSsl": false, "PresignedUrlExpiryMinutes": 15 }
}
```

## Cross-module

`IMediaReader` (đăng ký trong module này) cho phép module khác (vd Catalog) đọc/kiểm tra media asset — ví dụ: banner của Event.
