# Báo cáo xử lý audit — 2026-10-24

## Môi trường và phạm vi kiểm chứng

- Nhánh `fix/audit-2026-10-24`, tạo từ `develop` tại `8275c68` theo lựa chọn của user.
- Frontend: Node `v24.19.0`, npm `11.17.0`.
- Backend: test container có .NET SDK `10.0.402`, test host runtime `.NET 10.0.13`; PostgreSQL `16.15` trong container sandbox riêng. Container DB không publish port, có sáu database test tổng hợp theo cấu hình CI và đã được xóa sau kiểm thử.
- F-01 Docker build/smoke dùng FFmpeg `6.1.1-3ubuntu5`, đúng package pin trong runtime.
- Không kết nối database developer/production, không đọc hoặc sửa dữ liệu thật, không apply migration lên production và không gọi PayPal/VNPAY. PayPal sandbox credentials/environment không có trong workspace.
- Backend toàn suite chạy bằng `scripts/test.ps1`, mỗi project là một process riêng. Không dùng reflection runner. Test database được fixture tạo/migrate trong sandbox.

## Finding và commit

| Finding | Commit | Trạng thái | Test đã chạy | Chưa chạy và lý do |
|---|---|---|---|---|
| F-04 — PayPal/USD nhất quán; VNPAY/VND deferred | `89062be`, `59fdaea` | Đã sửa | Catalog currency tests 64/64; API PayPal/startup guard 41/41; `FeePolicyCalculatorTests` 12/12; frontend currency tests 22/22; booking USD/VND/EUR tests pass trong suite PostgreSQL sau khi fixture VND được giữ rõ ràng. | PayPal sandbox create/approve/capture/webhook/refund/reconciliation chưa chạy vì không có sandbox credentials. Không thống kê event VND hiện hữu vì không truy vấn database thật. Production fee policy/config chưa được xác minh. |
| F-01 — video upload/transcode | `6c2974c` | Đã sửa | `Ticketing.Media.Tests` 132/132; Docker target final build và video smoke 2 giây chạy dưới UID 1654, tạo MP4 960×720 và thumbnail; worker kiểm tra `ffmpeg -version`. | Chưa chạy với RabbitMQ/storage thật hoặc deploy image lên môi trường; không có sandbox hạ tầng tương ứng. Migration `FailureReason` chỉ có trong source, chưa apply production. |
| F-02 — frontend gate đỏ | `4cbfc9c`, `ab18213`, `36c54a4`, `a0b8055`, `adb1dff`, `979cde6` | Đã sửa | Tái hiện baseline: 28 fail, 435 pass/463; hiện `npm test` 464/464, `npm run lint`, `npm run typecheck`, `npm run check:api` đều pass. Bảng từng test và phân loại: [triage F-02](docs/reviews/2026-10-24-f02-frontend-test-triage.md). | Chưa chạy hosted CI/browser E2E trong phiên này. Check API sinh lại types và xác nhận generated file không thay đổi. |
| F-03 — guest checkout | `8caa220` | Sửa một phần | `UnderLimit_KeepsAuthAndOwnerScopeBehaviour` 1/1 pass; Booking API tiếp tục yêu cầu đăng nhập và trả 401 cho request không xác thực. | Không thêm hoặc test guest flow/toggle theo yêu cầu; chờ Product/Security chốt default và xác minh email/OTP/account linking. |
| F-05 — partial refund/refund sau check-in | `326245b` | Sửa một phần | `PaymentEndpointBehaviorTests` 38/38 pass với in-memory contexts và fake provider; đã xác minh test hiện hành chặn refund vé đã check-in nếu không có `OverrideCheckedIn` + `OverrideReason`, và audit override. | Không thêm endpoint/policy mới. Không test refund qua provider sandbox; partial refund, post-check-in policy và inventory reopen chờ owner. |
| P3 — đồng bộ tài liệu với source | `0ee3c06` (docs); báo cáo này được commit riêng cùng ID `[P3]` | Đã sửa | Đối chiếu migration FIX-001, QR file-only guard/test, CI frontend gate, PayPal/USD decision; `git diff --check` pass. Kết quả test hiện hành ở bảng dưới. | QR key production boot, production migration rehearsal, VND inventory và PayPal sandbox vẫn chưa có evidence vì không dùng secret/dữ liệu thật/provider. |
| BE-CAT — Catalog race test fixtures | `c812c94` | Đã sửa test | Catalog 182/182 pass; cùng seat snapshot được dùng ở hai map version và PostgreSQL test giữ invariant snapshot đã gán. | Hosted CI chưa chạy. |
| BE-AUTH — expected permission graph | `e6d379a` | Đã sửa test | Bốn test seeder/permission pass trong full API suite; organizer giữ quyền payment org-scoped theo quyết định của user. | Hosted CI chưa chạy. |
| BE-INV — rollback scenario | `31cdc08` | Đã sửa test | InventoryBooking 227/227 pass; failure được tiêm ở lần provision thứ hai trên payload hợp lệ. | Hosted CI chưa chạy. |

