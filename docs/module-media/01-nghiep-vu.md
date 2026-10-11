# Media — nghiệp vụ

> Phạm vi: chỉ đối chiếu mã nguồn trong `production/` tại commit `ebf425424117de0351df03be4ae81bc877f469ce`. Tài liệu ngoài production chỉ là nguồn yêu cầu hoặc lịch sử. Không có build/test/runtime được chạy trong đợt audit tĩnh này.

## Mục tiêu và ranh giới

**Actor:** Người tải tài sản, ban tổ chức và quản trị viên

**Mục tiêu:** Lưu, xác minh và phân phối ảnh/tệp/video phục vụ nội dung.

**Phụ thuộc:** Identity, storage Local/MinIO, RabbitMQ, Infrastructure outbox; Catalog/MapDefinition tham chiếu Media.

**Rủi ro chi phối:** Cần staging parity cho storage/RabbitMQ/ffmpeg, rollback drill và evidence runtime cho URL expiry/cross-user/DataProtection production.

**Kết luận production-ready:** Chưa. Code local đã có cleanup vật lý, transcode ffmpeg có timeout, retry queue hữu hạn có DLQ cuối và MinIO native multipart, nhưng phải đóng các gate trong tài liệu triển khai và gắn bằng chứng runtime staging trước go-live.

## Danh mục chức năng

