# Rà soát mã nguồn — 20/12/2026

Review ban đầu dùng checkout `fab92a5153434ad944da04014f44f7c27da43ea6` cùng các thay đổi chưa commit đang có lúc đó. Đây là review và follow-up kiểm thử cục bộ, không phải kết quả audit VPS; trạng thái khắc phục được ghi ở cuối báo cáo.

## Kết quả

Review ban đầu xác nhận 11 vấn đề: 5 P1 và 6 P2. P1 là lỗi bảo vệ tài khoản/tài chính hoặc khả năng làm gián đoạn API; P2 là lỗi luồng nghiệp vụ, đồng bộ hoặc phục hồi vận hành.

| ID | Mức | Phát hiện |
| --- | --- | --- |
| F01 | P1 | Bộ đếm sai MFA bị đặt lại khi mật khẩu đúng, trước khi hoàn tất MFA |
| F02 | P1 | URL đặt lại mật khẩu/xác nhận email được ghi trong access log |
| F03 | P1 | Ghép upload local giữ toàn bộ file trong RAM, vượt ngân sách API |
| F04 | P2 | Thao tác quản trị tổ chức thiếu policy yêu cầu MFA đặc quyền |
| F05 | P2 | Sync scanner ghi đè bộ đếm hàng đợi từ snapshot cũ |
| F06 | P2 | Response snapshot tồn kho cũ có thể ghi đè trạng thái mới |
| F07 | P2 | Checkout mất đường khôi phục khi response tạo đơn bị mất rồi reload |
| F08 | P2 | Retention có thể giữ release thất bại và xóa image rollback tốt |
| F09 | P1 | Cookie đăng nhập cũ vẫn cấp authorization code sau khi đổi mật khẩu |
| F10 | P1 | API chi trả theo đơn thiếu MFA đặc quyền, khác với API theo sự kiện |
| F11 | P2 | Lỗi DB khi ghi provider event bị coi là webhook trùng và trả thành công |

## Phát hiện chi tiết

### F01 — P1: Bộ đếm sai MFA bị xóa trước khi hoàn tất xác thực

**Vị trí:** `production/backend/src/Modules/Ticketing.Identity/Application/AccountService.cs:276`, `:282`, `:354`.

`LoginAsync` gọi `ResetAccessFailedCountAsync` ngay khi mật khẩu đúng rồi mới trả challenge MFA. `VerifyLoginMfaAsync` tăng cùng bộ đếm khi MFA sai. Vì thế lần đăng nhập mật khẩu đúng tiếp theo xóa lỗi MFA trước đó; bộ đếm không tích lũy qua các challenge như comment của bản sửa hiện tại mô tả. `RecordSuccessfulLoginAsync` cũng được gọi trước khi MFA thành công. Rate limit vẫn có tác dụng, nhưng không thay thế được lockout theo tài khoản; limiter MFA hiện dùng challenge làm subject (`IdentityRateLimitMiddleware.cs:263`).

**Tác động:** cơ chế khóa tài khoản sau nhiều lần sai MFA không đạt hành vi dự định.

**Sửa:** chỉ reset bộ đếm và ghi đăng nhập thành công sau khi hoàn tất tất cả yếu tố xác thực. Thêm regression test cho nhiều challenge liên tiếp có MFA sai, dùng implementation `AccountService` thật; test in-memory hiện không bao phủ bộ đếm ASP.NET Identity này.

**Bằng chứng:** xác nhận từ source và harness tạm dùng `AccountService` thật với Identity store trong bộ nhớ: 7 chu kỳ kiểm tra mật khẩu đúng và MFA sai đều để bộ đếm ở 1, tài khoản không bị khóa. Chưa chạy thử đăng nhập trên production.

### F02 — P1: Token tài khoản có thể lọt vào access log Nginx

**Vị trí:** `production/vps/nginx.conf:79`, `production/frontend/nginx.conf:70`, `production/backend/src/Modules/Ticketing.Notification/Application/IdentityAccountEmailConsumer.cs:278`.