## Lần chạy backend ban đầu trước khi sửa các test mismatch

Lệnh: `scripts/test.ps1` từ repository root, chạy trong .NET 10 container với PostgreSQL 16 sandbox và `REQUIRE_TEST_POSTGRES=true`.

| Suite | Pass | Fail | Skip | Tổng |
|---|---:|---:|---:|---:|
| Ticketing.Admission.Tests | 86 | 0 | 0 | 86 |
| Ticketing.Catalog.Tests | 179 | 3 | 0 | 182 |
| Ticketing.MapDefinition.Tests | 66 | 0 | 0 | 66 |
| Ticketing.Media.Tests | 132 | 0 | 0 | 132 |
| Ticketing.Notification.Tests | 73 | 0 | 1 | 74 |
| Ticketing.Api.Tests | 712 | 4 | 10 | 726 |
| Ticketing.InventoryBooking.Tests | 226 | 1 | 0 | 227 |
| Ticketing.OrganizerCenter.Tests | 51 | 0 | 0 | 51 |
| **Tổng** | **1.525** | **8** | **11** | **1.544** |

Skip không tính là pass. Runner quiet không in tên/lý do từng skip; không dùng số skip để kết luận các luồng tương ứng đã được kiểm chứng.

### Phân loại 8 failure ở lần chạy ban đầu

- **Catalog, 3 test:** hai test assign dùng lại cùng section nhưng helper sinh ID ghế mới ở mỗi lần gọi; ticket type vì thế không khớp với snapshot thứ hai. Test PostgreSQL còn lại đòi map-save phải thất bại sau submit, dù hành vi được thiết kế là serialize hai thao tác và giữ snapshot đã gán bất biến.
- **API, 4 test seeder:** assertion vẫn kỳ vọng graph quyền cũ (38 permission) trong khi seed hiện hành có 44 permission; danh sách role thiếu quyền đã được seed, bao gồm finance org-scoped và media org-scoped.
- **InventoryBooking, 1 test:** fixture gửi hai ticket type trùng ghế nên consumer dừng ở pre-validation trước khi chạm nhánh rollback mà test muốn kiểm tra.

## Kết quả chạy lại backend sau khi sửa

| Suite | Pass | Fail | Skip | Tổng |
|---|---:|---:|---:|---:|
| Ticketing.Admission.Tests | 86 | 0 | 0 | 86 |
| Ticketing.Catalog.Tests | 182 | 0 | 0 | 182 |
| Ticketing.MapDefinition.Tests | 66 | 0 | 0 | 66 |
| Ticketing.Media.Tests | 132 | 0 | 0 | 132 |
| Ticketing.Notification.Tests | 73 | 0 | 1 | 74 |
| Ticketing.Api.Tests | 716 | 0 | 10 | 726 |
| Ticketing.InventoryBooking.Tests | 227 | 0 | 0 | 227 |
| Ticketing.OrganizerCenter.Tests | 51 | 0 | 0 | 51 |
| **Tổng** | **1.533** | **0** | **11** | **1.544** |

Runner: `scripts/test.ps1`, mỗi suite một process, .NET SDK 10.0.402 + PostgreSQL 16 sandbox theo cấu hình CI. SDK image ban đầu thiếu `ffmpeg`, trong khi `VideoTranscodeWorker` xác minh executable lúc host khởi động và lỗi không được xử lý khiến `BackgroundServiceExceptionBehavior=StopHost` dừng host. Tái hiện được một API test trả 500 cùng stack `ObjectDisposedException`; cài `ffmpeg` 6.1.1 vào test container làm test mục tiêu qua 1/1, rồi full API suite đạt 716 pass, 0 fail, 10 skip và full backend đạt 1.533 pass, 0 fail, 11 skip. Vì vậy kết quả rerun cũ 565 pass/151 fail là lỗi môi trường test container thiếu `ffmpeg`, không phải 151 lỗi API riêng. Skip không tính là pass.

