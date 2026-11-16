# Prompt giao agent sửa lỗi — 2026-10-21

Dùng cùng [kế hoạch ưu tiên](2026-10-21-remediation-plan.md) và [câu hỏi owner](2026-10-21-owner-questions.md). Mỗi mục dưới đây là một prompt độc lập; copy cả quy tắc chung vào phiên agent nhận việc. Đây là nội dung bàn giao, chưa dispatch agent và chưa sửa runtime.

## Ưu tiên payment tạm thời

Theo cập nhật ngày 21/10/2026, môi trường PayPal sandbox hiện đủ để tiếp tục kiểm thử; ưu tiên xử lý luồng PayPal sandbox và ghi bằng chứng cho từng case. VNPAY tạm ngưng các bước tích hợp/acceptance cần provider vì hiện chưa có môi trường sandbox. Không gọi VNPAY live. Đây là thứ tự thực hiện tạm thời, không tự đổi quyết định sản phẩm PD-002/PD-003 (VNPAY/VND), provider mặc định, currency production hoặc phạm vi go-live. Chỉ dùng currency được provider chấp nhận cho fixture PayPal; không gửi VND vào PayPal hay tự quy đổi. Không ghi test sandbox thành staging/production evidence.

## Quy tắc chung cho mọi prompt

```text
Bạn làm việc tại F:\Learn\ticketing-platform. Đọc AGENTS.md trước; dùng CodeGraph trước khi tìm/đọc code nếu .codegraph tồn tại. Không làm mất thay đổi của người khác. Ghi HEAD và git status trước/sau; không tự commit/push/deploy khi chưa được giao việc đó.

Chỉ sửa phạm vi task được giao và dependency trực tiếp cần thiết; không rewrite, không thêm framework hoặc abstraction suy đoán. Đọc caller, migration và tests trước khi chọn cách sửa. Không chỉnh migration lịch sử; schema thay đổi phải có migration mới và kiểm tra dữ liệu cũ. Không hạ auth/MFA/CSRF/constraint để làm test xanh.

Backend tests chạy scripts/test.ps1, một suite một process; không reflection runner. Tests/migration/seed dùng DB hoặc container riêng, không dùng DB của developer/production. Chỉ sandbox/synthetic data; không gửi email/notification thật hoặc capture/refund tiền thật. Nếu sửa UI thì đọc ui-ux-pro-max với --stack react; preview opt-in, giữ mặc định Playwright trace.

Mọi kết luận có file:dòng và bằng chứng lệnh/exit code/pass-fail-skip gắn commit. Phân biệt test chưa chạy, skipped, lỗi môi trường và regression thật. Bàn giao: root cause, diff, invariant giữ lại, test trước/sau, migration/rollback nếu có, giới hạn còn mở; tuyệt đối không ghi secret/token/QR/PII vào báo cáo.
```

## FIX-001 — P1: mua lại ghế sau order hết hạn

