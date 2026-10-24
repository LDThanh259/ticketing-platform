# Báo cáo audit nền tảng ticketing

Ngày: 2026-10-24  
Commit được rà: 8275c68  
Phạm vi: toàn bộ repo ở trạng thái hiện tại; chỉ đọc source/tài liệu/cấu hình; không chạy migration hoặc gọi provider thật. File này là artifact được yêu cầu.

## Bước 0 — Bản đồ hệ thống

Ticketing Platform là modular monolith ASP.NET Core .NET 10, có API/BFF và worker phát hành vé riêng. Frontend là React 18 + TypeScript + Vite. Android scanner là Java WebView mở route /scanner. PostgreSQL giữ trạng thái chuẩn cho booking, payment, ticket và admission; có 11 DbContext dùng chung database/UoW. Outbox chạy trong API; RabbitMQ được dùng cho transcode video và một số worker.

```mermaid
flowchart LR
  buyer[Buyer] --> web[React frontend]
  org[Organizer / Admin] --> web
  staff[Admission staff] --> android[Android WebView /scanner]
  web --> api[.NET API / BFF]
  android --> api
  api --> identity[Identity / OpenIddict / RBAC]
  api --> catalog[Catalog + MapDefinition]
  catalog --> inventory[Inventory]
  web --> booking[Booking: hold / quote / order]
  booking <--> inventory
  booking --> payment[Payment]
  payment --> providers[PayPal / VNPAY khi cấu hình bật]
  payment --> ticketing[Ticketing]
  ticketing --> admission[Admission: QR / check-in]
  api --> pg[(PostgreSQL: 11 contexts)]
  api --> outbox[Outbox / Inbox]
  api --> rabbit[RabbitMQ]
  rabbit --> media[Media video worker]
  ticketing --> notification[Notification]
```

Luồng mua: organizer tạo event/show/ticket type/map → Catalog publish → Inventory tạo ghế/bucket → buyer giữ chỗ 15 phút → Booking chốt giá, phí, consent và order → Payment xác minh webhook/capture → inventory được bán và ticket phát hành → Notification gửi thông báo → staff quét QR tại gate. Hủy event, hoàn tiền, payout, đối soát và check-in là các luồng vận hành liên quan.

| Module / surface | Vai trò hiện tại |
|---|---|
| Identity | Tài khoản, xác nhận email, reset mật khẩu, MFA, OpenIddict/BFF session, organization membership và RBAC. |
| Catalog | Venue, event, show, ticket type, review/publish và lịch bán. |
| MapDefinition | Geometry, revision và map snapshot bất biến. |
| Inventory | Ghế reserved, GA bucket, hold, release và kiểm soát cạnh tranh. |
| Booking | Quote/hold/order, server pricing, fee và buyer consent; hiện yêu cầu đăng nhập. |
| Payment | PayPal, VNPAY có điều kiện bật, verified settlement, refund exception và reconciliation. |
| Ticketing | Phát vé từ paid order, wallet, QR ES256 và revoke. |
| Admission | Gate/assignment, online check-in, offline bundle và sync. |
| Media | Direct/presigned/chunked upload, ảnh và video transcode. Có vấn đề video ở F-01. |
| Notification | Email, push, in-app/SignalR, template/config và preference. |
| Organizer/Admin | Review event, fee policy, payment review, payout state, báo cáo và quản lý tổ chức. |
| Android scanner | WebView shell; business logic và offline queue nằm trong frontend/backend. |
| Core/Infrastructure | Cross-module UoW, outbox/inbox, audit, cache, rate limiting và telemetry. |

Đối chiếu: `docs/00-tong-quan/kien-truc-tong-the.md:11-17, 19-39, 58-72, 76-90`. Tài liệu này tự giới hạn là rà source/config tĩnh, không chứng minh runtime hay production-ready.

## Kết luận nhanh

