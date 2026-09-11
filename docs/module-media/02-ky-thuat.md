# Media — kỹ thuật

> Đây là đặc tả kỹ thuật và kết quả audit tĩnh cho mã nguồn `production/`. Chữ ký có nhãn “đề xuất” chưa tồn tại. Các ví dụ là contract mục tiêu, không phải log runtime đã thu thập.

> Cập nhật SSOT 2026-09-11: tài liệu này vẫn chứa nhiều dòng audit tĩnh sinh trước các fix/runtime evidence ngày 2026-09-09, nên các nhãn như "không có `Authorize`" hoặc "controller/service chưa áp ownership thống nhất" phải được đối chiếu với mã nguồn hiện tại và report mới hơn trước khi dùng làm trạng thái cuối. Code local hiện có cleanup vật lý `media.deleted`, outbox atomic cho delete/ready, transcode ffmpeg có timeout, retry queue RabbitMQ hữu hạn có DLQ cuối và MinIO native multipart không phụ thuộc `Request.Body.Length`. Phase 3 **chưa production-ready** cho tới khi có staging parity, cross-user/expired URL runtime case, ffmpeg/RabbitMQ evidence, rollback drill và DataProtection key ring production setup.

## Kiến trúc module

Mục tiêu kỹ thuật: Lưu, xác minh và phân phối ảnh/tệp/video phục vụ nội dung. Dependency chung: Identity, storage Local/MinIO, RabbitMQ, Infrastructure outbox; Catalog/MapDefinition tham chiếu Media.

~~~mermaid
flowchart LR
  Caller["Actor / module gọi"] --> Entry["API, UI hoặc worker Media"]
  Entry --> UseCase["Use case theo từng feature ID"]
  UseCase --> State["Persistence / external adapter"]
  UseCase --> Dependency["Module và hạ tầng phụ thuộc"]
~~~

### Thành phần và luồng dữ liệu