```text
Bối cảnh: audit tại 382ea5c43c7d0bf0aa4a9964627d2cc8810b7552 thấy unique toàn cục OrderItemSeatAllocation.InventoryUnitId trong khi allocation được ghi ngay lúc order PendingPayment và OrderExpiryWorker chỉ đổi status. Giả thuyết: ghế đã release vẫn không tạo order thứ hai được. Chưa có tái hiện runtime trong báo cáo. Đây là P1 đầu tiên.

File cần đọc:
- production/backend/src/Modules/Ticketing.Booking/Infrastructure/Persistence/BookingDbContext.cs
- production/backend/src/Modules/Ticketing.Booking/Infrastructure/Persistence/Migrations/20261001155110_AddOrderItemSeatAllocation.cs
- production/backend/src/Modules/Ticketing.Booking/Application/Commands/CreateOrderHandler.cs
- production/backend/src/Modules/Ticketing.Booking/Infrastructure/Workers/OrderExpiryWorker.cs
- production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationService.cs
- production/backend/src/Modules/Ticketing.Payment/Application/PaymentSettlementService.cs
- production/backend/src/Modules/Ticketing.Ticketing/Application/TicketIssuer.cs
- production/tests/Ticketing.InventoryBooking.Tests/BookingSeatAllocationTests.cs
- production/tests/PaymentSettlementPostgresTests.cs

Yêu cầu: tạo regression PostgreSQL thất bại trên baseline trước; không sửa theo giả thuyết nếu không tái hiện được. Theo dấu inventory ownership, hold release/reclaim, order snapshots và ticket issuance. Không mặc định xóa allocation trong worker: phải giữ lịch sử order/ghế và không phụ thuộc một sweeper chạy kịp mới checkout được.

Chọn fix tối thiểu phân biệt snapshot lịch sử với quyền giữ/bán hiện tại. Nếu bỏ/đổi unique InventoryUnitId, giải thích hàng rào DB/transaction thay thế đang bảo vệ chống double-sell; giữ unique (OrderItemId, TicketOrdinal), unique orders.HoldId và invariant tickets/inventory. Không tự cho refund mở lại inventory; đó là policy riêng Q5. Phân loại DbUpdateException chính xác nếu thay đổi có chạm nhánh đang quy mọi lỗi thành OrderAlreadyCreated.

Tiêu chí hoàn thành và test:
1. Actor A hold ghế S → tạo order PendingPayment → làm hết hạn bằng DB time/fixture → chạy expiry/reclaim thật → actor B hold lại S → order mới thành công. Không sleep 15 phút, không giả lập chỉ bằng EF InMemory.
2. Order/allocation cũ còn tra cứu được, snapshot giá/ghế không bị thay đổi; order mới có allocation đúng. GA và mixed checkout không regression.
3. Hai actor đồng thời tranh ghế vẫn chỉ một bên sở hữu hợp lệ; retry cùng idempotency key không tạo order/allocations thừa.
4. Race settlement-vs-expiry: đúng một outcome hợp lệ; late payment của A sau khi B sở hữu S không tạo ticket/bán S cho A, đi nhánh refund/reconciliation đúng policy. Dùng các scope/connection độc lập.
5. Nếu schema đổi: migration mới, clean DB + upgrade DB có order Paid/Expired/Refunded và tickets; không orphan, không sửa migration cũ. Review lock/index; rollback không cần xóa lịch sử.
6. Chạy scripts/test.ps1 -Project Ticketing.InventoryBooking.Tests và Ticketing.Api.Tests bằng các lần gọi riêng; báo rõ tất cả test DB đã thực thi, không skip. Nếu môi trường thiếu, bàn giao test và trạng thái blocked-by-environment, không đóng lỗi.
```

## FIX-002 — P1: guard production chấp nhận QR key từ file

```text
Bối cảnh: production/docker-compose.yml cấp Ticketing__Qr__Keys__0__PrivateKeyFile, QrKeyRing hỗ trợ file nhưng Program.ValidateRuntimeConfiguration bắt buộc PrivateKeyPem. P1 thứ hai: thống nhất guard với key loader, giữ fail-closed.

File: production/backend/src/Ticketing.Api/Program.cs; production/docker-compose.yml; production/backend/src/Modules/Ticketing.Ticketing/Application/Qr/QrKeyRing.cs; QrSigningOptions.cs trong cùng thư mục; production/tests/TicketQrSigningTests.cs; production/tests/PayPalApprovalUrlTests.cs; production/backend/src/Modules/Ticketing.Identity/IdentityModuleExtensions.cs; .github/workflows/ci.yml.

Yêu cầu: cho phép nguồn khóa file-only hoặc PEM-only hợp lệ theo contract loader. Không yêu cầu đưa private PEM vào environment để né lỗi. Xác định rõ precedence khi cả hai có mặt (loader hiện ưu tiên file), file rỗng/mất/không đọc được/PEM sai không được silently fallback sang nguồn khác. Không chỉ kiểm tra chuỗi đường dẫn không rỗng rồi tuyên bố config hợp lệ; production phải kiểm tra khóa thực tế và ring rules. Không log nội dung PEM.

Tiêu chí hoàn thành/test:
- File-only hợp lệ và PEM-only hợp lệ qua production validation + ký/verify QR thành công với khóa tổng hợp.
- Thiếu cả hai, file mất/rỗng/không có quyền (nếu nền tảng hỗ trợ fixture), PEM hỏng, nhiều Active, key ID trùng đều bị từ chối theo contract hiện có; retired/revoked behavior không regression.
- Test precedence cả hai nguồn; guard và loader cho cùng kết luận, không bypass các production secret/MFA/HTTPS guards khác.
- Chạy host --migrate và boot production trong container với PostgreSQL riêng và toàn bộ config bắt buộc (certificate OpenIddict, issuer/redirect/origin/proxy/secret tổng hợp). Không chỉ set ASPNETCORE_ENVIRONMENT=Development.
- Nếu Compose không có cách cấp auth certificate/secret cần thiết, ghi blocker Q1, bổ sung đường cấp config/volume tối thiểu trong phạm vi được giao; không tắt guard. Stock config parse thành công không phải boot evidence.
- Chạy Ticketing.Api.Tests và các suite QR/Admission liên quan qua scripts/test.ps1. Report fixture không chứa secret thật, kết quả/exit code và /health/ready, ký/verify thực tế.
```