- Luồng hold → order → verified payment → ticket issue → check-in đã có implementation và test, có transaction/idempotency/locking.
- Video processing không hoàn tất trên các đường upload direct/presigned; đường chunked cần ffmpeg nhưng image Docker mặc định không đóng gói executable này.
- Frontend CI hiện không xanh: Vitest có 28 test fail; lint fail; typecheck pass.
- Guest checkout được quyết định bật/tắt theo platform/event nhưng booking API hiện yêu cầu authorization cho toàn group.
- Provider/currency production chưa khớp mặc định code; chưa có cấu hình production/runtime evidence trong repo để kết luận checkout sẽ chạy.
- Partial refund, refund sau check-in, inventory reopen, pilot/SLO và phạm vi go-live offline vẫn còn mở.
- Timestamp client và revoke sau bundle là giới hạn offline được owner chấp nhận; cần giữ trong readiness/runbook.
- Lỗi allocation ghế từng ghi P1 đã được sửa bằng migration ngày 2026-10-21; tài liệu remediation chưa cập nhật.

## Quy ước mức độ

- P1: lỗi làm hỏng luồng được công bố hoặc chặn gate release.
- P2: thiếu tính năng/rủi ro cần quyết định hoặc xử lý trước khi mở phạm vi tương ứng.
- P3: tài liệu, kiểm thử hoặc khả năng tương thích cần dọn.
- “Đã xác nhận” là đường đi có trong source hiện tại. “Có điều kiện” phụ thuộc config/môi trường. “Thiếu” là chưa có đường thực thi. “Chưa chốt” là backlog chưa ghi quyết định cuối.

## Phát hiện

### F-01 — Video processing không hoàn tất trên các upload path

**Mức độ:** P1 cho feature video. **Loại:** lỗi chức năng xác nhận. **Độ chắc chắn:** cao từ source.

Direct upload và presigned upload chấp nhận content type video nhưng chỉ tạo thumbnail khi kind là Image, sau đó gọi MarkReady. Hai nhánh này không enqueue transcode. Queue chỉ được publish từ CompleteChunkedUploadAsync. Vì vậy video direct/presigned (README mô tả đến 100 MB) được báo Ready mà thiếu biến thể 720p/thumbnail.

Nhánh chunked có enqueue worker, nhưng `production/backend/src/Modules/Ticketing.Media/Infrastructure/Workers/MediaTranscodeService.cs` chạy executable theo FfmpegPath mặc định “ffmpeg”. `production/backend/Dockerfile` runtime dùng ASP.NET image và chỉ apt-install curl, không cài/copy ffmpeg. Với image mặc định, chunked transcode không khởi động được; worker retry rồi đưa message sang DLQ. README media mô tả cả upload dưới 100 MB và video transcode.

**Bằng chứng:** `production/backend/src/Modules/Ticketing.Media/Application/Services/MediaService.cs:64-116` (chỉ ảnh được xử lý, rồi Ready); `production/backend/src/Modules/Ticketing.Media/Application/Services/MediaService.cs:119-185` (presigned confirm đánh dấu Ready); `production/backend/src/Modules/Ticketing.Media/Application/Services/MediaService.cs:411-428` (video queue chỉ ở chunked); `production/backend/src/Modules/Ticketing.Media/Application/Services/MediaService.cs:524-530, 637-641` (video content type hợp lệ); `production/backend/src/Modules/Ticketing.Media/Options/MediaModuleOptions.cs:69-73`; `production/backend/src/Modules/Ticketing.Media/Infrastructure/Workers/MediaTranscodeService.cs:117-145`; `production/backend/src/Modules/Ticketing.Media/MediaModuleExtensions.cs:98`; `production/backend/src/Modules/Ticketing.Media/Infrastructure/Workers/VideoTranscodeWorker.cs:136-148`; `production/backend/Dockerfile:61-72`; `production/backend/src/Modules/Ticketing.Media/README.md:3, 69`.

**Kịch bản / tác động:** upload video direct/presigned hoàn tất mà không qua encoder. Upload chunked trên image mặc định lỗi khi Process.Start tìm ffmpeg; sau MaxAttempts job vào DLQ và asset không có biến thể. Asset có thể báo Ready dù thiếu rendition.