Email dựng URL `/auth/reset-password?userId=...&token=...` và `/auth/confirm-email?userId=...&token=...`. Hai cấu hình Nginx serve các trang này bằng `try_files`, không tắt access log hoặc thay log format. Chúng kế thừa logging của image Nginx; combined log chứa request URI có query string và Referer. Các URL media có credential đã được tắt logging, nhưng URL xác thực chưa được xử lý tương tự.

**Tác động:** người đọc log có thể thấy token còn hiệu lực. Referer của các request cùng origin từ trang reset cũng có thể mang URL nhạy cảm.

**Sửa:** dùng log format không ghi query string hoặc Referer nhạy cảm, áp dụng cho cả hai cấu hình và proxy phía trước. Có thể tắt logging đúng các đường nhạy cảm kết hợp `Referrer-Policy` và xóa token khỏi thanh địa chỉ khi trang đã lấy được token. Kiểm thử bằng token giả, không đưa token thật vào kiểm thử hoặc báo cáo.

**Bằng chứng:** source cấu hình và cách dựng liên kết; chưa đọc log VPS để xác định có token thật đã bị ghi hay không.

### F03 — P1: Upload hợp lệ có thể làm API hết bộ nhớ

**Vị trí:** `production/backend/src/Modules/Ticketing.Media/Infrastructure/Storage/Local/LocalStorageProvider.cs:120`, `:150`, `production/docker-compose.vps.yml:150`, `:162`, `:221`, `:225`.

`CompleteMultipartUploadAsync` gọi `MergePartsAsync`, tạo `MemoryStream` và chép toàn bộ các part vào đó trước khi ghi file đích. VPS dùng Local storage, cho phép file tới 1 GiB, nhưng container API có 1024 MiB và GC heap chỉ 70%. Một upload hợp lệ khoảng 800 MiB đã lớn hơn ngân sách heap, chưa kể bộ nhớ dùng cho request và các thao tác khác; buffer tăng dung lượng còn tạo thêm áp lực.

**Tác động:** completion có thể ném OutOfMemory hoặc làm API bị dừng do thiếu RAM, ảnh hưởng các request khác.

**Sửa:** ghép tuần tự vào file tạm với buffer giới hạn; stream seekable được xóa khi đóng và mã hoàn tất upload vẫn ghi sang file đích sau khi đủ part. Không giữ toàn bộ video trong RAM.

**Bằng chứng:** đường gọi và ngân sách cấu hình. Không chủ động tạo tải gây hết bộ nhớ.

### F04 — P2: Quản trị tổ chức không áp dụng MFA đặc quyền

**Vị trí:** `production/backend/src/Modules/Ticketing.Identity/Api/AdminOrganizationsController.cs:10`, `:42`, `:50`, `:59`, `:67`, `:76`.

Controller chỉ có `[Authorize]`. Các action tạo tổ chức, khôi phục owner, cập nhật và disable kiểm tra permission bằng `EnsureGlobalManageAsync`, nhưng không có policy `PrivilegedMfa`. Vì vậy bật `Identity:Mfa:RequireForPrivilegedActions=true` không yêu cầu bằng chứng MFA cho các thao tác này. `AuthorizationDecisionService` chỉ xét quyền, không thay cho policy MFA.

**Tác động:** phiên chỉ dùng mật khẩu của người có global manage permission vẫn thực hiện được thao tác tổ chức, gồm cấp vai trò owner qua luồng khôi phục. Các controller quản trị user/role/membership đã có policy MFA.

**Sửa:** áp policy MFA lên các action thay đổi tổ chức/owner và phản ánh trạng thái này ở frontend. Kiểm thử phiên có quyền với/không có bằng chứng MFA, và cấu hình cho phép tắt yêu cầu MFA đặc quyền.

**Bằng chứng:** metadata controller và đường kiểm tra quyền; chưa coi đây là bỏ qua permission hoặc cho phép người dùng thường quản trị tổ chức.