## FIX-003 — P1: nâng runtime trước 10/11/2026

```text
Bối cảnh: ADR-009 đặt deadline trước 10/11/2026; target, Docker và CI còn .NET 9. Kế hoạch đề xuất .NET 10 LTS: compatibility 23/10, candidate 30/10, staging 03/11, production 06/11 (UTC+07). Các mốc cần Q8 xác nhận; agent tạo candidate và bằng chứng, không tự deploy production.

File: docs/adr/009-backend-stack.md; tất cả production/backend/**/*.csproj và production/tests/**/*.csproj; production/Ticketing.sln; production/backend/Ticketing.sln; production/backend/Dockerfile; production/backend/qr-key-init.Dockerfile; .github/workflows/ci.yml và pr.yml; scripts/test.ps1, migrate.ps1, rehearse-rollback.ps1; docs/docker-local-development.md; local dotnet tool manifests/global.json nếu tồn tại. Kiểm kê spikes/PoC riêng để không kéo thử nghiệm thành dependency production ngoài ý muốn.

Yêu cầu: đọc support policy, migration/breaking changes chính thức Microsoft và compatibility chính thức của EF/Npgsql/OpenIddict; ghi URL, ngày tra cứu, version đã chọn. Đích đề xuất .NET 10 LTS với patch được hỗ trợ tại ngày làm việc. Không đổi máy móc mọi package lên major mới: xác nhận từng dependency, không tự thay auth/payment architecture. Giữ SDK/runtime/test adapters phù hợp; tránh tạo migration rỗng do đổi EF.

Tiêu chí hoàn thành/test:
- Build tất cả project production + tám test suite, dotnet publish và runtime image dùng .NET 10 nhất quán; SDK được tái lập bằng manifest/config phù hợp nếu cần.
- Backend full suite trên PostgreSQL thật, không skip critical DB tests; CI Windows/Linux theo matrix hiện hành.
- Clean migration và upgrade snapshot đã bỏ PII; tiền minor-unit, timestamp, constraints, outbox/inbox và migration ordering giữ nguyên.
- Regression auth register/login/PKCE/refresh/logout/MFA, bearer issuer rejection; payment duplicate/expiry race; ticket issuance/QR/check-in; no new secret leakage.
- Build frontend và smoke tích hợp để phát hiện API/cookie break; không dựa riêng health/live.
- Chuẩn bị staging rollout/rollback binary trên schema tương thích, digest/version inventory và giới hạn còn mở. Không downgrade schema bằng Down để rollback runtime; kết quả production chỉ ghi khi Ops cung cấp bằng chứng.
- Cập nhật ADR bằng amendment có ngày/decision mới, không xóa lịch sử .NET 9; ghi scope PoC/spikes được nâng hoặc trì hoãn có lý do.
```