**Khuyến nghị:** dùng pipeline finalize/post-processing chung cho cả ba chiến lược; video chỉ chuyển Ready sau khi worker hoàn tất. Đóng gói ffmpeg trong API image hoặc tạo worker image riêng có ffmpeg. Thêm test direct, presigned, chunked và smoke test đúng image runtime. Có test chunked publish (`production/tests/Modules/Ticketing.Media.Tests/Services/MediaServiceTests.cs:551`) và ffmpeg unavailable không đánh dấu Ready (`production/tests/Modules/Ticketing.Media.Tests/Services/MediaServiceTests.cs:619`), nhưng chưa thấy regression test direct/presigned video.

### F-02 — Frontend CI fail vì test suite đỏ và rule lint không được cài

**Mức độ:** P1 cho gate frontend/CI. **Loại:** lỗi kiểm chứng xác nhận; một phần có dấu hiệu test/source drift. **Độ chắc chắn:** đã tái hiện.

npm test cho kết quả 28 failed, 435 passed trên 463 test; 8 file test fail. Một số assertion kỳ vọng UI cũ: “Public header” ở `production/frontend/src/App.test.tsx:159` trong khi `production/frontend/src/App.tsx:68-81` dùng auth-site-header cho /auth; `production/frontend/src/catalog/CatalogPage.test.tsx:58` tìm button “Trang sau” trong khi `production/frontend/src/catalog/CatalogPage.tsx:137-145` dùng IntersectionObserver để tự tải trang. `production/frontend/src/admin/roles/RolesPage.test.tsx` còn lỗi render vì thiếu AuthProvider. Chưa phân định hết các lỗi là regression hay stale test, nhưng lệnh CI hiện thoát lỗi.

npm run lint fail tại `production/frontend/src/auth/TwoFactorSetupPage.tsx:55` vì directive disable tham chiếu react-hooks/exhaustive-deps nhưng ESLint báo rule không được tìm thấy. `production/frontend/package.json:39-57` không khai báo eslint-plugin-react-hooks. CI chạy npm test, lint, typecheck và check:api tại `.github/workflows/ci.yml:283-292`. npm run typecheck pass.

**Tác động:** frontend-checks không thể pass ở trạng thái hiện tại; test gate chưa phân biệt được regression với test fixture/assertion lỗi.

**Khuyến nghị:** phân loại 28 fail theo behavior được duyệt; cập nhật assertion hoặc sửa behavior sau khi xác nhận intent. Cài/đăng ký đúng hooks plugin hoặc sửa directive nhưng vẫn giữ kiểm tra dependencies. Chạy lại toàn bộ frontend checks trên clean CI.

### F-03 — Guest checkout toggle chưa có trong booking API

**Mức độ:** P2. **Loại:** feature gap. **Độ chắc chắn:** cao về route hiện tại; default còn mở.

PD-001 ghi guest checkout phải bật/tắt theo platform/event policy (`docs/product/decision-backlog.md:19`). `production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs:25, 38` đặt RequireAuthorization trên toàn bộ /api/booking group. Hold/order vì thế cần actor đã đăng nhập. Backlog còn hỏi guest bật mặc định hay organizer opt-in và xác minh email/OTP bằng cách nào (`docs/product/decision-backlog.md:376-377`).

**Tác động:** khách không thể mua theo nhánh guest dù platform/event policy bật; mọi checkout buộc tạo/đăng nhập tài khoản. Có thể đây là chủ đích nếu tạm thời tắt guest, nhưng feature toggle đã chốt chưa được hiện thực.

**Khuyến nghị:** quyết định default và loại xác minh; sau đó thêm policy lookup platform/event, guest actor/session, xác minh buyer và quyền lấy ticket/refund. Nếu chưa làm trong MVP, ghi rõ guest checkout đang tắt.

### F-04 — Provider mặc định và currency sản phẩm chưa tạo thành cấu hình go-live nhất quán

**Mức độ:** P1 trước khi bật thanh toán production. **Loại:** rủi ro cấu hình có điều kiện. **Độ chắc chắn:** code mismatch đã xác nhận; production config chưa có trong repo.