### Các test trọng yếu chạy riêng với .NET 10 + PostgreSQL 16

- Booking allocation: `ExpiredSeat_CanBeOrderedAgain_WithoutLosingSnapshots` (cả `sweepInventory=false/true`), `Allocation_SurvivesHoldItemRemoval_AfterReclaim`, `ConcurrentActors_ReclaimingExpiredSeat_OnlyOneCanHoldAndOrder`: **4/4 pass**.
- Settlement/payment: `LateSettlement_AfterSeatReclaimedAndExpirySweep_DoesNotSellOrIssueToOldBuyer` và `FiveDuplicateWebhooksAtHoldExpiry_CommitExactlyOneAllowedOutcome`: **2/2 pass**.
- Migration giữ seat snapshot và downgrade guard, `SeatSnapshotMigration_PreservesHistoricalOrdersAndTickets_AndGuardsDowngrade`: **1/1 pass**.

Đây là test trên PostgreSQL sandbox với dữ liệu tổng hợp, không phải hosted CI, production rehearsal hay load test.

## Cần người quyết

| Câu hỏi | Phương án | Đề xuất hiện tại | Người quyết |
|---|---|---|---|
| **Guest checkout (PD-001):** có bật trong MVP không; xác minh buyer và liên kết order với account thế nào? | Giữ tắt; organizer opt-in; hoặc bật mặc định cùng email/OTP/account linking. | Giữ tắt tới khi có threat model và luồng account/ticket/refund được duyệt. Không thêm toggle trong đợt này. | Product Owner, Security, Backend. |
| **Event VND hiện hữu:** xử lý thế nào khi MVP mới là PayPal/USD? | Giữ VND và chờ provider phù hợp; chỉ chuyển draft/no-transaction theo quyết định riêng; hoặc đóng/tạo lại event. | Làm inventory chỉ đọc, phân loại theo status/transactions rồi duyệt từng nhóm. Không auto convert hoặc sửa dữ liệu âm thầm. | Product, Finance, Payment owner, Operations. |
| **Refund (PD-008):** partial refund, post-check-in, fee/SLA và inventory reopening? | Giữ full-attempt; bổ sung partial theo attempt hoặc ticket; cho phép/không cho phép refund sau check-in; mở/không mở lại tồn kho. | Giữ hành vi hiện tại: full `PaymentAttempt.AmountMinor`; không tự thêm partial hoặc reopen. Ghi rõ yêu cầu override và audit cho exception. | Product, Finance, Operations. |
| **PayPal/USD go-live:** ai ký duyệt và ngày hiệu lực nào sau sandbox/staging? | Chỉ mở sandbox; hoặc qua staging gate; hoặc production sau sign-off có versioned provider/currency matrix. | Hoàn tất sandbox E2E, staging config/reconciliation và checklist production trước khi bật live. Người duyệt/ngày trong decision backlog cố ý để trống. | Product Owner, Finance, Payment owner, Operations. |

## Rủi ro và việc tiếp theo

1. Đảm bảo test container có `ffmpeg` trên `PATH` khi chạy bất kỳ test nào khởi động `Ticketing.Api`; worker hiện yêu cầu executable này và lỗi khởi động làm host dừng.
2. Rerun hosted CI backend gate để xác nhận môi trường CI có cùng dependency; full backend local sandbox hiện 1.533 pass, 0 fail, 11 skip.
3. Rehearse migration `20261021125947_PreserveHistoricalSeatAllocations` trên dữ liệu production-like có sao lưu; đo lock/index rebuild và xác minh rollback guard. Chưa suy ra production đã migrate.
4. Inventory event VND bằng truy vấn chỉ đọc, để owner duyệt phương án trước khi đổi/cancel dữ liệu; xác minh USD fee policy trong deployment config.
5. Chạy PayPal sandbox E2E create/approve/capture, duplicate/reordered webhook, refund và reconciliation khi có sandbox credentials. Không dùng kết quả fake-provider/unit test thay cho sandbox.
6. Duy trì kiểm tra size runtime image (khoảng 712 MB sau khi thêm FFmpeg) và theo dõi dependency audit warnings: ImageSharp 3.1.8 (NU1903), AngleSharp 0.17.1 và HtmlSanitizer 8.0.744 (NU1902).
7. Rerun các luồng concurrency, expiry/late-payment và duplicate webhook trên hosted CI với .NET 10 + PostgreSQL; full local backend suite hiện xanh nhưng chưa thay thế được hosted CI.
