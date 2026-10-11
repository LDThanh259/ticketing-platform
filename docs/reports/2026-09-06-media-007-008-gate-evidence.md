# Bàn giao MEDIA-007 / MEDIA-008 — evidence cổng bảo mật storage key

- Ngày: 2026-09-06
- Branch: `media-007-008-gate` (base: `develop` @ `2b9dc8f`, sau merge PR #5 media-007-008)
- Task: MEDIA-007 (ghi object theo storage key), MEDIA-008 (đọc object theo storage key) — phase 0 của [ke-hoach-trien-khai-toan-project.md](../00-tong-quan/ke-hoach-trien-khai-toan-project.md)
- Trạng thái: **code hoàn tất + Local security test pass; CHƯA đóng go-live** (thiếu evidence integration MinIO/PostgreSQL và smoke staging — theo đúng nguyên tắc điều hành, task chỉ "hoàn thành" khi có bằng chứng độc lập ở staging).

## Tài liệu đã đọc (để tái lập tra cứu)

- `docs/README.md`
- `docs/00-tong-quan/bao-cao-ra-soat-tong-hop.md` (MEDIA-007/008, snapshot audit gốc `ebf4254`)
- `docs/00-tong-quan/goi-viec.md` (WP-MEDIA-007/008)
- `docs/module-media/01-nghiep-vu.md`, `02-ky-thuat.md`, `03-trien-khai.md` (mục MEDIA-007/008)
- Mã nguồn: `production/backend/src/Modules/Ticketing.Media/` — `LocalStorageProvider.cs`, `LocalStorageUrlSigner.cs`, `MediaController.cs`, `MediaService.cs`, `MinioStorageProvider.cs`, `MediaModuleExtensions.cs`
- Test: `production/tests/Modules/Ticketing.Media.Tests/Infrastructure/LocalStorageSecurityTests.cs`, `LocalStorageProviderTests.cs`, `Fakes/TestFakes.cs`

## Phân tích

Điểm yếu ghi trong báo cáo tổng hợp (dựa snapshot cũ `ebf4254`) là "ResolvePath chỉ Path.Combine, key từ URL chưa kiểm tra canonical path". Ở `develop` hiện tại (sau commit mốc `8a44a94`) code đã có canonical-path + boundary + reparse-point, nhưng **vẫn chưa chặn encoded traversal**: `ResolvePath` chỉ kiểm tra segment literal (`.`/`..`), nên key như `%2e%2e%2f…`, `%252e%252e%252f…`, `..%5c…` không bị từ chối ở mức key (chỉ chệch thành 403/ghi sai object thay vì 400). Các test âm tính dạng encoded trong `LocalStorageSecurityTests` do đó chưa thể pass.

## Thay đổi production

File duy nhất: `production/backend/src/Modules/Ticketing.Media/Infrastructure/Storage/Local/LocalStorageProvider.cs`

- `ResolvePath()` tách thành các bước kiểm tra rõ ràng: key rỗng, độ dài ≤1024, `Path.IsPathRooted`, ký tự điều khiển/invalid (`\:%<>"|?*`), từng path component (rỗng, `.`, `..`, kết thúc bằng `.`/space).
- Bổ sung `ContainsTraversal()` chặn trước khi normalize:
  - literal `..` trong key;
  - encoded: `%2e%2e`, `%2e%2e%2f`, `%252e%252e` (double-encoded), `..%2f`, `..%5c`, `%2e%2e\`, overlong UTF-8 `%c0%ae`, `%e0%40%ae`;
  - backslash ở mọi vị trí.
- Giữ nguyên canonical containment (`Path.GetFullPath` + `StartsWith(boundary)`, so sánh theo OS) và duyệt ancestor `File.GetAttributes` để chặn `ReparsePoint` (symlink/junction) — không thoát storage root.
- Không đổi contract/hành vi với key hợp lệ (key do server sinh: `{module}/{yyyy}/{MM}/{guid}{ext}`, `.parts/{uploadId}/{part}.part`, hậu tố `*.thumb-200.png`).

Không có migration/SQL — task không đổi database.

## Test command và kết quả

Môi trường: Windows, .NET SDK 9.0.103. Trong sandbox phải tắt node reuse (compiler server dùng named pipe bị chặn):

```text
$env:MSBUILDDISABLENODEREUSE='1'

# 1) Build module Media
dotnet build production/backend/src/Modules/Ticketing.Media/Ticketing.Media.csproj --no-restore -m:1 -nodeReuse:false
→ Build succeeded. 0 Warning(s) 0 Error(s)

# 2) Toàn bộ test project Media (không rebuild lại vì vừa build)
dotnet test production/tests/Modules/Ticketing.Media.Tests/Ticketing.Media.Tests.csproj --no-build -m:1 -nodeReuse:false
→ Total tests: 69 — Passed: 69, Failed: 0, Skipped: 0
```

Ghi chú: chạy `dotnet test` cần quyền mở process cha của testhost (`SetParentProcessExitCallback`/`OpenProcess`); trong sandbox hẹp lệnh bị abort ("Access is denied") — đây là giới hạn môi trường chạy, không phải lỗi sản phẩm.

## Negative cases đã được kiểm chứng (trích từ 69 test pass)

`LocalStorageSecurityTests.InvalidKeys_CannotReadWriteDeleteOrSign` — từng key sau bị từ chối (ValidationException) ở cả Save/Get/Delete/sign:

`../outside.txt`, `../media-backup/outside.txt`, `a/../../outside.txt`, `%2e%2e%2foutside.txt`, `%252e%252e%252foutside.txt`, `..%5coutside.txt`, `..\outside.txt`, `folder\file.txt`, `/etc/passwd`, `C:\Windows\win.ini`, `C:/Windows/win.ini`, `C:relative.txt`, `\\server\share\file`, `a//file`, `a/./file`, `a/.. /file`, `a/file:stream`, `""`.

Khác:
- `PrefixCollision_DoesNotTouchExistingSiblingFile` — key prefix giống thư mục ngoài root không chạm file hàng xóm.
- `SymlinkDirectory_CannotReadOrWriteOutsideRoot` — junction Windows không đọc/ghi được ra ngoài root.
- `Upload_DenialsAreSanitized_AndNeverWrite` — missing/anonymous/other-owner/tampered-key/tampered-token/expired/wrong-method/wrong-purpose/missing-asset/deleted/ready/traversal → đúng mã 401/403/404/400; body lỗi không lộ key, path, "Exception".
- `Download_DenialsAreSanitized` — missing-asset/missing-object/other-owner/anonymous/pending/wrong-purpose → 404/403/401.
- `UploadIntent_ProducesUsableSignedUrl_AndOwnerCanDownload` + `HttpRouting_PreservesSignedKey_AndRejectsUnsignedOrEncodedTraversal` — chạy HTTP thật (Kestrel) qua controller: PUT signed → 200; PUT unsigned → 401; PUT `%2e%2e%2foutside` kèm token → 400; GET signed download → 200 `application/octet-stream`.
- `AnonymousCannotMintUploadUrl`, `MultipartIdentifierCannotEscapeRoot`, `ConfiguredRootIsCanonicalized_AndUploadRetryRemainsWithinRoot`.

## Request/response mẫu (từ log HTTP thật khi chạy test)

```
PUT /api/media/internal-upload/catalog/2026/09/document.pdf?token=<signed>
→ 200 application/json; charset=utf-8 (ApiResponse<bool> true)

PUT /api/media/internal-upload/catalog/2026/09/document.pdf            (không token)
→ 401 application/problem+json

PUT /api/media/internal-upload/%2e%2e%2foutside?token=<signed-cho-key-khac>
→ 400 application/problem+json

GET /api/media/internal-download/catalog/2026/09/document.pdf?token=<signed>
→ 200 application/octet-stream (3 bytes, đúng dữ liệu upload)
```

## Rủi ro còn lại và rollback

- Rủi ro: parity MinIO chưa có integration test với server thật (Minio delegate phần chunked/path qua LocalStorageProvider nên hưởng chung lớp chặn, nhưng cần bằng chứng end-to-end); DataProtection key ring phải được persist/share giữa các instance, nếu không signed URL đổi sau restart (điểm chung cho cả cụm, cần cấu hình ops, không phải bug code riêng task này).
- Rollback: revert commit này (chỉ 1 file production + docs); không đụng dữ liệu/object media (task không có migration, không thay đổi storage layout).

## Cập nhật tài liệu kèm theo

- `docs/00-tong-quan/bao-cao-ra-soat-tong-hop.md`: cập nhật 2 dòng MEDIA-007/008 — trạng thái code siết lại + bằng chứng, việc tiếp theo còn lại.
- `docs/00-tong-quan/ke-hoach-trien-khai-toan-project.md`: cập nhật mục "Chi tiết cổng MEDIA-007/008" với trạng thái 2026-09-06 và bằng chứng.

## Đề xuất task kế tiếp

Sau khi có môi trường staging: chạy integration MinIO + smoke staging cho MEDIA-007/008 rồi đóng phase 0; song song bắt đầu phase 1 — NEN_TANG-006/007 (outbox claim lease + dispatch multi-consumer), NEN_TANG-005 (CrossModuleUnitOfWork completed state), VAN_HANH-002 (đưa BookingDbContext vào migration job).