`production/backend/src/Modules/Ticketing.Payment/PaymentModuleExtensions.cs:27` bật VNPAY chỉ khi Payment:Vnpay:Enabled=true; mặc định false. Cùng file đăng ký PayPal làm IPaymentProvider mặc định ở dòng 54. Event mặc định VND (`production/backend/src/Modules/Ticketing.Catalog/Domain/Entities/Event.cs:79-82, 136-150`), trong khi PayPal không nhận VND (`production/backend/src/Modules/Ticketing.Payment/Infrastructure/PayPalAdapter.cs:58`; test `production/tests/PayPalApprovalUrlTests.cs`, tên `PayPalAdapter_DoesNotClaimToSupportVnd`). `production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs:43-50` chỉ map route VNPAY khi bật cờ; route PayPal vẫn được map. Product backlog giữ PD-002/003 là VNPAY/VND (`docs/product/decision-backlog.md:19-21`), nhưng chỉ thị 21/10 ưu tiên PayPal sandbox bằng currency PayPal hỗ trợ và ghi VNPAY deferred vì chưa có sandbox (`docs/product/decision-backlog.md:7-11`). Q2 yêu cầu chốt provider/currency dài hạn (`docs/reviews/2026-10-21-owner-questions.md:10`).

**Kịch bản / tác động:** nếu deployment dùng default PayPal nhưng event để VND mặc định, attempt bị từ chối do currency không hỗ trợ. Nếu yêu cầu MVP là VNPAY/VND, route cần bật và cấu hình đầy đủ. Repo chưa có evidence xác nhận external production overlay/provider config đã giải quyết mismatch.

**Khuyến nghị:** tạo ma trận provider × currency × environment được owner duyệt; kiểm tra startup config và route/provider thực tế; thêm sandbox E2E cho currency hỗ trợ. PayPal sandbox pass không chứng minh VNPAY/VND production sẵn sàng.

### F-05 — Partial refund và refund sau check-in chưa được quyết định hoặc hỗ trợ

**Mức độ:** P2 trước khi mở rộng refund production. **Loại:** thiếu feature và policy chưa chốt. **Độ chắc chắn:** cao.

RefundRequest chỉ có Reason, RefundReason, OverrideCheckedIn, OverrideReason (`production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs:1465-1466`), không có amount hoặc lựa chọn ticket; admin refund dùng toàn bộ AmountMinor của attempt. Route refund được bảo vệ bởi admin/PrivilegedMfa/permission (`production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs:68-76, 1137-1170, 1354`). D15 chốt nguyên tắc auto-revoke khi refund hoàn tất nhưng còn mở partial refund và refund sau check-in (`docs/product/decision-backlog.md:31, 63, 307`). PD-008 chưa chốt inventory có mở lại không (`docs/product/decision-backlog.md:335-355`).

**Tác động:** hỗ trợ vận hành có thể tạo full refund nhưng không có partial refund theo vé/hạng. Policy post-check-in ảnh hưởng admission, audit và tranh chấp; inventory reopen ảnh hưởng capacity.

**Khuyến nghị:** chốt ma trận policy theo lý do refund, trạng thái show/ticket, fee, inventory và SLA; sau đó bổ sung amount/item-level cùng audit/manual-review. Giữ default hiện hành cho tới khi owner quyết định.

## Rủi ro đã chấp nhận và readiness

### Offline check-in

Đây là giới hạn được chấp nhận: owner cho phép offline trong remediation, chấp nhận revoke sau bundle có thể chưa tới scanner và client ScannedAt sớm nhất làm winner best-effort (`docs/product/decision-backlog.md:314-327`). Code ghi SCANNED_AT_UNVERIFIED, kiểm tra bundle/assignment window và lưu SyncedAt server-side (`production/backend/src/Modules/Ticketing.Admission/Application/OfflineCheckInServices.cs:291-293, 315-325, 453-460`).

Trước khi bật môi trường thật vẫn cần approval go-live, người đối soát, training/runbook và diễn tập; `docs/reviews/2026-10-21-owner-questions.md:14` nói code offline không tự tạo go-live approval.