| Thành phần production | Vai trò |
|---|---|
| [MediaController.cs](../../production/backend/src/Modules/Ticketing.Media/Api/Controllers/MediaController.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [LargeMediaUploadController.cs](../../production/backend/src/Modules/Ticketing.Media/Api/Controllers/LargeMediaUploadController.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [AdminMediaController.cs](../../production/backend/src/Modules/Ticketing.Media/Api/Controllers/AdminMediaController.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [MediaTranscodeService.cs](../../production/backend/src/Modules/Ticketing.Media/Infrastructure/Workers/MediaTranscodeService.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [UploadSessionCleanupWorker.cs](../../production/backend/src/Modules/Ticketing.Media/Infrastructure/Workers/UploadSessionCleanupWorker.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [VideoTranscodeWorker.cs](../../production/backend/src/Modules/Ticketing.Media/Infrastructure/Workers/VideoTranscodeWorker.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |

Luồng chuẩn đi từ actor/caller qua endpoint, component hoặc worker; application/service áp quy tắc và scope; persistence/external adapter thực hiện tác dụng phụ; response hoặc event được trả/phát sau ranh giới transaction. Những feature “chưa triển khai” chỉ sử dụng sơ đồ này làm pattern đích.

### Schema dữ liệu dùng chung

| Bảng hiện hữu | Entity | PK | Index/check/FK |
|---|---|---|---|
| [media_assets](../00-tong-quan/schema-du-lieu-production.md#table-media_assets) | MediaAsset | Id | Status; OwnerModule, OwnerEntityId |
| [media_upload_parts](../00-tong-quan/schema-du-lieu-production.md#table-media_upload_parts) | MediaUploadPart | Id | UploadSessionId, PartNumber UNIQUE; UploadSessionId → MediaUploadSession ON DELETE CASCADE |
| [media_upload_sessions](../00-tong-quan/schema-du-lieu-production.md#table-media_upload_sessions) | MediaUploadSession | Id | không khai báo thêm/quan hệ ID mềm |
| [media_variants](../00-tong-quan/schema-du-lieu-production.md#table-media_variants) | MediaVariant | Id | MediaAssetId; MediaAssetId → MediaAsset ON DELETE CASCADE |

Chi tiết từng cột, kiểu, bắt buộc/default và nguồn snapshot nằm tại [schema dữ liệu production](../00-tong-quan/schema-du-lieu-production.md). Quan hệ sang module khác thường là UUID mềm và phải được kiểm tra ở application layer.

### Dependency và cấu hình

- Thư viện/service/module: Identity, storage Local/MinIO, RabbitMQ, Infrastructure outbox; Catalog/MapDefinition tham chiếu Media.
- Biến môi trường/cấu hình: ConnectionStrings__Default, Media__StorageProvider, Media__StoragePath, Media__MaxFileSizeBytes, Minio__*, RabbitMQ__*.
- Secret phải đến từ secret manager hoặc environment tại runtime, không ghi trong repo/log.


## Quy ước

Envelope, Problem Details, tiền tệ, thời gian, transaction và mã lỗi chung: [Hợp đồng chung](../00-tong-quan/hop-dong-chung.md). Nghiệp vụ: [01-nghiep-vu.md](01-nghiep-vu.md). Triển khai: [03-trien-khai.md](03-trien-khai.md).

<a id="MEDIA-001"></a>
## MEDIA-001 — Upload trực tiếp

### Ví dụ contract tĩnh

Request POST /api/media:

~~~json
{
  "ownerModule": "Mẫu minh họa",
  "ownerEntityId": null,
  "file": "(binary multipart)"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "id": "11111111-1111-4111-8111-111111111111",
    "ownerModule": "Mẫu minh họa",
    "ownerEntityId": null,
    "fileName": "Sự kiện minh họa",
    "contentType": "Mẫu minh họa",
    "sizeBytes": 1,
    "kind": null,
    "status": null,
    "storageProvider": "Mẫu minh họa",
    "createdAt": "2026-10-01T12:00:00Z",
    "variants": []
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |
| NOT_FOUND | 404 | Không tìm thấy | ID không tồn tại hoặc được che bởi owner scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | POST /api/media |
| Auth | Không có `Authorize` trong nguồn hiện tại; route có thể được gọi công khai khi mounted. Đây là thiếu sót bảo mật nếu endpoint không được ingress/environment chặn; AUTH_REQUIRED/FORBIDDEN là contract đích sau hardening. |
| Điểm vào | [MediaController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/Controllers/MediaController.cs:39) — `public async Task<ActionResult<ApiResponse<MediaAssetResponse>>> UploadDirect( [FromForm] DirectUploadRequest request)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<MediaAssetResponse>>> UploadDirect( [FromForm] DirectUploadRequest request)` |
| Schema liên quan | [DirectUploadRequest](#schema-directuploadrequest), [MediaAssetResponse](#schema-mediaassetresponse), [ApiResponse](#schema-apiresponse) |

### Request

Body/query model: [DirectUploadRequest](#schema-directuploadrequest)

### Response

Thành công trả envelope chứa [MediaAssetResponse](#schema-mediaassetresponse), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Validate MIME/size.
2. Tạo storage key/asset.
3. Save binary.
4. Sniff MIME (hiện sau khi save).
5. Tạo thumbnail nếu ảnh.
6. MarkReady và lưu metadata.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Mã/nhãn xuất hiện trong nguồn liên quan: `URL`.
- multipart file bắt buộc, size1..10MiB ở endpoint; allowlist ảnhjpeg/png/webp,PDF,videoMP4/QuickTime/WebM; quota tổng từ Media options.
- Controller/service chưa áp ownership thống nhất; tài nguyên có thể được đọc/sửa qua ID hoặc key mà không đối chiếu chủ sở hữu.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `File.OpenReadStream`, `_mediaService.CreateDirectUploadAsync`, `MediaAssetResponse.From`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Yêu cầu session xác thực cho mutation; lấy uploader từ server; chỉ owner hoặc quyền quản trị được thao tác. Download public chỉ áp asset Ready được công bố; trả 404 cho private của người khác.

<a id="MEDIA-002"></a>
## MEDIA-002 — Tạo yêu cầu upload có URL

### Ví dụ contract tĩnh

Request POST /api/media/upload-intent:

~~~json
{
  "ownerModule": "Mẫu minh họa",
  "ownerEntityId": null,
  "fileName": "Sự kiện minh họa",
  "contentType": "Mẫu minh họa",
  "sizeBytes": 1
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "mediaId": "11111111-1111-4111-8111-111111111111",
    "uploadUrl": "Mẫu minh họa",
    "expiresAt": "2026-10-01T12:00:00Z",
    "strategy": null
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |
| NOT_FOUND | 404 | Không tìm thấy | ID không tồn tại hoặc được che bởi owner scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | POST /api/media/upload-intent |
| Auth | Không có `Authorize` trong nguồn hiện tại; route có thể được gọi công khai khi mounted. Đây là thiếu sót bảo mật nếu endpoint không được ingress/environment chặn; AUTH_REQUIRED/FORBIDDEN là contract đích sau hardening. |
| Điểm vào | [MediaController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/Controllers/MediaController.cs:67) — `public async Task<ActionResult<ApiResponse<UploadIntentResponse>>> CreateUploadIntent( [FromBody] UploadIntentRequest request)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<UploadIntentResponse>>> CreateUploadIntent( [FromBody] UploadIntentRequest request)` |
| Schema liên quan | [UploadIntentRequest](#schema-uploadintentrequest), [UploadIntentResponse](#schema-uploadintentresponse), [ApiResponse](#schema-apiresponse) |

### Request

Body/query model: [UploadIntentRequest](#schema-uploadintentrequest)

### Response

Thành công trả envelope chứa [UploadIntentResponse](#schema-uploadintentresponse), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Validate MIME/size.
2. BuildStorageKey.
3. Lấy presigned URL/fallback local.
4. Lưu asset Pending.
5. Trả mediaId/uploadUrl/expiresAt.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Size phải dương và<=MaxFileSize; URL TTL mặc định15phút; local fallback hiện không phải URL có chữ ký.
- Controller/service chưa áp ownership thống nhất; tài nguyên có thể được đọc/sửa qua ID hoặc key mà không đối chiếu chủ sở hữu.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_mediaService.CreateUploadIntentAsync`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Yêu cầu session xác thực cho mutation; lấy uploader từ server; chỉ owner hoặc quyền quản trị được thao tác. Download public chỉ áp asset Ready được công bố; trả 404 cho private của người khác.

<a id="MEDIA-003"></a>
## MEDIA-003 — Xác nhận object đã upload

### Ví dụ contract tĩnh

Request POST /api/media/{id:guid}/confirm:

~~~json
{
  "resourceId": "11111111-1111-1111-1111-111111111111"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "id": "11111111-1111-4111-8111-111111111111",
    "ownerModule": "Mẫu minh họa",
    "ownerEntityId": null,
    "fileName": "Sự kiện minh họa",
    "contentType": "Mẫu minh họa",
    "sizeBytes": 1,
    "kind": null,
    "status": null,
    "storageProvider": "Mẫu minh họa",
    "createdAt": "2026-10-01T12:00:00Z",
    "variants": []
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |
| RATE_LIMITED | 429 | Vượt giới hạn | Actor/IP vượt quota đã cấu hình |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | POST /api/media/{id:guid}/confirm |
| Auth | Không có `Authorize` trong nguồn hiện tại; route có thể được gọi công khai khi mounted. Đây là thiếu sót bảo mật nếu endpoint không được ingress/environment chặn; AUTH_REQUIRED/FORBIDDEN là contract đích sau hardening. |
| Điểm vào | [MediaController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/Controllers/MediaController.cs:93) — `public async Task<ActionResult<ApiResponse<MediaAssetResponse>>> ConfirmPresigned(Guid id)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<MediaAssetResponse>>> ConfirmPresigned(Guid id)` |
| Schema liên quan | [MediaAssetResponse](#schema-mediaassetresponse), [ApiResponse](#schema-apiresponse) |

### Request

Route: id: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

Thành công trả envelope chứa [MediaAssetResponse](#schema-mediaassetresponse), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Lấy asset.
2. Đọc object.
3. Tạo thumbnail nếu ảnh.
4. MarkReady.
5. Save metadata.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Chỉ owner được confirm, object phải đúng size/MIME/checksum trước Ready; đây là yêu cầu đích bổ sung so với code hiện tại.
- Comment nêu size/checksum nhưng code chỉ GetAsync rồi MarkReady; chưa xác minh byte thực hoặc MIME ở nhánh presigned.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_mediaService.ConfirmPresignedUploadAsync`, `MediaAssetResponse.From`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

So byte thực với khai báo và quota; sniff MIME từ object; kiểm tra checksum; mismatch giữ Failed/quarantine và không công bố.

<a id="MEDIA-004"></a>
## MEDIA-004 — Xem chi tiết asset

### Ví dụ contract tĩnh

Request GET /api/media/{id:guid}: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "id": "11111111-1111-4111-8111-111111111111",
    "ownerModule": "Mẫu minh họa",
    "ownerEntityId": null,
    "fileName": "Sự kiện minh họa",
    "contentType": "Mẫu minh họa",
    "sizeBytes": 1,
    "kind": null,
    "status": null,
    "storageProvider": "Mẫu minh họa",
    "createdAt": "2026-10-01T12:00:00Z",
    "variants": []
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| NOT_FOUND | 404 | Không tìm thấy | ID không tồn tại hoặc được che bởi owner scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | GET /api/media/{id:guid} |
| Auth | Không có `Authorize` trong nguồn hiện tại; route có thể được gọi công khai khi mounted. Đây là thiếu sót bảo mật nếu endpoint không được ingress/environment chặn; AUTH_REQUIRED/FORBIDDEN là contract đích sau hardening. |
| Điểm vào | [MediaController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/Controllers/MediaController.cs:103) — `public async Task<ActionResult<ApiResponse<MediaAssetResponse>>> Get(Guid id)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<MediaAssetResponse>>> Get(Guid id)` |
| Schema liên quan | [MediaAssetResponse](#schema-mediaassetresponse), [ApiResponse](#schema-apiresponse) |

### Request

Route: id: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

Thành công trả envelope chứa [MediaAssetResponse](#schema-mediaassetresponse), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Actor yêu cầu xem chi tiết asset với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua _mediaService.GetAssetAsync, MediaAssetResponse.From; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 404 khi tài nguyên không tồn tại hoặc không thuộc phạm vi actor.
- Mã/nhãn xuất hiện trong nguồn liên quan: `URL`.
- Controller/service chưa áp ownership thống nhất; tài nguyên có thể được đọc/sửa qua ID hoặc key mà không đối chiếu chủ sở hữu.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_mediaService.GetAssetAsync`, `MediaAssetResponse.From`.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Yêu cầu session xác thực cho mutation; lấy uploader từ server; chỉ owner hoặc quyền quản trị được thao tác. Download public chỉ áp asset Ready được công bố; trả 404 cho private của người khác.

<a id="MEDIA-005"></a>
## MEDIA-005 — Tải asset

**Transport thực tế:** request không có body; thành công trả stream nhị phân với `Content-Type` của asset và tên file qua `FileResult`. JSON response minh họa bên dưới không áp dụng cho nhánh thành công này; lỗi 404 dùng Problem Details.

### Ví dụ contract tĩnh

Request GET /api/media/{id:guid}/download: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| NOT_FOUND | 404 | Không tìm thấy | ID không tồn tại hoặc được che bởi owner scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | GET /api/media/{id:guid}/download |
| Auth | Không có `Authorize` trong nguồn hiện tại; route có thể được gọi công khai khi mounted. Đây là thiếu sót bảo mật nếu endpoint không được ingress/environment chặn; AUTH_REQUIRED/FORBIDDEN là contract đích sau hardening. |
| Điểm vào | [MediaController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/Controllers/MediaController.cs:119) — `public async Task<ActionResult> Download(Guid id)` |
| Chữ ký | `public async Task<ActionResult> Download(Guid id)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Route: id: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Actor yêu cầu tải asset với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua _mediaService.OpenAssetStreamAsync, ApiProblem.Result, _mediaService.GetAssetAsync; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 404 khi tài nguyên không tồn tại hoặc không thuộc phạm vi actor.
- Controller/service chưa áp ownership thống nhất; tài nguyên có thể được đọc/sửa qua ID hoặc key mà không đối chiếu chủ sở hữu.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_mediaService.OpenAssetStreamAsync`, `ApiProblem.Result`, `_mediaService.GetAssetAsync`.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Yêu cầu session xác thực cho mutation; lấy uploader từ server; chỉ owner hoặc quyền quản trị được thao tác. Download public chỉ áp asset Ready được công bố; trả 404 cho private của người khác.

<a id="MEDIA-006"></a>
## MEDIA-006 — Xóa asset

### Ví dụ contract tĩnh

Request DELETE /api/media/{id:guid}: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "success": false,
    "data": null,
    "errorCode": null,
    "message": null,
    "timestamp": "2026-10-01T12:00:00Z"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |
| NOT_FOUND | 404 | Không tìm thấy | ID không tồn tại hoặc được che bởi owner scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | DELETE /api/media/{id:guid} |
| Auth | Không có `Authorize` trong nguồn hiện tại; route có thể được gọi công khai khi mounted. Đây là thiếu sót bảo mật nếu endpoint không được ingress/environment chặn; AUTH_REQUIRED/FORBIDDEN là contract đích sau hardening. |
| Điểm vào | [MediaController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/Controllers/MediaController.cs:135) — `public async Task<ActionResult<ApiResponse<bool>>> Delete(Guid id)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<bool>>> Delete(Guid id)` |
| Schema liên quan | [ApiResponse](#schema-apiresponse) |

### Request

Route: id: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

Thành công trả envelope chứa [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Actor gửi yêu cầu xóa asset cùng dữ liệu bắt buộc.
2. Máy chủ xác minh phiên/quyền và validate schema trước khi thay đổi dữ liệu.
3. Thực hiện _mediaService.DeleteAsync, theo quy tắc chức năng ở dưới.
4. Lưu thay đổi; chỉ xác nhận thành công sau khi trạng thái cần lưu đã hoàn tất, ghi audit cho thao tác đặc quyền.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Mã/nhãn xuất hiện trong nguồn liên quan: `URL`.
- Controller/service chưa áp ownership thống nhất; tài nguyên có thể được đọc/sửa qua ID hoặc key mà không đối chiếu chủ sở hữu.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_mediaService.DeleteAsync`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Yêu cầu session xác thực cho mutation; lấy uploader từ server; chỉ owner hoặc quyền quản trị được thao tác. Download public chỉ áp asset Ready được công bố; trả 404 cho private của người khác.

<a id="MEDIA-007"></a>
## MEDIA-007 — Ghi object theo storage key

**Transport thực tế:** request body là stream nhị phân và `Content-Type`, không phải JSON; thành công trả `ApiResponse<bool>`. Endpoint này chỉ được giữ khi có chữ ký URL/service authorization và canonical path containment.

### Ví dụ contract tĩnh

Request PUT /api/media/internal-upload/{**key}:

~~~json
{
  "resourceId": "11111111-1111-1111-1111-111111111111"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |
| NOT_FOUND | 404 | Không tìm thấy | ID không tồn tại hoặc được che bởi owner scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | PUT /api/media/internal-upload/{**key} |
| Auth | Không có `Authorize` trong nguồn hiện tại; route có thể được gọi công khai khi mounted. Đây là thiếu sót bảo mật nếu endpoint không được ingress/environment chặn; AUTH_REQUIRED/FORBIDDEN là contract đích sau hardening. |
| Điểm vào | [MediaController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/Controllers/MediaController.cs:147) — `public async Task<ActionResult> InternalUpload(string key)` |
| Chữ ký | `public async Task<ActionResult> InternalUpload(string key)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Route: **key: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Actor gửi yêu cầu ghi object theo storage key cùng dữ liệu bắt buộc.
2. Máy chủ xác minh phiên/quyền và validate schema trước khi thay đổi dữ liệu.
3. Thực hiện _storageProvider.SaveAsync, theo quy tắc chức năng ở dưới.
4. Lưu thay đổi; chỉ xác nhận thành công sau khi trạng thái cần lưu đã hoàn tất, ghi audit cho thao tác đặc quyền.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- LocalStorageProvider.ResolvePath chỉ Path.Combine; key từ URL chưa được kiểm tra canonical path nằm dưới storage root. URL nội bộ cũng chưa ký hạn dùng.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_storageProvider.SaveAsync`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Canonicalize đường dẫn rồi kiểm tra nằm trong root với separator boundary; từ chối absolute/parent traversal và đường qua symlink; bỏ key tùy ý khỏi API công khai, dùng upload session owner+expiry và quyền đọc asset.

<a id="MEDIA-008"></a>
## MEDIA-008 — Đọc object theo storage key

**Transport thực tế:** request không có body; thành công trả `application/octet-stream`, không phải JSON envelope. Lỗi storage phải được chuẩn hóa và không lộ đường dẫn vật lý.

### Ví dụ contract tĩnh

Request GET /api/media/internal-download/{**key}: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| NOT_FOUND | 404 | Không tìm thấy | ID không tồn tại hoặc được che bởi owner scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | GET /api/media/internal-download/{**key} |
| Auth | Không có `Authorize` trong nguồn hiện tại; route có thể được gọi công khai khi mounted. Đây là thiếu sót bảo mật nếu endpoint không được ingress/environment chặn; AUTH_REQUIRED/FORBIDDEN là contract đích sau hardening. |
| Điểm vào | [MediaController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/Controllers/MediaController.cs:158) — `public async Task<ActionResult> InternalDownload(string key)` |
| Chữ ký | `public async Task<ActionResult> InternalDownload(string key)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Route: **key: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Actor yêu cầu đọc object theo storage key với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua _storageProvider.GetAsync; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- LocalStorageProvider.ResolvePath chỉ Path.Combine; key từ URL chưa được kiểm tra canonical path nằm dưới storage root. URL nội bộ cũng chưa ký hạn dùng.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_storageProvider.GetAsync`.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Canonicalize đường dẫn rồi kiểm tra nằm trong root với separator boundary; từ chối absolute/parent traversal và đường qua symlink; bỏ key tùy ý khỏi API công khai, dùng upload session owner+expiry và quyền đọc asset.

<a id="MEDIA-009"></a>
## MEDIA-009 — Khởi tạo upload chia phần

### Ví dụ contract tĩnh

Request POST /api/media/large-upload/init:

~~~json
{
  "ownerModule": "Mẫu minh họa",
  "ownerEntityId": null,
  "fileName": "Sự kiện minh họa",
  "contentType": "Mẫu minh họa",
  "sizeBytes": 1
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "sessionId": "11111111-1111-4111-8111-111111111111",
    "mediaId": "11111111-1111-4111-8111-111111111111",
    "chunkSizeBytes": 1,
    "totalParts": 1,
    "expiresAt": "2026-10-01T12:00:00Z"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |
| NOT_FOUND | 404 | Không tìm thấy | ID không tồn tại hoặc được che bởi owner scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | POST /api/media/large-upload/init |
| Auth | Không có `Authorize` trong nguồn hiện tại; route có thể được gọi công khai khi mounted. Đây là thiếu sót bảo mật nếu endpoint không được ingress/environment chặn; AUTH_REQUIRED/FORBIDDEN là contract đích sau hardening. |
| Điểm vào | [LargeMediaUploadController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/Controllers/LargeMediaUploadController.cs:38) — `public async Task<ActionResult<ApiResponse<InitChunkedUploadResponse>>> InitChunked( [FromBody] InitChunkedUploadRequest request)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<InitChunkedUploadResponse>>> InitChunked( [FromBody] InitChunkedUploadRequest request)` |
| Schema liên quan | [InitChunkedUploadRequest](#schema-initchunkeduploadrequest), [InitChunkedUploadResponse](#schema-initchunkeduploadresponse), [ApiResponse](#schema-apiresponse) |

### Request

Body/query model: [InitChunkedUploadRequest](#schema-initchunkeduploadrequest)

### Response

Thành công trả envelope chứa [InitChunkedUploadResponse](#schema-initchunkeduploadresponse), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Validate MIME/size và ngưỡng.
2. Storage initiate multipart.
3. Tính totalParts/expiry.
4. Lưu asset.
5. Lưu upload session.
6. Trả session/media/chunk metadata.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Size>PresignedSingleMaxBytes mặc định100MiB; max5GiB; chunk8MiB; session24giờ; partCount=ceil(size/chunk).
- Controller/service chưa áp ownership thống nhất; tài nguyên có thể được đọc/sửa qua ID hoặc key mà không đối chiếu chủ sở hữu.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_mediaService.InitiateChunkedUploadAsync`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Yêu cầu session xác thực cho mutation; lấy uploader từ server; chỉ owner hoặc quyền quản trị được thao tác. Download public chỉ áp asset Ready được công bố; trả 404 cho private của người khác.

<a id="MEDIA-010"></a>
## MEDIA-010 — Gửi một phần upload

### Ví dụ contract tĩnh

Request PUT /api/media/large-upload/{sessionId:guid}/parts/{partNumber:int}:

~~~json
{
  "resourceId": "11111111-1111-1111-1111-111111111111"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "partNumber": 1,
    "sizeBytes": 1
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |
| NOT_FOUND | 404 | Không tìm thấy | ID không tồn tại hoặc được che bởi owner scope |
| CONFLICT | 409 | Xung đột trạng thái | Phiên bản, trạng thái, idempotency hoặc tài nguyên cạnh tranh không cho phép |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | PUT /api/media/large-upload/{sessionId:guid}/parts/{partNumber:int} |
| Auth | Không có `Authorize` trong nguồn hiện tại; route có thể được gọi công khai khi mounted. Đây là thiếu sót bảo mật nếu endpoint không được ingress/environment chặn; AUTH_REQUIRED/FORBIDDEN là contract đích sau hardening. |
| Điểm vào | [LargeMediaUploadController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/Controllers/LargeMediaUploadController.cs:66) — `public async Task<ActionResult<ApiResponse<UploadedPartDto>>> UploadPart( Guid sessionId, int partNumber)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<UploadedPartDto>>> UploadPart( Guid sessionId, int partNumber)` |
| Schema liên quan | [UploadedPartDto](#schema-uploadedpartdto), [ApiResponse](#schema-apiresponse) |

### Request

Route: sessionId: uuid/string theo route constraint; partNumber: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

Thành công trả envelope chứa [UploadedPartDto](#schema-uploadedpartdto), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Lấy session.
2. Lấy asset.
3. Ghi raw Request.Body vào part storage.
4. Ghi MediaUploadPart gồm ETag/size.
5. Trả partNumber/size.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- 404 khi tài nguyên không tồn tại hoặc không thuộc phạm vi actor.
- Đích: partNumber1..TotalParts, sessionInProgress chưa hết hạn, đúng owner; payload tối đa100MiB ở controller nhưng cần giới hạn theo8MiB/session.
- UploadPart ghi trực tiếp storage và AddPartAsync, bỏ qua validate range trong GetPartUploadUrlAsync; chưa kiểm tra expiry/ownership/độ dài part.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_sessionRepository.GetSessionByIdAsync`, `ApiProblem.Result`, `_mediaRepository.GetByIdAsync`, `chunked.UploadPartAsync`, `MediaUploadPart.New`, `_sessionRepository.AddPartAsync`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Đọc session dưới owner scope; chỉ InProgress và chưa hết hạn; partNumber 1..TotalParts; byte thực nhận không vượt ChunkSizeBytes, part cuối đúng remaining; upsert idempotent theo session/part với checksum.

<a id="MEDIA-011"></a>
## MEDIA-011 — Liệt kê phần để tiếp tục upload

### Ví dụ contract tĩnh

Request GET /api/media/large-upload/{sessionId:guid}/parts: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "partNumber": 1,
    "sizeBytes": 1
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| NOT_FOUND | 404 | Không tìm thấy | ID không tồn tại hoặc được che bởi owner scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | GET /api/media/large-upload/{sessionId:guid}/parts |
| Auth | Không có `Authorize` trong nguồn hiện tại; route có thể được gọi công khai khi mounted. Đây là thiếu sót bảo mật nếu endpoint không được ingress/environment chặn; AUTH_REQUIRED/FORBIDDEN là contract đích sau hardening. |
| Điểm vào | [LargeMediaUploadController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/Controllers/LargeMediaUploadController.cs:103) — `public async Task<ActionResult<ApiResponse<List<UploadedPartDto>>>> ListParts(Guid sessionId)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<List<UploadedPartDto>>>> ListParts(Guid sessionId)` |
| Schema liên quan | [UploadedPartDto](#schema-uploadedpartdto), [ApiResponse](#schema-apiresponse) |

### Request

Route: sessionId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

Thành công trả envelope chứa [UploadedPartDto](#schema-uploadedpartdto), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Tải parts theo session.
2. Map partNumber/sizeBytes.
3. Trả danh sách.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Chỉ trả các part của session thuộc actor; dùng để resume, không chứng minh upload đã Complete.
- Controller/service chưa áp ownership thống nhất; tài nguyên có thể được đọc/sửa qua ID hoặc key mà không đối chiếu chủ sở hữu.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_sessionRepository.GetPartsAsync`, `parts.Select`.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Yêu cầu session xác thực cho mutation; lấy uploader từ server; chỉ owner hoặc quyền quản trị được thao tác. Download public chỉ áp asset Ready được công bố; trả 404 cho private của người khác.

<a id="MEDIA-012"></a>
## MEDIA-012 — Hoàn tất upload chia phần

### Ví dụ contract tĩnh

Request POST /api/media/large-upload/{sessionId:guid}/complete:

~~~json
{
  "resourceId": "11111111-1111-1111-1111-111111111111"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "sessionId": "11111111-1111-4111-8111-111111111111",
    "mediaId": "11111111-1111-4111-8111-111111111111",
    "status": null
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | POST /api/media/large-upload/{sessionId:guid}/complete |
| Auth | Không có `Authorize` trong nguồn hiện tại; route có thể được gọi công khai khi mounted. Đây là thiếu sót bảo mật nếu endpoint không được ingress/environment chặn; AUTH_REQUIRED/FORBIDDEN là contract đích sau hardening. |
| Điểm vào | [LargeMediaUploadController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/Controllers/LargeMediaUploadController.cs:118) — `public async Task<ActionResult<ApiResponse<CompleteUploadResponse>>> Complete(Guid sessionId)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<CompleteUploadResponse>>> Complete(Guid sessionId)` |
| Schema liên quan | [CompleteUploadResponse](#schema-completeuploadresponse), [ApiResponse](#schema-apiresponse) |

### Request

Route: sessionId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

Thành công trả envelope chứa [CompleteUploadResponse](#schema-completeuploadresponse), [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Tải session/state.
2. Tải asset và parts có thứ tự.
3. CompleteMultipartUploadAsync.
4. Video publish transcode request hoặc nonvideo Ready.
5. Update asset/session.
6. Trả trạng thái thực.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Completed replay trả session cũ; Aborted/Expired conflict; video Uploaded cần worker, không phải Ready ngay.
- Response đặt Ready cố định dù video mới MarkUploaded; CompleteChunkedUploadAsync chưa kiểm tra đủ tổng parts và kích thước/checksum.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_mediaService.CompleteChunkedUploadAsync`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Xác minh đủ dãy 1..TotalParts, tổng byte và checksum trước ghép; response phản ánh asset status thực; video chỉ Ready sau transcode; dùng outbox cho yêu cầu xử lý video.

<a id="MEDIA-013"></a>
## MEDIA-013 — Hủy upload chia phần

### Ví dụ contract tĩnh

Request DELETE /api/media/large-upload/{sessionId:guid}: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "success": false,
    "data": null,
    "errorCode": null,
    "message": null,
    "timestamp": "2026-10-01T12:00:00Z"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |
| NOT_FOUND | 404 | Không tìm thấy | ID không tồn tại hoặc được che bởi owner scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | DELETE /api/media/large-upload/{sessionId:guid} |
| Auth | Không có `Authorize` trong nguồn hiện tại; route có thể được gọi công khai khi mounted. Đây là thiếu sót bảo mật nếu endpoint không được ingress/environment chặn; AUTH_REQUIRED/FORBIDDEN là contract đích sau hardening. |
| Điểm vào | [LargeMediaUploadController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/Controllers/LargeMediaUploadController.cs:133) — `public async Task<ActionResult<ApiResponse<bool>>> Abort(Guid sessionId)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<bool>>> Abort(Guid sessionId)` |
| Schema liên quan | [ApiResponse](#schema-apiresponse) |

### Request

Route: sessionId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

Thành công trả envelope chứa [ApiResponse](#schema-apiresponse); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Tải session.
2. Nếu terminal tương thích trả.
3. Abort storage multipart.
4. MarkAborted và save.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Completed/Aborted là no-op; các session khác abort multipart rồi MarkAborted; cần đồng bộ với cleanup/complete.
- Controller/service chưa áp ownership thống nhất; tài nguyên có thể được đọc/sửa qua ID hoặc key mà không đối chiếu chủ sở hữu.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_mediaService.AbortChunkedUploadAsync`.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Yêu cầu session xác thực cho mutation; lấy uploader từ server; chỉ owner hoặc quyền quản trị được thao tác. Download public chỉ áp asset Ready được công bố; trả 404 cho private của người khác.

<a id="MEDIA-014"></a>
## MEDIA-014 — Liệt kê asset

### Ví dụ contract tĩnh

Request GET /api/admin/media: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "id": "11111111-1111-4111-8111-111111111111",
    "ownerModule": "Mẫu minh họa",
    "ownerEntityId": null,
    "fileName": "Sự kiện minh họa",
    "contentType": "Mẫu minh họa",
    "sizeBytes": 1,
    "kind": null,
    "status": null,
    "storageProvider": "Mẫu minh họa",
    "createdAt": "2026-10-01T12:00:00Z",
    "variants": []
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| NOT_FOUND | 404 | Không tìm thấy | ID không tồn tại hoặc được che bởi owner scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | GET /api/admin/media |
| Auth | Authenticated; cần kiểm tra policy/ownership trong service |
| Điểm vào | [AdminMediaController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/Controllers/AdminMediaController.cs:28) — `public async Task<ActionResult<ApiResponse<PagedResult<MediaAssetResponse>>>> List( [FromQuery] int page = 1, [FromQuery] int size = 20, [FromQuery] string? module = null, [FromQuery] string? status = null)` |
| Chữ ký | `public async Task<ActionResult<ApiResponse<PagedResult<MediaAssetResponse>>>> List( [FromQuery] int page = 1, [FromQuery] int size = 20, [FromQuery] string? module = null, [FromQuery] string? status = null)` |
| Schema liên quan | [MediaAssetResponse](#schema-mediaassetresponse), [ApiResponse](#schema-apiresponse), [PagedResult](#schema-pagedresult) |

### Request

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

### Response

Thành công trả envelope chứa [MediaAssetResponse](#schema-mediaassetresponse), [ApiResponse](#schema-apiresponse), [PagedResult](#schema-pagedresult); HTTP status theo controller.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Actor yêu cầu liệt kê asset với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua _mediaRepository.GetAllAsync, Items.Select; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

### Lỗi và edge case

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Controller/service chưa áp ownership thống nhất; tài nguyên có thể được đọc/sửa qua ID hoặc key mà không đối chiếu chủ sở hữu.

### Gọi chéo, transaction, hiệu năng

- Gọi trực tiếp nhận diện từ feature map: `_mediaRepository.GetAllAsync`, `Items.Select`.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Yêu cầu session xác thực cho mutation; lấy uploader từ server; chỉ owner hoặc quyền quản trị được thao tác. Download public chỉ áp asset Ready được công bố; trả 404 cho private của người khác.

<a id="MEDIA-015"></a>
## MEDIA-015 — Transcode video và thumbnail

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| NOT_FOUND | 404 | Không tìm thấy | ID không tồn tại hoặc được che bởi owner scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI LOCAL/CẦN RUNTIME EVIDENCE |
| HTTP/event/job | Job RabbitMQ `media.video.transcode`; không có endpoint HTTP trực tiếp. |
| Auth | Đề xuất: authenticated và owner/tenant scope trừ khi đặc tả nghiệp vụ nói public. |
| Điểm vào | [MediaTranscodeService.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Infrastructure/Workers/MediaTranscodeService.cs:30) — `Task TranscodeAsync(VideoTranscodeRequest request, CancellationToken ct = default)` |
| Chữ ký | `Task TranscodeAsync(VideoTranscodeRequest request, CancellationToken ct = default)` — đề xuất |
| Schema liên quan | [VideoTranscodeRequest](#schema-videotranscoderequest) |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Đọc asset Uploaded.
2. Chạy transcode có timeout/quota.
3. Lưu biến thể720p và thumbnail.
4. Verify tệp output.
5. Asset Ready và media.ready outbox atomic.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Worker gọi `ffmpeg` để tạo mp4 720p và thumbnail; nếu `ffmpeg` lỗi/không tồn tại thì exception propagate để message đi retry queue, không đánh dấu Ready giả.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Media/Infrastructure/Workers/MediaTranscodeService.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Cần bổ sung evidence runtime ffmpeg trên staging và giới hạn CPU/memory theo môi trường; timeout và retry hữu hạn/DLQ đã có trong code local.

<a id="MEDIA-016"></a>
## MEDIA-016 — Dọn phiên upload hết hạn

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| CONFLICT | 409 | Xung đột trạng thái | Phiên bản, trạng thái, idempotency hoặc tài nguyên cạnh tranh không cho phép |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [UploadSessionCleanupWorker.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Infrastructure/Workers/UploadSessionCleanupWorker.cs:45) — `private async Task CleanupAsync(CancellationToken cancellationToken)` |
| Chữ ký | `private async Task CleanupAsync(CancellationToken cancellationToken)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Quét session InProgress hết hạn.
2. Abort parts storage.
3. Mark Expired.
4. Lưu; lỗi riêng session không chặn batch khác.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Cleanup có nhưng chưa có atomic claim với Complete/Abort trên nhiều replica.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Media/Infrastructure/Workers/UploadSessionCleanupWorker.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Claim trạng thái trước xóa parts; complete phải kiểm tra state/expiry cùng concurrency token; paginate batch và kiểm thử cleanup/complete race.

<a id="MEDIA-017"></a>
## MEDIA-017 — Worker video RabbitMQ

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| INTERNAL_ERROR | 500 | Lỗi nội bộ | Lỗi không dự kiến; log correlationId và không lộ exception |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [VideoTranscodeWorker.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Infrastructure/Workers/VideoTranscodeWorker.cs:80) — `private async Task HandleMessageAsync( IChannel channel, BasicDeliverEventArgs ea, CancellationToken cancellationToken)` |
| Chữ ký | `private async Task HandleMessageAsync( IChannel channel, BasicDeliverEventArgs ea, CancellationToken cancellationToken)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Nhận video request.
2. Resolve scoped transcode service.
3. Xử lý idempotent theo mediaId/version.
4. ACK sau kết quả bền vững.
5. Retry/DLQ nếu lỗi.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Worker return nếu broker unavailable khi khởi động; nack không requeue và chưa có DLX explicit.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Media/Infrastructure/Workers/VideoTranscodeWorker.cs`; cần trace caller/callee trong acceptance.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Thêm reconnect startup, retry queue với dead-letter, không mất request khi DB update/publish lệch; dùng outbox enqueue từ complete upload.

## Phụ lục schema DTO/model

<a id="schema-apiresponse"></a>
### ApiResponse

Nguồn: [production/backend/src/Ticketing.Core/Models/Responses/ApiResponse.cs:8](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Core/Models/Responses/ApiResponse.cs:8). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `success` | `bool` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `data` | `T?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `errorCode` | `int?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `message` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `timestamp` | `DateTime` | không có required explicit; default `DateTime.UtcNow` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-completeuploadresponse"></a>
### CompleteUploadResponse

Nguồn: [production/backend/src/Modules/Ticketing.Media/Api/DTOs/MediaDtos.cs:109](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/DTOs/MediaDtos.cs:109). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `sessionId` | `Guid` | required | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `mediaId` | `Guid` | required | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `status` | `MediaStatus` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-directuploadrequest"></a>
### DirectUploadRequest

Nguồn: [production/backend/src/Modules/Ticketing.Media/Api/DTOs/MediaDtos.cs:6](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/DTOs/MediaDtos.cs:6). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `ownerModule` | `string` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `ownerEntityId` | `Guid?` | nullable | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `file` | `IFormFile` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-initchunkeduploadrequest"></a>
### InitChunkedUploadRequest

Nguồn: [production/backend/src/Modules/Ticketing.Media/Api/DTOs/MediaDtos.cs:22](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/DTOs/MediaDtos.cs:22). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `ownerModule` | `string` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `ownerEntityId` | `Guid?` | nullable | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `fileName` | `string` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `contentType` | `string` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `sizeBytes` | `long` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-initchunkeduploadresponse"></a>
### InitChunkedUploadResponse

Nguồn: [production/backend/src/Modules/Ticketing.Media/Api/DTOs/MediaDtos.cs:87](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/DTOs/MediaDtos.cs:87). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `sessionId` | `Guid` | required | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `mediaId` | `Guid` | required | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `chunkSizeBytes` | `long` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `totalParts` | `int` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `expiresAt` | `DateTime` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-mediaassetresponse"></a>
### MediaAssetResponse

Nguồn: [production/backend/src/Modules/Ticketing.Media/Api/DTOs/MediaDtos.cs:31](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/DTOs/MediaDtos.cs:31). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `id` | `Guid` | không có required explicit | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `ownerModule` | `string` | không có required explicit; default `null!` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `ownerEntityId` | `Guid?` | nullable | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `fileName` | `string` | không có required explicit; default `null!` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `contentType` | `string` | không có required explicit; default `null!` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `sizeBytes` | `long` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `kind` | `MediaKind` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `status` | `MediaStatus` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `storageProvider` | `string` | không có required explicit; default `null!` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `createdAt` | `DateTime` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `variants` | `List<MediaVariantResponse>` | không có required explicit; default `new()` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-pagedresult"></a>
### PagedResult

Nguồn: [production/backend/src/Ticketing.Core/Models/Paging/PagedResult.cs:6](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Core/Models/Paging/PagedResult.cs:6). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `items` | `IReadOnlyList<T>` | không có required explicit; default `Array.Empty<T>()` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `totalCount` | `long` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `pageNumber` | `int` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `pageSize` | `int` | không có required explicit | Mặc định20; giới hạn đích1..100. |

<a id="schema-uploadintentrequest"></a>
### UploadIntentRequest

Nguồn: [production/backend/src/Modules/Ticketing.Media/Api/DTOs/MediaDtos.cs:13](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/DTOs/MediaDtos.cs:13). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `ownerModule` | `string` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `ownerEntityId` | `Guid?` | nullable | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `fileName` | `string` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `contentType` | `string` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `sizeBytes` | `long` | không có required explicit | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-uploadintentresponse"></a>
### UploadIntentResponse

Nguồn: [production/backend/src/Modules/Ticketing.Media/Api/DTOs/MediaDtos.cs:79](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/DTOs/MediaDtos.cs:79). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `mediaId` | `Guid` | required | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `uploadUrl` | `string` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `expiresAt` | `DateTimeOffset` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `strategy` | `UploadStrategy` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-uploadedpartdto"></a>
### UploadedPartDto

Nguồn: [production/backend/src/Modules/Ticketing.Media/Api/DTOs/MediaDtos.cs:103](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/DTOs/MediaDtos.cs:103). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `partNumber` | `int` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `sizeBytes` | `long` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-videotranscoderequest"></a>
### VideoTranscodeRequest

Nguồn: [production/backend/src/Modules/Ticketing.Media/Infrastructure/RabbitMq/Messages/VideoTranscodeRequest.cs:7](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Infrastructure/RabbitMq/Messages/VideoTranscodeRequest.cs:7). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `mediaId` | `Guid` | required | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `storageKey` | `string` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `contentType` | `string` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `sizeBytes` | `long` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