## FIX-004 — P2: đưa frontend tests vào CI

```text
Bối cảnh: npm test/Vitest tồn tại nhưng .github/workflows/ci.yml và pr.yml chưa gọi. File: hai workflows, production/frontend/package.json, vitest.config.ts, src/test/setup.ts và các test lỗi thực tế nếu có.

Yêu cầu: thêm npm test vào gate frontend sau npm ci; bảo đảm fail truyền tới merge/publish dependency. Giữ lint/typecheck/build và OpenAPI checks; không thêm browser framework cho task này. Nếu baseline test fail, ghi root cause riêng, không skip/quarantine hàng loạt để xanh.

Hoàn thành/test: chạy npm ci, npm test và các checks hiện có; chứng minh assertion cố ý sai trong workspace cách ly làm gate fail rồi khôi phục assertion; workflow không dùng continue-on-error cho test. Xuất số test/pass/fail/skip và commit. Nếu hai workflows lặp gate, dùng cấu trúc đơn giản có sẵn, không xây workflow framework mới.
```

## FIX-005 — P2: sửa k6 mixed checkout khớp contract

```text
Bối cảnh: k6 order payload thiếu acceptedFeePolicyVersion; payment endpoint mặc định là VNPAY route có thể tắt. Ưu tiên dùng PayPal sandbox cho kiểm thử payment attempt vì môi trường sandbox hiện có; VNPAY đang tạm ngưng do chưa có sandbox. File: production/load-tests/inventory-holds.k6.js; docs/runbooks/inventory-load-test.md; production/backend/src/Modules/Ticketing.Booking/Api/BookingContracts.cs, BookingPublicEndpoints.cs; Application/Commands/CreateOrderHandler.cs; production/frontend/src/shared/bookingApi.ts; Payment/Api/PaymentEndpoints.cs.

Yêu cầu: lấy quote cho hold, dùng đúng buyerTotal/currency/feePolicyVersion server trả về; chọn PayPal explicit cho bounded sandbox smoke với currency được hỗ trợ. Q2 không chặn kiểm thử sandbox, nhưng vẫn bắt buộc trước khi đổi policy/provider/currency production. VNPAY sandbox branch để BLOCKED/DEFERRED, không gọi endpoint live. Không bắn tải lặp vào provider sandbox: k6 load dùng stub/disposable provider; tách một số lượng hữu hạn PayPal sandbox E2E case để kiểm chứng tích hợp. Đọc CSRF/bearer contract để kịch bản HTTP thực sự được chấp nhận; không nới auth backend cho k6. Không capture hoặc refund tiền thật. Token, buyer, order và show đều synthetic/disposable.

Hoàn thành/test: mixed scenario đi qua hold → quote → order → PayPal sandbox payment-attempt; ghi nhận rõ case nào chỉ tạo approval order và case nào capture/webhook đã kiểm thử. Đổi phí/giá giữa quote và checkout có xử lý/report 409 có giới hạn, không che lỗi thành success. Cancel branch và tranh ghế/GA còn đúng. Báo riêng sold-out/rate-limit/validation/upstream errors; assertion/check fail làm run thất bại theo threshold thích hợp. Kiểm tra invariants SQL cuối run; ghi RPS/latency/dataset thực đo, không suy SLA khi Q4 chưa chốt. Báo VNPAY là deferred vì thiếu sandbox, không phải pass/skip. Runbook lệnh/env đúng script và không lộ token.
```

## FIX-006 — P2: sửa verify và rollback rehearsal