### Chưa xác nhận production/staging

Tài liệu bàn giao còn các câu hỏi chưa có câu trả lời được ghi nhận: production commit/image/topology/overlay (`docs/reviews/2026-10-21-owner-questions.md:9`), pilot traffic/SLO (`docs/reviews/2026-10-21-owner-questions.md:12`), refund policy (`docs/reviews/2026-10-21-owner-questions.md:13`), offline go-live (`docs/reviews/2026-10-21-owner-questions.md:14`), staging purchase/provider/webhook/multi-replica/restore/load evidence (`docs/reviews/2026-10-21-owner-questions.md:15`), retention tài chính/PII/audit (`docs/reviews/2026-10-21-owner-questions.md:16`). Không xem các câu hỏi này là policy đã chốt. Một số hạn đề xuất 22-23/10 đã qua; cần cập nhật trạng thái owner, không tự suy ra duyệt.

## Ma trận hoàn thiện tính năng

| Nhóm | Hiện trạng source | Kết quả / việc còn lại |
|---|---|---|
| Identity / RBAC | Đăng ký, xác nhận email, password reset, MFA, BFF session, org membership và permission evaluation. | Có implementation; production secret/certificate/proxy config và revoke behavior cần xác minh theo environment. |
| Catalog | Event/show/ticket type, review/publish, sale window, venue và public catalog. | Có implementation và test; không phát hiện lỗi P1 trong static review. |
| MapDefinition | Revision/map snapshot bất biến, assign map vào show. | Có implementation; migration/ownership đã có trong source. |
| Inventory | GA bucket/reserved seat, hold expiry/release và DB concurrency. | Có implementation; realtime advisory, DB snapshot là chuẩn theo kiến trúc. |
| Booking | Quote, hold, order, fee snapshot, consent và order idempotency. | Đăng nhập bắt buộc; guest checkout toggle còn thiếu (F-03). |
| Payment | PayPal, VNPAY conditional, verified settlement, reconciliation, cancellation/refund exceptions. | Provider/currency cần chốt (F-04); partial/post-check-in refund còn mở (F-05). |
| Ticketing | Paid-order issuance idempotent, QR ES256, owner-scoped wallet/QR. | Có implementation; file-only QR key được startup guard/test chấp nhận. |
| Admission | Online check-in, gate/assignment, offline bundle/sync. | Online path có; offline có rủi ro đã chấp nhận nhưng chưa xác minh go-live approval. |
| Media | Image processing, direct/presigned/chunked upload, video worker. | Video processing lỗi theo đường upload/runtime (F-01). |
| Notification | Email, push, in-app/SignalR, preference và template/config. | Có implementation; frontend tests cho notification config đang fail. |
| Organizer finance | Fee policy, payment review, payout state/reconciliation và báo cáo. | Có flow thao tác; chưa thấy evidence chuyển khoản payout tự động/bank rail. Xác nhận manual payout có đúng MVP không. |
| Frontend | Catalog, checkout, wallet, organizer/admin, map editor, scanner và offline queue. | Typecheck pass; test/lint gate đỏ (F-02). Không mở live preview/browser trong lượt audit. |
| Android | WebView shell cho /scanner, camera và web session. | Không phải app business native độc lập; scanner phụ thuộc frontend/backend web. |
| Core/Operations | 11 DbContext, migration bootstrap, outbox/inbox, audit, metrics, health và Docker build. | CI có migration idempotency job; chưa chạy migration hoặc verify production boot. |

## Đối chiếu finding trong remediation cũ