### F05 — P2: Scanner có thể bỏ sót lượt quét phát sinh trong lúc sync

**Vị trí:** `production/frontend/src/scanner/StaffScannerPage.tsx:345`, `:350`, `:390`, `:328`.

Sync đọc snapshot `queued`, xử lý các batch, rồi đặt `pendingOfflineCount = queued.length - processed`. Trong lúc đó thao tác quét vẫn có thể thêm record và tăng bộ đếm. Phép gán cuối ghi đè số mới; IndexedDB còn record nhưng UI có thể báo 0. Nút sync không còn được hiển thị và thao tác tải gói mới được mở lại. Thay gói sẽ xóa bundle cũ dù nó còn lượt cần đồng bộ.

**Sửa:** đọc lại số record còn trong IndexedDB sau sync, bảo đảm thao tác thay gói kiểm tra hàng đợi thực tế; hoặc serialize quét/sync/thay gói theo trạng thái nhất quán.

**Bằng chứng:** đã tái hiện race bằng harness dùng source component và dependencies giả lập: sau sync vẫn còn 1 record nhưng bộ đếm UI bằng 0.

### F06 — P2: Snapshot cũ làm lùi trạng thái tồn kho

**Vị trí:** `production/frontend/src/shared/realtime/availabilityRealtime.ts:198`, `:322`, `:329`.

`resync` có thể gọi đồng thời do periodic refresh, gap recovery hoặc reconnect. Mỗi `applySnapshot` dùng chung `snapshotting`/`pendingChanges`, rồi reset version và áp snapshot khi response về; không coalesce request hoặc kiểm tra thứ tự generation. Response cũ đến sau có thể thay `Held v3` bằng `Available v1`, đồng thời mất các thay đổi đã buffer. Lifecycle guard của startup/reconnect không bảo vệ mọi lời gọi resync.

**Tác động:** sơ đồ hiển thị ghế còn trống hoặc số lượng GA cũ. Backend reservation vẫn kiểm tra inventory nên đây chưa phải bằng chứng overselling.

**Sửa:** serialize/coalesce snapshot, loại response thuộc generation/show đã cũ và giữ buffer event cho đến khi baseline tương ứng đã được áp. Thêm test hai snapshot trả ngược thứ tự có event chen giữa.

**Bằng chứng:** đã tái hiện trên class thực với dependency giả lập; trạng thái mới bị response cũ ghi đè.

### F07 — P2: Reload sau khi mất response tạo đơn khiến checkout bị kẹt

**Vị trí:** `production/frontend/src/checkout/CheckoutPage.tsx:139`, `:471`, `:553`, `:558`, `:571`; `production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateOrderHandler.cs:377`.

Order pointer chỉ được lưu sau khi client nhận response tạo đơn thành công. Nếu server đã commit nhưng response mất, rồi buyer reload, pointer chưa có và idempotency key trong React ref cũng mất. Trang tải lại hold, không tìm order theo hold. Báo giá cho hold đã có order bị backend từ chối `ORDER_ALREADY_CREATED`, nên buyer không tiếp tục checkout từ đây được. Retry trong cùng lần mount vẫn có key; lỗi nằm ở việc phục hồi sau reload.

**Sửa:** hỗ trợ tìm order hiện có theo hold với kiểm tra owner, hoặc lưu checkpoint request/key trước khi gửi và khôi phục qua reload. Cần test commit thành công nhưng response mất rồi reload. Không nới invariant một hold chỉ có một order.

**Bằng chứng:** đối chiếu đường khôi phục frontend, thời điểm lưu pointer và nhánh từ chối backend.

### F08 — P2: Release thất bại được tính làm bản rollback

**Vị trí:** `production/vps/deploy.sh:113`, `:249`, `:253`, `:266`, `:283`.