| ID | Chức năng | Ưu tiên | Trạng thái nguồn |
|---|---|---:|---|
| [MEDIA-001](#MEDIA-001) | Upload trực tiếp | P0 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [MEDIA-002](#MEDIA-002) | Tạo yêu cầu upload có URL | P0 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [MEDIA-003](#MEDIA-003) | Xác nhận object đã upload | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [MEDIA-004](#MEDIA-004) | Xem chi tiết asset | P0 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [MEDIA-005](#MEDIA-005) | Tải asset | P0 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [MEDIA-006](#MEDIA-006) | Xóa asset | P0 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [MEDIA-007](#MEDIA-007) | Ghi object theo storage key | P0 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [MEDIA-008](#MEDIA-008) | Đọc object theo storage key | P0 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [MEDIA-009](#MEDIA-009) | Khởi tạo upload chia phần | P0 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [MEDIA-010](#MEDIA-010) | Gửi một phần upload | P0 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [MEDIA-011](#MEDIA-011) | Liệt kê phần để tiếp tục upload | P0 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [MEDIA-012](#MEDIA-012) | Hoàn tất upload chia phần | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [MEDIA-013](#MEDIA-013) | Hủy upload chia phần | P0 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [MEDIA-014](#MEDIA-014) | Liệt kê asset | P0 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [MEDIA-015](#MEDIA-015) | Transcode video và thumbnail | P1 | TRIỂN KHAI LOCAL/CẦN RUNTIME EVIDENCE |
| [MEDIA-016](#MEDIA-016) | Dọn phiên upload hết hạn | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [MEDIA-017](#MEDIA-017) | Worker video RabbitMQ | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |

<a id="MEDIA-001"></a>
## MEDIA-001 — Upload trực tiếp

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người tải tài sản, ban tổ chức và quản trị viên, tôi cần upload trực tiếp để lưu, xác minh và phân phối ảnh/tệp/video phục vụ nội dung.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Validate MIME/size.
2. Tạo storage key/asset.
3. Save binary.
4. Sniff MIME (hiện sau khi save).
5. Tạo thumbnail nếu ảnh.
6. MarkReady và lưu metadata.

**Ngoại lệ và quy tắc**

- multipart file bắt buộc, size1..10MiB ở endpoint; allowlist ảnhjpeg/png/webp,PDF,videoMP4/QuickTime/WebM; quota tổng từ Media options.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Mã/nhãn xuất hiện trong nguồn liên quan: `URL`.
- Controller/service chưa áp ownership thống nhất; tài nguyên có thể được đọc/sửa qua ID hoặc key mà không đối chiếu chủ sở hữu.

**Dữ liệu vào**

Body/query model: [DirectUploadRequest](02-ky-thuat.md#schema-directuploadrequest)

**Dữ liệu ra**

Thành công trả envelope chứa [MediaAssetResponse](02-ky-thuat.md#schema-mediaassetresponse), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [MediaController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/Controllers/MediaController.cs:39) — `public async Task<ActionResult<ApiResponse<MediaAssetResponse>>> UploadDirect( [FromForm] DirectUploadRequest request)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="MEDIA-002"></a>
## MEDIA-002 — Tạo yêu cầu upload có URL

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người tải tài sản, ban tổ chức và quản trị viên, tôi cần tạo yêu cầu upload có url để lưu, xác minh và phân phối ảnh/tệp/video phục vụ nội dung.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Validate MIME/size.
2. BuildStorageKey.
3. Lấy presigned URL/fallback local.
4. Lưu asset Pending.
5. Trả mediaId/uploadUrl/expiresAt.

**Ngoại lệ và quy tắc**

- Size phải dương và<=MaxFileSize; URL TTL mặc định15phút; local fallback hiện không phải URL có chữ ký.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Controller/service chưa áp ownership thống nhất; tài nguyên có thể được đọc/sửa qua ID hoặc key mà không đối chiếu chủ sở hữu.

**Dữ liệu vào**

Body/query model: [UploadIntentRequest](02-ky-thuat.md#schema-uploadintentrequest)

**Dữ liệu ra**

Thành công trả envelope chứa [UploadIntentResponse](02-ky-thuat.md#schema-uploadintentresponse), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [MediaController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/Controllers/MediaController.cs:67) — `public async Task<ActionResult<ApiResponse<UploadIntentResponse>>> CreateUploadIntent( [FromBody] UploadIntentRequest request)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="MEDIA-003"></a>
## MEDIA-003 — Xác nhận object đã upload

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người tải tài sản, ban tổ chức và quản trị viên, tôi cần xác nhận object đã upload để lưu, xác minh và phân phối ảnh/tệp/video phục vụ nội dung.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Lấy asset.
2. Đọc object.
3. Tạo thumbnail nếu ảnh.
4. MarkReady.
5. Save metadata.

**Ngoại lệ và quy tắc**

- Chỉ owner được confirm, object phải đúng size/MIME/checksum trước Ready; đây là yêu cầu đích bổ sung so với code hiện tại.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Comment nêu size/checksum nhưng code chỉ GetAsync rồi MarkReady; chưa xác minh byte thực hoặc MIME ở nhánh presigned.

**Dữ liệu vào**

Route: id: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

Thành công trả envelope chứa [MediaAssetResponse](02-ky-thuat.md#schema-mediaassetresponse), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [MediaController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/Controllers/MediaController.cs:93) — `public async Task<ActionResult<ApiResponse<MediaAssetResponse>>> ConfirmPresigned(Guid id)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="MEDIA-004"></a>
## MEDIA-004 — Xem chi tiết asset

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người tải tài sản, ban tổ chức và quản trị viên, tôi cần xem chi tiết asset để lưu, xác minh và phân phối ảnh/tệp/video phục vụ nội dung.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Actor yêu cầu xem chi tiết asset với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua _mediaService.GetAssetAsync, MediaAssetResponse.From; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

**Ngoại lệ và quy tắc**

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 404 khi tài nguyên không tồn tại hoặc không thuộc phạm vi actor.
- Mã/nhãn xuất hiện trong nguồn liên quan: `URL`.
- Controller/service chưa áp ownership thống nhất; tài nguyên có thể được đọc/sửa qua ID hoặc key mà không đối chiếu chủ sở hữu.

**Dữ liệu vào**

Route: id: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

Thành công trả envelope chứa [MediaAssetResponse](02-ky-thuat.md#schema-mediaassetresponse), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [MediaController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/Controllers/MediaController.cs:103) — `public async Task<ActionResult<ApiResponse<MediaAssetResponse>>> Get(Guid id)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="MEDIA-005"></a>
## MEDIA-005 — Tải asset

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người tải tài sản, ban tổ chức và quản trị viên, tôi cần tải asset để lưu, xác minh và phân phối ảnh/tệp/video phục vụ nội dung.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Actor yêu cầu tải asset với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua _mediaService.OpenAssetStreamAsync, ApiProblem.Result, _mediaService.GetAssetAsync; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

**Ngoại lệ và quy tắc**

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 404 khi tài nguyên không tồn tại hoặc không thuộc phạm vi actor.
- Controller/service chưa áp ownership thống nhất; tài nguyên có thể được đọc/sửa qua ID hoặc key mà không đối chiếu chủ sở hữu.

**Dữ liệu vào**

Route: id: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [MediaController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/Controllers/MediaController.cs:119) — `public async Task<ActionResult> Download(Guid id)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="MEDIA-006"></a>
## MEDIA-006 — Xóa asset

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người tải tài sản, ban tổ chức và quản trị viên, tôi cần xóa asset để lưu, xác minh và phân phối ảnh/tệp/video phục vụ nội dung.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Actor gửi yêu cầu xóa asset cùng dữ liệu bắt buộc.
2. Máy chủ xác minh phiên/quyền và validate schema trước khi thay đổi dữ liệu.
3. Thực hiện _mediaService.DeleteAsync, theo quy tắc chức năng ở dưới.
4. Lưu thay đổi; chỉ xác nhận thành công sau khi trạng thái cần lưu đã hoàn tất, ghi audit cho thao tác đặc quyền.

**Ngoại lệ và quy tắc**

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Mã/nhãn xuất hiện trong nguồn liên quan: `URL`.
- Controller/service chưa áp ownership thống nhất; tài nguyên có thể được đọc/sửa qua ID hoặc key mà không đối chiếu chủ sở hữu.

**Dữ liệu vào**

Route: id: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

Thành công trả envelope chứa [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [MediaController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/Controllers/MediaController.cs:135) — `public async Task<ActionResult<ApiResponse<bool>>> Delete(Guid id)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="MEDIA-007"></a>
## MEDIA-007 — Ghi object theo storage key

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người tải tài sản, ban tổ chức và quản trị viên, tôi cần ghi object theo storage key để lưu, xác minh và phân phối ảnh/tệp/video phục vụ nội dung.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Actor gửi yêu cầu ghi object theo storage key cùng dữ liệu bắt buộc.
2. Máy chủ xác minh phiên/quyền và validate schema trước khi thay đổi dữ liệu.
3. Thực hiện _storageProvider.SaveAsync, theo quy tắc chức năng ở dưới.
4. Lưu thay đổi; chỉ xác nhận thành công sau khi trạng thái cần lưu đã hoàn tất, ghi audit cho thao tác đặc quyền.

**Ngoại lệ và quy tắc**

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- LocalStorageProvider.ResolvePath chỉ Path.Combine; key từ URL chưa được kiểm tra canonical path nằm dưới storage root. URL nội bộ cũng chưa ký hạn dùng.

**Dữ liệu vào**

Route: **key: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [MediaController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/Controllers/MediaController.cs:147) — `public async Task<ActionResult> InternalUpload(string key)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="MEDIA-008"></a>
## MEDIA-008 — Đọc object theo storage key

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người tải tài sản, ban tổ chức và quản trị viên, tôi cần đọc object theo storage key để lưu, xác minh và phân phối ảnh/tệp/video phục vụ nội dung.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Actor yêu cầu đọc object theo storage key với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua _storageProvider.GetAsync; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

**Ngoại lệ và quy tắc**

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- LocalStorageProvider.ResolvePath chỉ Path.Combine; key từ URL chưa được kiểm tra canonical path nằm dưới storage root. URL nội bộ cũng chưa ký hạn dùng.

**Dữ liệu vào**

Route: **key: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [MediaController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/Controllers/MediaController.cs:158) — `public async Task<ActionResult> InternalDownload(string key)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="MEDIA-009"></a>
## MEDIA-009 — Khởi tạo upload chia phần

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người tải tài sản, ban tổ chức và quản trị viên, tôi cần khởi tạo upload chia phần để lưu, xác minh và phân phối ảnh/tệp/video phục vụ nội dung.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Validate MIME/size và ngưỡng.
2. Storage initiate multipart.
3. Tính totalParts/expiry.
4. Lưu asset.
5. Lưu upload session.
6. Trả session/media/chunk metadata.

**Ngoại lệ và quy tắc**

- Size>PresignedSingleMaxBytes mặc định100MiB; max5GiB; chunk8MiB; session24giờ; partCount=ceil(size/chunk).
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Controller/service chưa áp ownership thống nhất; tài nguyên có thể được đọc/sửa qua ID hoặc key mà không đối chiếu chủ sở hữu.

**Dữ liệu vào**

Body/query model: [InitChunkedUploadRequest](02-ky-thuat.md#schema-initchunkeduploadrequest)

**Dữ liệu ra**

Thành công trả envelope chứa [InitChunkedUploadResponse](02-ky-thuat.md#schema-initchunkeduploadresponse), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [LargeMediaUploadController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/Controllers/LargeMediaUploadController.cs:38) — `public async Task<ActionResult<ApiResponse<InitChunkedUploadResponse>>> InitChunked( [FromBody] InitChunkedUploadRequest request)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="MEDIA-010"></a>
## MEDIA-010 — Gửi một phần upload

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người tải tài sản, ban tổ chức và quản trị viên, tôi cần gửi một phần upload để lưu, xác minh và phân phối ảnh/tệp/video phục vụ nội dung.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Lấy session.
2. Lấy asset.
3. Ghi raw Request.Body vào part storage.
4. Ghi MediaUploadPart gồm ETag/size.
5. Trả partNumber/size.

**Ngoại lệ và quy tắc**

- Đích: partNumber1..TotalParts, sessionInProgress chưa hết hạn, đúng owner; payload tối đa100MiB ở controller nhưng cần giới hạn theo8MiB/session.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- 404 khi tài nguyên không tồn tại hoặc không thuộc phạm vi actor.
- UploadPart ghi trực tiếp storage và AddPartAsync, bỏ qua validate range trong GetPartUploadUrlAsync; chưa kiểm tra expiry/ownership/độ dài part.

**Dữ liệu vào**

Route: sessionId: uuid/string theo route constraint; partNumber: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

Thành công trả envelope chứa [UploadedPartDto](02-ky-thuat.md#schema-uploadedpartdto), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [LargeMediaUploadController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/Controllers/LargeMediaUploadController.cs:66) — `public async Task<ActionResult<ApiResponse<UploadedPartDto>>> UploadPart( Guid sessionId, int partNumber)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="MEDIA-011"></a>
## MEDIA-011 — Liệt kê phần để tiếp tục upload

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người tải tài sản, ban tổ chức và quản trị viên, tôi cần liệt kê phần để tiếp tục upload để lưu, xác minh và phân phối ảnh/tệp/video phục vụ nội dung.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Tải parts theo session.
2. Map partNumber/sizeBytes.
3. Trả danh sách.

**Ngoại lệ và quy tắc**

- Chỉ trả các part của session thuộc actor; dùng để resume, không chứng minh upload đã Complete.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Controller/service chưa áp ownership thống nhất; tài nguyên có thể được đọc/sửa qua ID hoặc key mà không đối chiếu chủ sở hữu.

**Dữ liệu vào**

Route: sessionId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

Thành công trả envelope chứa [UploadedPartDto](02-ky-thuat.md#schema-uploadedpartdto), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [LargeMediaUploadController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/Controllers/LargeMediaUploadController.cs:103) — `public async Task<ActionResult<ApiResponse<List<UploadedPartDto>>>> ListParts(Guid sessionId)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="MEDIA-012"></a>
## MEDIA-012 — Hoàn tất upload chia phần

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người tải tài sản, ban tổ chức và quản trị viên, tôi cần hoàn tất upload chia phần để lưu, xác minh và phân phối ảnh/tệp/video phục vụ nội dung.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Tải session/state.
2. Tải asset và parts có thứ tự.
3. CompleteMultipartUploadAsync.
4. Video publish transcode request hoặc nonvideo Ready.
5. Update asset/session.
6. Trả trạng thái thực.

**Ngoại lệ và quy tắc**

- Completed replay trả session cũ; Aborted/Expired conflict; video Uploaded cần worker, không phải Ready ngay.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Response đặt Ready cố định dù video mới MarkUploaded; CompleteChunkedUploadAsync chưa kiểm tra đủ tổng parts và kích thước/checksum.

**Dữ liệu vào**

Route: sessionId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

Thành công trả envelope chứa [CompleteUploadResponse](02-ky-thuat.md#schema-completeuploadresponse), [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [LargeMediaUploadController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/Controllers/LargeMediaUploadController.cs:118) — `public async Task<ActionResult<ApiResponse<CompleteUploadResponse>>> Complete(Guid sessionId)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="MEDIA-013"></a>
## MEDIA-013 — Hủy upload chia phần

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người tải tài sản, ban tổ chức và quản trị viên, tôi cần hủy upload chia phần để lưu, xác minh và phân phối ảnh/tệp/video phục vụ nội dung.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Tải session.
2. Nếu terminal tương thích trả.
3. Abort storage multipart.
4. MarkAborted và save.

**Ngoại lệ và quy tắc**

- Completed/Aborted là no-op; các session khác abort multipart rồi MarkAborted; cần đồng bộ với cleanup/complete.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Controller/service chưa áp ownership thống nhất; tài nguyên có thể được đọc/sửa qua ID hoặc key mà không đối chiếu chủ sở hữu.

**Dữ liệu vào**

Route: sessionId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

Thành công trả envelope chứa [ApiResponse](02-ky-thuat.md#schema-apiresponse); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [LargeMediaUploadController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/Controllers/LargeMediaUploadController.cs:133) — `public async Task<ActionResult<ApiResponse<bool>>> Abort(Guid sessionId)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="MEDIA-014"></a>
## MEDIA-014 — Liệt kê asset

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người tải tài sản, ban tổ chức và quản trị viên, tôi cần liệt kê asset để lưu, xác minh và phân phối ảnh/tệp/video phục vụ nội dung.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Actor yêu cầu liệt kê asset với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua _mediaRepository.GetAllAsync, Items.Select; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

**Ngoại lệ và quy tắc**

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Controller/service chưa áp ownership thống nhất; tài nguyên có thể được đọc/sửa qua ID hoặc key mà không đối chiếu chủ sở hữu.

**Dữ liệu vào**

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

Thành công trả envelope chứa [MediaAssetResponse](02-ky-thuat.md#schema-mediaassetresponse), [ApiResponse](02-ky-thuat.md#schema-apiresponse), [PagedResult](02-ky-thuat.md#schema-pagedresult); HTTP status theo controller.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AdminMediaController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Api/Controllers/AdminMediaController.cs:28) — `public async Task<ActionResult<ApiResponse<PagedResult<MediaAssetResponse>>>> List( [FromQuery] int page = 1, [FromQuery] int size = 20, [FromQuery] string? module = null, [FromQuery] string? status = null)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="MEDIA-015"></a>
## MEDIA-015 — Transcode video và thumbnail

**Trạng thái:** [TRIỂN KHAI LOCAL/CẦN RUNTIME EVIDENCE].

**User story.** Với vai trò người tải tài sản, ban tổ chức và quản trị viên, tôi cần transcode video và thumbnail để lưu, xác minh và phân phối ảnh/tệp/video phục vụ nội dung.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Đọc asset Uploaded.
2. Chạy transcode có timeout/quota.
3. Lưu biến thể720p và thumbnail.
4. Verify tệp output.
5. Asset Ready và media.ready outbox atomic.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Worker gọi `ffmpeg` để tạo biến thể 720p và thumbnail; nếu `ffmpeg` lỗi/không tồn tại thì job fail để RabbitMQ retry, không đánh dấu Ready giả.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý local qua `MediaTranscodeService` và `VideoTranscodeWorker`; trạng thái chưa production-ready cho tới khi có evidence runtime với ffmpeg/RabbitMQ/staging. Nguồn chính: [MediaTranscodeService.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Infrastructure/Workers/MediaTranscodeService.cs:30) — `Task TranscodeAsync(VideoTranscodeRequest request, CancellationToken ct = default)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="MEDIA-016"></a>
## MEDIA-016 — Dọn phiên upload hết hạn

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người tải tài sản, ban tổ chức và quản trị viên, tôi cần dọn phiên upload hết hạn để lưu, xác minh và phân phối ảnh/tệp/video phục vụ nội dung.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Quét session InProgress hết hạn.
2. Abort parts storage.
3. Mark Expired.
4. Lưu; lỗi riêng session không chặn batch khác.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Cleanup có nhưng chưa có atomic claim với Complete/Abort trên nhiều replica.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [UploadSessionCleanupWorker.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Infrastructure/Workers/UploadSessionCleanupWorker.cs:45) — `private async Task CleanupAsync(CancellationToken cancellationToken)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="MEDIA-017"></a>
## MEDIA-017 — Worker video RabbitMQ

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò người tải tài sản, ban tổ chức và quản trị viên, tôi cần worker video rabbitmq để lưu, xác minh và phân phối ảnh/tệp/video phục vụ nội dung.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Nhận video request.
2. Resolve scoped transcode service.
3. Xử lý idempotent theo mediaId/version.
4. ACK sau kết quả bền vững.
5. Retry/DLQ nếu lỗi.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Worker return nếu broker unavailable khi khởi động; nack không requeue và chưa có DLX explicit.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [VideoTranscodeWorker.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Infrastructure/Workers/VideoTranscodeWorker.cs:80) — `private async Task HandleMessageAsync( IChannel channel, BasicDeliverEventArgs ea, CancellationToken cancellationToken)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.