```text
Bối cảnh: verify.ps1 dùng project path cũ và Resolve-Path theo cwd; rehearsal chạy alias backend nhưng nginx.conf dùng admission-api-proxy. File: scripts/verify.ps1, scripts/rehearse-rollback.ps1, scripts/test.ps1, scripts/smoke.mjs, production/frontend/nginx.conf, production/backend/Dockerfile, production/docker-compose.yml.

Yêu cầu: root path dựa PSScriptRoot; gọi project thật; backend tests ủy quyền scripts/test.ps1. Mọi native command nonzero phải làm script fail rõ ràng. Rà hết assumptions rehearsal: environment/tier/required auth config, upstream alias, outbox demo/smoke contract và migration assertions hiện hành; không chỉ sửa tên alias. Không đổi default nginx/production auth để làm rehearsal chạy.

Hoàn thành/test: verify chạy từ root và cwd khác trên checkout cách ly; dependency/build/test thất bại không in kết luận PASS. Rehearsal dùng DB/network/port/volume riêng cho baseline → candidate → rollback → roll-forward, ứng dụng thực sự phục vụ được qua Nginx và smoke thực hiện, migration checks đúng schema hiện tại. Cleanup chỉ tài nguyên được script tạo, giữ option debug; không xóa volume môi trường khác. Baseline có thể không tương thích current harness: báo rõ và chọn baseline tương thích có căn cứ, không bỏ phase. Ghi exit codes và evidence từng phase.
```

## FIX-007 — P2: cấp ffmpeg cho runtime transcode

```text
Bối cảnh: MediaTranscodeService Process.Start gọi Media.Transcode.FfmpegPath (mặc định ffmpeg), Docker runtime chỉ thể hiện cài curl. Đây là nguy cơ từ cấu hình, cần kiểm tra image trước.

File: production/backend/Dockerfile; production/backend/src/Modules/Ticketing.Media/Infrastructure/Workers/MediaTranscodeService.cs, VideoTranscodeWorker.cs; Options/MediaModuleOptions.cs; production/tests/Modules/Ticketing.Media.Tests/Infrastructure/VideoTranscodeWorkerTests.cs; docs/module-media/03-trien-khai.md.

Yêu cầu: build/inspect image; nếu thiếu thì cấp binary/package phù hợp tối thiểu, không thêm service transcoding riêng. Giữ non-root, timeout, tmp cleanup, storage permissions; không tải binary không kiểm nguồn. Kiểm tra runtime/image CVE qua VERIFY-03 nếu thêm OS package.

Hoàn thành/test: ffmpeg -version chạy dưới user runtime; sample video synthetic tạo MP4 và thumbnail, trạng thái Ready/outbox đúng. Input hỏng, binary path sai và timeout không báo thành công, worker retry/DLQ đúng contract; replay không nhân bản side effect. Chạy suite Media qua scripts/test.ps1 và một smoke video thật trong image với Local/MinIO test. Ghi image digest và codec output; không tuyên bố từ unit mock Process.
```

## FIX-008 — P2: đồng bộ ba tài liệu bàn giao

```text
Bối cảnh: docs/00-tong-quan/kien-truc-tong-the.md trước đây nói Payment/Ticketing/Admission trống; production/frontend/README.md mô tả Keycloak là login mặc định; production/tests/README.md nói test scaffold. Đợt 21/10 đã cập nhật ba file và docs/README.md; hãy review diff trước, không viết lại mù.

Source: Ticketing.Api/Program.cs; Identity/Api/AuthController.cs, AccountController.cs, IdentityModuleExtensions.cs; Booking/Api/BookingPublicEndpoints.cs; Payment/Application/PaymentSettlementService.cs; Ticketing/Application/TicketIssuer.cs; Admission/Application/CheckInService.cs; frontend/src/main.tsx, App.tsx, shared/auth.tsx, shared/apiClient.v2.ts; frontend/package.json, vitest.config.ts; scripts/test.ps1; hai workflows.

Hoàn thành: kiến trúc/module/diagram khớp runtime wiring, frontend nêu OpenIddict+BFF và phân biệt Keycloak bearer migration, README tests nêu đủ project và DB requirements. Lệnh/path có thật; tất cả kết luận có link nguồn. Đánh dấu snapshot cũ/historical reports, không đổi số test pass lịch sử thành kết quả hiện tại. Không sửa ADR lịch sử hoặc claims production-ready để đồng bộ câu chữ.

Kiểm chứng tài liệu: kiểm tra link tương đối tới file tồn tại, đối chiếu scripts trong package.json, project names với scripts/test.ps1; mermaid syntax hợp lệ. Không cần thêm unit tests cho prose; nếu chưa chạy lệnh runtime phải ghi rõ. Lập danh sách docs module/report còn stale để xử lý riêng, không tự coi toàn bộ docs đã được cập nhật.
```