Release override được lưu trước validation/pull/preflight/smoke. Retention chạy sau deploy thành công nhưng chọn hai override mới nhất theo mtime. Với A thành công → B thất bại preflight → C thành công, hai file được giữ là C/B; image A có thể bị prune dù A là release thành công trước C. Retention chưa có dấu đánh dấu release qua smoke.

**Tác động:** mất image local cho rollback nhanh; có thể phải tải lại từ registry trong thời điểm cần phục hồi. Không khẳng định image bị xóa khỏi registry hoặc rollback hoàn toàn bất khả thi.

**Sửa:** lưu trạng thái thành công sau smoke và giữ current + previous successful release, đồng thời giữ image đang được container dùng. Test chuỗi deploy có lần thất bại chen giữa.

**Bằng chứng:** thứ tự ghi override và thuật toán retention; chưa chạy thao tác deploy/prune trên VPS.

### F09 — P1: Đổi mật khẩu không vô hiệu hóa cookie đăng nhập gốc

**Vị trí:** `production/backend/src/Modules/Ticketing.Identity/IdentityModuleExtensions.cs:180`, `production/backend/src/Modules/Ticketing.Identity/Api/OpenIddictController.cs:25`, `production/backend/src/Modules/Ticketing.Identity/Application/AccountService.cs:548`.

Cookie `ticketing_auth` được đăng ký bằng `AddCookie` thông thường, không có validator kiểm tra security stamp hoặc phiên bản thu hồi. Sau đổi/reset mật khẩu, `AfterPasswordChangeAsync` chỉ thu hồi bản ghi BFF sessions. `OpenIddictController.Authorize` tiếp tục tin principal của cookie cũ và cấp authorization code. Việc cập nhật security stamp trong Identity không tự có hiệu lực với cookie tùy biến này.

**Tác động:** người giữ cookie đăng nhập cũ còn hiệu lực có thể lấy authorization code mới sau khi chủ tài khoản đổi mật khẩu, rồi khôi phục quyền truy cập qua luồng đăng nhập. Thu hồi BFF session riêng lẻ không đủ để thu hồi credential này.

**Sửa:** kiểm tra security stamp hoặc security version phía server khi xác thực cookie và từ chối cookie cũ sau thay đổi mật khẩu/thu hồi toàn bộ. Đối chiếu thêm việc thu hồi authorization/refresh token OpenIddict theo chính sách tài khoản. Regression test cần thực hiện đổi mật khẩu rồi dùng lại cookie cũ để gọi authorize; không chỉ kiểm tra bảng sessions đã bị revoke.

**Bằng chứng:** harness cục bộ xác nhận đổi mật khẩu trả 200 nhưng cookie cũ vẫn lấy authorization code mới. Không truy cập hoặc thử trên tài khoản production.

### F10 — P1: API chi trả theo đơn thiếu MFA bắt buộc

**Vị trí:** `production/backend/src/Ticketing.Api/Controllers/OrganizerPayoutsController.cs:20`, `:35`, `:39`, `:43`; đối chiếu `EventPayoutsController.cs:86`.

Các action reconcile/schedule/confirm theo đơn chỉ có policy `RequirePermission` và permission `financial.payouts.manage.global`. Các action tương ứng theo sự kiện có thêm `PrivilegedMfa`. Vì vậy khi cấu hình yêu cầu MFA đặc quyền, phiên chỉ xác thực mật khẩu nhưng có permission vẫn đi qua đường theo đơn để thay đổi cùng trạng thái chi trả.

**Tác động:** kiểm soát MFA của nghiệp vụ chi trả không nhất quán giữa hai API. Các action cập nhật trạng thái đối soát/lên lịch/xác nhận chi trả; source này không chứng minh chúng tự chuyển tiền qua ngân hàng.

**Sửa:** áp cùng policy MFA cho ba action theo đơn, rà các đường thao tác tài chính tương đương và thêm test permission × authentication strength × cấu hình MFA.

**Bằng chứng:** source và harness đọc endpoint metadata xác nhận cả ba action theo đơn thiếu `PrivilegedMfa`; API theo sự kiện có policy này.