| Mục cũ | Trạng thái theo source hiện tại |
|---|---|
| FIX-001: unique toàn cục seat allocation làm kẹt mua lại ghế | Đã sửa trong migration `production/backend/src/Modules/Ticketing.Booking/Infrastructure/Persistence/Migrations/20261021125947_PreserveHistoricalSeatAllocations.cs:13-26`: bỏ unique index InventoryUnitId, tạo unique theo OrderItemId + InventoryUnitId. Owner question Q3/remediation FIX-001 còn nguyên văn cũ; cập nhật tài liệu. |
| QR key file-vs-PEM | `production/backend/src/Ticketing.Api/Program.cs:649-654` gọi QrKeyRing.ConfigurationError; test ProductionStartup_AcceptsFileOnlyQrKey_AndSignsVerifiableTokens ở `production/tests/PayPalApprovalUrlTests.cs:186` và test từ chối missing/empty file ở dòng 249. Kiến trúc tổng thể vẫn ghi “P1 QR file-vs-PEM còn cần sửa” tại `docs/00-tong-quan/kien-truc-tong-the.md:94`. |
| FIX-004: CI chưa chạy frontend tests | Workflow hiện chạy npm test, lint, typecheck và check:api (`.github/workflows/ci.yml:283-292`). Vấn đề hiện tại là test/lint fail, không thiếu bước chạy. |
| Provider/currency VNPAY/VND | Policy/go-live risk còn mở; backlog và code có default/conditional mismatch (F-04). |

## Kiểm tra đã chạy

| Lệnh / kiểm tra | Kết quả |
|---|---|
| npm test | Fail: 28 failed / 435 passed trong 463 tests; 8 test files fail / 38 pass. Fail trải trên App, Catalog, CreateEvent, MapEditor, RouteStates, NotificationConfig, Organizations và Roles. |
| npm run typecheck | Pass. |
| npm run lint | Fail: react-hooks/exhaustive-deps rule không tìm thấy tại `production/frontend/src/auth/TwoFactorSetupPage.tsx:55`. |
| Backend scripts/test.ps1 | Không chạy. Máy có SDK 8.0.303 và 9.0.103 nhưng API target net10.0; không có SDK 10. Các connection string test PostgreSQL cũng không được cấu hình trong environment. |
| Migration/provider/staging/load | Không chạy; không gọi DB/provider thật, không chạy migration, không dùng live preview. |
| TODO/FIXME scan | Không tìm thấy TODO, FIXME, HACK, XXX hoặc NotImplementedException trong production/backend/src, production/frontend/src và production/android-scanner. Đây chỉ là comment scan, không chứng minh feature completeness. |

Backend nhắm .NET 10 theo `production/backend/src/Ticketing.Api/Ticketing.Api.csproj` và `docs/00-tong-quan/kien-truc-tong-the.md:13`. CI cài SDK 10.0.402 và có PostgreSQL job; audit local không giả lập DB hoặc dùng test script sai SDK.

## Lộ trình xử lý đề xuất

1. **P1 — Media:** sửa pipeline video cho mọi upload strategy, cài ffmpeg trong runtime/worker image, test bằng container image release.
2. **P1 — Frontend gate:** xử lý 28 failing assertions theo behavior được duyệt, sửa ESLint plugin/rule setup, yêu cầu npm test, npm run lint, npm run typecheck và API drift cùng pass.
3. **P1 — Payment readiness:** owner chốt provider/currency theo environment; xác nhận route/config; chạy sandbox create/approve/capture/webhook/refund/reconciliation cho currency hỗ trợ.
4. **P2 — Guest checkout:** xây toggle platform/event + xác minh guest, hoặc ghi rõ out-of-scope và default tắt.
5. **P2 — Refund:** quyết định partial, post-check-in, phí, SLA và reopen inventory trước khi thêm endpoint.
6. **P1 trước production:** thu thập deployment/image/config digest đã che secret, purchase E2E, multi-replica races, restore/rollback rehearsal, capacity targets và offline approval/runbook.
7. **P3 — Docs:** cập nhật remediation/owner questions theo source mới, gồm FIX-001, FIX-004 và QR key; ghi người duyệt/ngày quyết định, không để hạn đề xuất quá hạn như trạng thái hiện hành.

## Giới hạn kết luận

Đây là audit source/config/docs/test hiện có, không phải chứng nhận production. Không có runtime production config, staging evidence, external provider call, database migration run hoặc backend test result trong lượt này. Finding có điều kiện được gắn rõ; policy chưa chốt không bị biến thành quy tắc nghiệp vụ mới.