## FIX-009 — P2: thống nhất provider và currency

```text
Bối cảnh: PD-002/003 chốt VNPAY/VND; registration hiện mặc định PayPal và PayPal adapter từ chối VND. Theo thứ tự xử lý tạm thời ngày 21/10/2026, PayPal sandbox được ưu tiên vì có môi trường kiểm thử; VNPAY tạm ngưng cho đến khi có sandbox. Đây không phải quyết định thay thế PD-002/003.

File: docs/product/decision-backlog.md, docs/product/mvp-scope.md; production/backend/src/Modules/Ticketing.Payment/PaymentModuleExtensions.cs; Api/PaymentEndpoints.cs; Infrastructure/PayPalAdapter.cs, VnpayAdapter.cs; production/frontend/src/checkout/CheckoutPage.tsx, shared/bookingApi.ts; production/.env.example, docker-compose.yml; tests PayPalApprovalUrlTests.cs và currency tests.

Yêu cầu: xử lý PayPal sandbox trước bằng fixture/currency được PayPal hỗ trợ, kiểm chứng rõ supported/unsupported mapping và ghi sandbox evidence. Không để Q2 chặn công việc sandbox này. Tuyệt đối không gửi VND qua PayPal, không thêm FX fallback, không đổi default provider/currency production hoặc cập nhật PD-002/003 khi chưa có quyết định Q2. VNPAY provider acceptance/integration để deferred cho tới khi owner cung cấp sandbox; không bật VNPAY live. Có thể duy trì static/unit tests hiện có, nhưng không báo sandbox acceptance.

Hoàn thành/test: với PayPal sandbox, mapping currency được hỗ trợ phải explicit, event/quote/order/attempt giữ cùng currency/minor units, unsupported currency bị từ chối trước external checkout; VND không bị gửi PayPal hoặc chia 100 sai. Test accepted/rejected currency, feature flag, retry/idempotency, UI error và webhook amount mismatch. Chạy backend/FE impacted suites; ghi sandbox evidence, không gọi live money APIs. Giữ Q2 mở cho policy provider/currency lâu dài; VNPAY sandbox tests được ghi DEFERRED/NOT RUN do chưa có môi trường. Không xem quyết định tạm thời này là cho phép go-live PayPal.
```

## FIX-010 — P3: giảm code di sản/phức tạp có bằng chứng

```text
Bối cảnh: MapEditorPage/PaymentEndpoints/Program lớn; có src_template, legacy backend entrypoints và package root khác frontend. Độ dài hoặc tên legacy không chứng minh code chết.

File: production/frontend/src/map/MapEditorPage.tsx; production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs; production/backend/src/Ticketing.Api/Program.cs; production/frontend/tsconfig.json, src_template; production/backend/Program.cs; package.json/package-lock.json gốc và production/frontend manifests; Dockerfiles và project references.

Yêu cầu: sau P1, lập usage/import/build-context/caller evidence trước khi cắt; chọn một thay đổi nhỏ đo được. Không đổi API, domain ownership, DB schema, auth hoặc provider policy. Không xóa PoC/submodule/template/assets/license chỉ vì không nằm trong bundle; hỏi owner khi còn ý nghĩa thiết kế/lịch sử cần giữ. Không tạo lớp abstraction thay cho việc tách một khối khó đọc.

Hoàn thành/test: diff chứng minh đường compile/import/copy trước/sau; dead-code removal không đổi public behavior; refactor có regression hiện hữu đủ bảo vệ payment/map flow. Build/typecheck/lint/impacted tests pass, API/routes và transaction boundary không đổi; bundle so sánh nếu đụng frontend packaging. Báo số file/LOC thực giảm và phần giữ lại vì chưa xác minh. Không dùng LOC làm tiêu chí duy nhất.
```