### F11 — P2: Lỗi lưu provider event bị ACK như duplicate

**Vị trí:** `production/backend/src/Modules/Ticketing.Payment/Application/PaymentSettlementService.cs:167`, `production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs:1015`.

Nhánh thêm provider event bắt mọi `DbUpdateException`, rollback rồi trả `Duplicate`, không kiểm tra SQLSTATE hoặc constraint. HTTP mapping trả 200 cho kết quả này. Lỗi lưu không phải unique violation, ví dụ deadlock được EF bọc trong `DbUpdateException`, bị nuốt trước lớp `RetryingPaymentSettlementService`, dù event và transition thanh toán chưa commit.

**Tác động:** provider có thể ngừng retry webhook sau HTTP 200 trong khi ứng dụng chưa xử lý event. Reconciliation có thể cứu một số trường hợp nhưng không làm ACK sai trở nên đúng.

**Sửa:** chỉ coi duplicate khi đúng unique constraint của provider event key; propagate lỗi khác để retry transaction hoặc trả lỗi tạm thời. Thêm test lỗi unique, deadlock và lỗi DB khác tại lần lưu event.

**Bằng chứng:** đối chiếu catch, lớp retry và mapping response; chưa tiêm lỗi PostgreSQL trong đợt review này.

## Phạm vi và kiểm chứng

Đã kiểm kê backend (785 file trong `src`), frontend (426 file trong `src`), scripts, infra, spikes và cấu hình CI/deploy. Đọc sâu các điểm vào ứng dụng, session/RBAC/MFA, tenant scope, hold/order/payment settlement, phát vé/check-in, upload, notification, realtime và pipeline nhập Ticketbox. Android scanner được xem tĩnh; các demo và migration sinh tự động được kiểm kê/đối chiếu theo vùng liên quan. Không khẳng định mọi dòng hoặc mọi tổ hợp nghiệp vụ đã được kiểm chứng.

| Kiểm tra | Kết quả |
| --- | --- |
| Backend Admission | 19 pass, 67 skip |
| Backend Catalog | 295 pass, 29 skip |
| Backend MapDefinition | 78 pass |
| Backend Media | 140 pass |
| Backend Notification | 68 pass, 6 skip |
| Backend Identity/MFA và tổ chức, các nhóm test được chọn | 43 pass |
| Frontend lint | Pass |
| Frontend typecheck | Pass |
| Toàn bộ frontend Vitest, lần đầu | 782 pass, 16 fail trong 9/75 file; đa số timeout |
| Chạy lại 9 file frontend lỗi với `--maxWorkers=2` | 160 pass, 1 timeout; 8 file pass, chỉ TicketboxImportsPage.test.tsx còn lỗi |
| Scripts qua `.tmp/p0env/Scripts/python.exe` | 327 pass |
| VPS auth-routing và payment-sandbox tests | Pass; chỉ kiểm tra source/config cục bộ |

Các test PostgreSQL bị skip không chứng minh booking concurrency, settlement, migration hoặc check-in trên PostgreSQL đã đạt. Chưa chạy toàn bộ E2E browser, Android build, sandbox payment bên ngoài hoặc test triển khai thật. Bash deploy suite chưa xác minh được trên máy này vì Git Bash thiếu `flock`.

Frontend chưa có kết quả toàn suite xanh. Lần chạy giới hạn worker đã loại phần lớn lỗi của lần đầu; không coi cả 16 lỗi ban đầu là 16 regression sản phẩm. Test còn timeout là `Ticketbox import dashboard > uses server pagination and resets page when filters change` tại `production/frontend/src/admin/catalog/TicketboxImportsPage.test.tsx:76`, timeout 60 giây. Chưa kết luận nguyên nhân nằm ở ứng dụng, Radix/Motion/jsdom hay test harness; cần xử lý riêng tính ổn định của test này.

