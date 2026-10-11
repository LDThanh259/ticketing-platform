# Bàn giao NEN_TANG-008 — Chuẩn hóa lỗi và correlation (bỏ nested IActionResult)

- Ngày: 2026-09-06
- Branch: `nen-tang-008-error-normalization` (base: `develop` @ `17cb731`)
- Task: NEN_TANG-008 — phase 1 (Nền tảng giao dịch)
- Trạng thái: **phần nested IActionResult đã sửa + regression test; CHƯA đóng go-live** — còn rà soát các envelope lỗi module khác trên snapshot hiện tại và contract tests pipeline thật ở staging.

## Tài liệu đã đọc (tái lập)

- `docs/00-tong-quan/bao-cao-ra-soat-tong-hop.md` (NEN_TANG-008), `docs/module-nen-tang/01..03`
- Mã nguồn: `Ticketing.Infrastructure/Middleware/ApiProblem.cs`, `Middleware/CorrelationIdMiddleware.cs`, controller các module Media/Notification (nested-wrap), `ApiResponse` envelope (success), test `LocalStorageSecurityTests` (pattern fake controller)

## Thiếu sót gốc đã xử lý

Một số controller trả lỗi dạng `NotFound(ApiProblem.Result(...))` — bọc `ContentResult` (vốn đã tự đặt status/content-type/body problem+json) bên trong `NotFoundObjectResult` → body trả ra là **JSON lồng của chính ContentResult** thay vì problem+json chuẩn.

Sửa 5 chỗ → trả thẳng `ApiProblem.Result(...)`:
- `Media/MediaController.Download` (404 khi asset không có).
- `Media/LargeMediaUploadController.UploadPart` (2×404: session không tồn tại / asset không tồn tại).
- `Notification/NotificationsController.CancelScheduled` (404) và `MarkAsRead` (NotFoundException).

Body sau sửa: `application/problem+json` với `type/title/status/code/message/correlationId/detail` — giữ nguyên HTTP status và code.

## Regression test mới

`production/tests/Modules/Ticketing.Media.Tests/Api/ErrorResponseContractTests.cs`
- Download asset không tồn tại → `ContentResult` 404, content-type problem+json, body không chứa marker nested (`"statusCode":`), JSON có `status`/`code`/`correlationId`.
- UploadPart session không tồn tại → `ContentResult` 404 (unwrap `.Result` vì gọi thẳng action, không qua MVC pipeline).

## Test command và kết quả

```text
$env:MSBUILDDISABLENODEREUSE='1'
dotnet build production/backend/src/Ticketing.Api/Ticketing.Api.csproj --no-restore -m:1 -nodeReuse:false
→ Build succeeded. 0 Warning(s) 0 Error(s)

dotnet test production/tests/Modules/Ticketing.Media.Tests/Ticketing.Media.Tests.csproj ... --filter "FullyQualifiedName~ErrorResponseContract"
→ Passed: 2, Failed: 0

dotnet test .../Ticketing.Media.Tests.csproj --no-build ...      (full suite)
→ Passed: 71, Failed: 0
```

## Rủi ro còn lại và cập nhật tiếp theo

- Điểm audit gốc (snapshot cũ) còn nhắc "envelope lỗi riêng ở Catalog/Map/Notification" — cần rà lại controller trên snapshot hiện tại; task này chỉ dứt điểm nhóm nested IActionResult (đã có bằng chứng).
- Contract tests pipeline thật cho 400/401/403/404/409/422/429/500 (ProblemDetailsContractTests hiện có một phần) — bổ sung/duy trì khi chạy staging smoke.
- Correlation: đã có `CorrelationIdMiddleware` + `traceId` trong problem payload; không đổi trong task này.
- Rollback: revert commit (5 file controller + 1 test + docs); không đổi schema.

## Cập nhật tài liệu kèm theo

- `docs/00-tong-quan/bao-cao-ra-soat-tong-hop.md`: dòng NEN_TANG-008.

## Đề xuất task kế tiếp

- Hết nhóm 3 task được xác nhận. Gợi ý tiếp theo: sang IDENTITY phase 2 (IDENTITY-042 MFA privileged) hoặc hoàn tất phase 1 còn lại (NEN_TANG-001 dev-only outbox, NEN_TANG-009/010, NEN_TANG-006 adoption caller) — xin xác nhận.