Lần chạy Python hệ thống đầu tiên thiếu `jsonschema`; cài dependency vào thư mục tạm đã xử lý phần đó nhưng cách chạy này chưa nạp đúng pywin32. Kết quả 327 pass lấy từ môi trường `.tmp/p0env` có đủ dependency, không coi lỗi môi trường ban đầu là bug ứng dụng.

Log kiểm tra cục bộ: `.codex-scratch/review-backend-tests.log`, `review-frontend-tests.log`, `review-frontend-retest.log`, `review-lint.log`, `review-typecheck.log`, `review-identity-tests.log`. Các log này được ignore bởi Git.

## Ghi chú so với audit cũ

Pipeline video hiện dùng chung `FinalizeUploadAsync` cho direct/presigned/chunked và Dockerfile đã cài ffmpeg. Lỗi video trong `AUDIT_REPORT.md` cũ không còn đúng với source hiện tại. Lint frontend cũng đã pass; không dùng số test fail trong audit cũ làm kết quả lần này.

`.github/ci-security.yml` đang chủ ý tắt NuGet/npm audit, SBOM và Trivy. Đây là cấu hình vận hành được ghi rõ trong repo, không được tính thêm thành bug. Build cục bộ có phát NU1902/NU1903 từ metadata NuGet; chưa xác minh advisory hiện hành và mức ảnh hưởng production trong đợt review này.

Giới hạn offline về clock thiết bị và thay đổi trạng thái vé sau khi tải bundle đã được ghi rõ trong source/UI/test; không trình bày lại các quyết định đó như một lỗ hổng mới.

## Theo dõi sau khắc phục

Đã sửa các phát hiện được người dùng chọn trong ghi chú tiếp theo:

| ID | Trạng thái | Thay đổi |
| --- | --- | --- |
| F01 | Đã sửa | Chỉ xóa bộ đếm lỗi và ghi nhận đăng nhập thành công sau khi hoàn tất MFA; sai MFA tiếp tục cộng vào lockout. |
| F02 | Đã sửa | Hai URL token tắt access/error log và gửi `Referrer-Policy: no-referrer`; phục vụ SPA ngay tại location để header/policy còn hiệu lực. |
| F03 | Đã sửa | Merge multipart chuyển sang file tạm trên đĩa, giữ bộ nhớ dùng cho merge ở mức buffer. |
| F04 | Đã sửa | Mutation tổ chức dùng `PrivilegedMfa`; quyền global vẫn được kiểm tra riêng, và UI ẩn thao tác khi policy toàn cục yêu cầu MFA nhưng phiên chưa mạnh. |
| F09 | Đã sửa | Cookie `ticketing_auth` mang security stamp và bị từ chối khi stamp hiện tại khác, gồm sau đổi hoặc đặt lại mật khẩu. |
| F10 | Đã sửa | Reconcile/schedule/confirm theo đơn dùng cùng `PrivilegedMfa` như payout theo sự kiện. |

Policy `PrivilegedMfa` giữ nguyên hai chế độ toàn cục: `Identity:Mfa:Enabled=false` hoặc `Identity:Mfa:RequireForPrivilegedActions=false` bỏ yêu cầu bằng chứng MFA, nhưng không bỏ xác thực hay permission riêng của endpoint. Đã kiểm tra cấu hình này cho mutation tổ chức; các mutation payout gắn cùng policy.

F05–F08 và F11 vẫn là các vấn đề riêng về đồng bộ scanner, snapshot tồn kho, checkout, retention và webhook. Chúng không phụ thuộc cấu hình MFA và không thuộc các mục người dùng chọn để sửa trong đợt này.

Kiểm tra sau sửa: nhóm test API được chọn đạt 46/46; `Ticketing.Media.Tests` đạt 141/141; test UI tổ chức đạt 6/6 và frontend typecheck đạt; auth-routing cùng `nginx -t` cho cả hai cấu hình Nginx đạt. Test project tiếp tục in cảnh báo NU1902/NU1903 từ package hiện có và một số analyzer warning không liên quan.
