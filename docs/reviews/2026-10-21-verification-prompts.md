# Prompt xác minh vòng 2 — 2026-10-21

Baseline audit: `382ea5c43c7d0bf0aa4a9964627d2cc8810b7552`. Dùng [kế hoạch](2026-10-21-remediation-plan.md) và [prompt sửa](2026-10-21-fix-agent-prompts.md). Các prompt dưới đây chưa được thực thi trong đợt viết tài liệu. Mỗi prompt cần cả quy tắc chung.

Ưu tiên payment theo cập nhật 21/10/2026: xác minh PayPal bằng sandbox hiện có; VNPAY tạm hoãn các bước cần môi trường provider vì chưa có sandbox. Đây là thứ tự test tạm thời, không thay PD-002/PD-003 hay phê duyệt provider/currency production. Q2 không chặn PayPal sandbox verification.

## Quy tắc chung

```text
Bạn xác minh độc lập tại F:\Learn\ticketing-platform. Đọc AGENTS.md; CodeGraph trước khi tra code. Ghi commit, git status, tool versions và phạm vi kiểm tra. Được tạo build/test artefacts và test fixture trong workspace/DB cách ly khi prompt này được giao thực hiện; không sửa logic ứng dụng để làm kết quả xanh. Nếu cần sửa sản phẩm, trả finding có bằng chứng cho FIX tương ứng.

Không dùng dữ liệu/DB/keys/token production, không capture/refund hoặc gửi thông báo thật, không deploy/push. Không đổi trạng thái owner approval. Không làm mất thay đổi của người khác; dùng checkout/worktree riêng cho so sánh baseline và candidate. Mọi cleanup chỉ xóa tài nguyên được phiên test tạo và xác minh đường dẫn trước khi xóa.

Backend test luôn qua scripts/test.ps1, một suite một process. Không reflection runner. Không ghi secrets/QR/PII/raw provider payload vào repo, terminal hoặc báo cáo. Tách log nhạy cảm vào thư mục riêng ngoài repo với quyền truy cập hạn chế; báo cáo bàn giao phải redacted.

Đầu ra: bảng check → commit/environment → lệnh/cwd → exit code → pass/fail/skip → evidence location → finding file:dòng. Không tính skip là pass; không ghi đã kiểm tra CVE/secret khi công cụ/feed/ref thiếu. Lỗi baseline, lỗi candidate và lỗi môi trường phải phân biệt.
```

## VERIFY-01 — Build và test thật

```text
Mục tiêu: xác minh baseline/candidate thực sự restore/build/test được, thay cho audit tĩnh. File: production/Ticketing.sln; production/backend/Ticketing.sln; tất cả production/tests/**/*.csproj; scripts/test.ps1; frontend/package.json/vitest.config.ts; .github/workflows/ci.yml; Dockerfiles/Compose; scripts/smoke.mjs.

1. Kiểm tra SDK/Node/Docker và disk/network; đọc workflow full-postgres để tạo PostgreSQL 16 container và các DB test riêng. Không trỏ env về DB development đang dùng. Cấu hình TEST_POSTGRES, ConnectionStrings__Postgres, TICKETING_TEST_DB, TICKETING_INV_TEST_DB, TICKETING_MAP_TEST_DB, TICKETING_BOOKING_API_TEST_DB, TICKETING_CONFIRM_TEST_DB theo fixture/workflow thật; REQUIRE_TEST_POSTGRES=true. Tạo DB bằng quyền test phù hợp, dùng tên hoặc isolated server để tránh suite truncate nhầm.
2. Từ repo root chạy dotnet restore production/Ticketing.sln; dotnet build production/Ticketing.sln -c Release --no-restore; build thêm production/backend/Ticketing.sln và project/tools production chưa được solution root bao phủ. Không suy solution root chứa đủ mọi test project.
3. Chạy .\scripts\test.ps1 để bao phủ tám suite phát hiện được; đối chiếu danh sách .csproj. Ghi tổng pass/fail/skip từng suite và logs. Test DB critical không được skip; nếu fixture vẫn skip dù REQUIRE flag thì report gate gap.
4. Tại production/frontend chạy npm ci, npm run typecheck, npm run lint, npm test, npm run build, npm run check-format. Chạy check:api trong checkout riêng vì script generate ghi file; lưu diff generated client, không tự nhận diff làm cập nhật hợp lệ. Check-format là hiện trạng nếu fail, không auto-format cả repo.
5. Docker Compose config --quiet, build image, dotnet publish; smoke local bằng dữ liệu tổng hợp. Đọc scripts/smoke.mjs để đặt đúng SMOKE_BASE_URL/SMOKE_API_URL/SMOKE_EXPECTED_GIT_SHA và demo flags chỉ ở development; không chạy demo endpoint ở production. Health smoke không thay purchase E2E.
6. Rehearsal clean migration + upgrade có dữ liệu cũ; nếu harness hiện lỗi theo FIX-006, ghi fail cụ thể thay vì bỏ kiểm tra. Gate runtime target .NET 10 chạy lại sau FIX-003 trên commit tích hợp.

Hoàn thành: có bằng chứng thực thi của mọi bước; thiếu môi trường ghi BLOCKED/NOT RUN, không PASS. Báo riêng coverage nếu thực sự thu được từ công cụ đã cấu hình; không bịa phần trăm. Không nâng production-ready chỉ từ suite local.
```

## VERIFY-02 — Tái hiện hai lỗi P1 và chứng minh fix

```text
Mục tiêu: tách audit hypothesis khỏi bug đã tái hiện. Tạo regression trong checkout test riêng nếu cần, không sửa production logic. Đối chiếu baseline 382ea5c43c7d0bf0aa4a9964627d2cc8810b7552 với candidate FIX-001/FIX-002; giữ cùng fixture/data khi so sánh.

A. PostgreSQL regression ghế:
- Đọc BookingSeatAllocationTests, BookingPublicApiFixture, CreateOrderHandler, OrderExpiryWorker, InventoryReservationService, PaymentSettlementPostgresTests và migration allocation.
- Dùng API/handler thật: A hold S → quote → tạo PendingPayment order → expiry theo DB time và release qua đường thật → B giữ cùng InventoryUnitId S → tạo order mới. Dùng hai actor và các scope/connection độc lập; không chỉ insert duplicate allocation để thay thế end-to-end reproduction.
- Baseline phải thể hiện lỗi unique index/cụ thể ở bước order B; query status order, inventory, allocations và index để chứng minh nguyên nhân. Nếu khác giả thuyết, dừng khẳng định cũ và báo điều kiện/dữ liệu thực tế.
- Candidate phải giữ allocation/snapshot cũ và order B hợp lệ; race hai người mua, replay idempotency, mixed GA/seat và late payment A sau khi B sở hữu S không làm double-sell/ticket sai.
- Test DB clean và nâng cấp DB chứa order/ticket lịch sử; không mất/orphan dữ liệu. SQL invariants sau run; không chạy Down trên lịch sử thật.

B. Production QR file-only:
- Đọc Program.ValidateRuntimeConfiguration, QrKeyRing, Compose, IdentityModuleExtensions và TicketQrSigningTests.
- Dùng khóa/certificate tổng hợp, file mount readable bởi non-root; cấu hình production khác đầy đủ để lỗi đầu tiên đúng là PrivateKeyPem thiếu, không phải GIT_SHA/auth issuer/MFA/cert/PayPal secret.
- Baseline test guard phải fail file-only; candidate qua guard, ký/verify QR và production-like host --migrate/boot với PostgreSQL test thực sự chạy. DB dùng cho boot/migration; lỗi QR guard không phải lỗi constraint PostgreSQL.
- Missing/unreadable/malformed key, empty file, nhiều Active, PEM-only và precedence cả hai nguồn có test. Không tắt production checks hoặc dùng Development để thay bằng chứng.

Hoàn thành: test mới đỏ baseline, xanh candidate; logs đã redacted, versions, exit code, DB migration state, assertions và file:dòng. Chạy test qua scripts/test.ps1 từng suite riêng. Việc thêm test không đồng nghĩa đã sửa P1; nếu candidate chưa có thì chỉ ghi REPRODUCED/NOT REPRODUCED/BLOCKED.
```

## VERIFY-03 — CVE và dependency inventory

```text
Mục tiêu: kiểm chứng dependency rủi ro bằng version đã resolve và advisory hiện hành, không đoán từ manifest range. Phạm vi: .NET trực tiếp/transitive, frontend và package root lockfiles, spikes/PoC tách riêng; OS packages/base images/ffmpeg trong runtime, Android Gradle/plugin/wrapper và Keycloak extension theo mức truy cập có thể kiểm chứng.

File: production/backend/**/*.csproj; production/tests/**/*.csproj; package.json/package-lock.json gốc; production/frontend/package-lock.json; Dockerfiles; production/docker-compose.yml; production/android-scanner build files; infra/docker; poC/MapEditor và spikes manifests; .github/workflows/ci.yml security jobs.

1. Chụp inventory resolved versions/SBOM, image digests và phạm vi runtime/dev/test. Đọc NuGetAudit=false trong csproj: build restore không có cảnh báo không phải bằng chứng sạch CVE.
2. Dùng CLI hiện có hoặc cài công cụ trong môi trường audit riêng; kiểm tra cú pháp/version chính thức trước khi chạy. Với SDK phù hợp có thể dùng dotnet list <project> package --vulnerable --include-transitive; frontend/root dùng npm audit --json và phân tách runtime/dev. Không chạy npm audit fix, auto-bump hoặc rewrite lockfile trong vòng xác minh.
3. Dùng Trivy/Syft hoặc công cụ CI tương đương cho filesystem và image đã build; cập nhật advisory DB, ghi thời điểm/feed version. Báo trường hợp feed/network không truy cập được, package không resolve được hoặc scanner không hỗ trợ ecosystem. Không coi không có output là không có CVE.
4. Mỗi finding có advisory CVE/GHSA/NuGet ID, affected/resolved version, dependency path, severity nguồn, runtime exposure/khả năng tiếp cận (chưa rõ ghi chưa xác minh), fixed version và link advisory chính thức của maintainer/vendor. Chỉ dùng primary sources để xác nhận technical claims.
5. Ghi lifecycle .NET 9 và compatibility .NET 10 từ Microsoft riêng với CVE; không gộp end-of-support thành vulnerability cụ thể. Đánh giá fix ưu tiên không phá OpenIddict/EF/Npgsql/SignalR, chuyển patch sang task riêng nếu được giao.

Hoàn thành: bảng finding và scanned-clean coverage có scope/time/tool/feed/commit; false positive có bằng chứng; không suppress High/Critical không có owner/risk acceptance. Không scan remote private service hoặc gửi source/history ra bên ngoài; package inventory queries và advisory retrieval không phải upload repository.
```

## VERIFY-04 — Quét secret trong lịch sử Git

```text
Mục tiêu: phát hiện secret trong working tree và lịch sử, không chỉ grep HEAD. Đây là kiểm tra; không rewrite history, xóa tag/branch, revoke credential, force-push hay gửi thông báo ra ngoài.

1. Ghi HEAD, trạng thái shallow clone, local branches/tags/remotes/ref coverage. Quét mọi commit reachable từ refs hiện có. Nếu clone shallow hoặc thiếu remote refs, báo giới hạn rõ; chỉ bổ sung fetch refs khi quyền truy cập/phạm vi repository cho phép, không dùng token từ file để tự truy cập dịch vụ khác. Không tự hứa đã bao phủ commits không có trong clone, forks/deleted remote history hoặc Git LFS objects chưa tải.
2. Nhận diện poC/MapEditor là repo con/Git link: quét lịch sử Git của nó riêng, không suy scanner repo cha đã quét nội dung repo con. Quét current tracked/untracked files trong phạm vi dự án riêng với history; không đọc/quét ngoài workspace hoặc kho credential cá nhân của người dùng.
3. Dùng scanner local có history mode (ví dụ Gitleaks), xác minh syntax/redaction trên docs chính thức của version đã dùng. Bật redaction; test cấu hình với canary secret tổng hợp trong repo tạm ngoài dự án để chứng minh history mode bắt được secret đã bị xóa ở HEAD. Không commit canary vào repo dự án, không tắt rule toàn cục vì sample dev secrets.
4. Report thô nếu cần đặt ngoài repo trong thư mục quyền hạn chế, terminal và report chia sẻ luôn redacted. Mỗi finding chỉ ghi loại credential, commit SHA, path:dòng tại commit đó, rule ID, fingerprint an toàn và trạng thái triage; tuyệt đối không ghi giá trị secret hoặc hash không cần thiết của secret entropy thấp. Không kiểm credential còn hoạt động bằng gọi provider thật.
5. Tách sample/local default, template placeholder, false positive và khả năng secret thật; thiếu bằng chứng thì ghi nghi vấn. So với .gitignore/.dockerignore và secret mount patterns để tìm đường lọt vào image/build context. Không thêm allowlist nếu chưa có căn cứ.
6. Nếu nghi secret thật: đề xuất owner rotate/revoke, kiểm access logs, cập nhật secret store/deployment, cân nhắc history rewrite có phối hợp sau. Không tự thực hiện các hành động này trong nhiệm vụ xác minh và không công bố raw finding lên issue/PR public.

Hoàn thành: commands/version/ref/time/commit scope, số finding theo loại, redacted evidence, canary detection kết quả và phạm vi chưa kiểm tra. Zero finding chỉ có nghĩa không phát hiện trong phạm vi/rules đã chạy, không bảo đảm không từng lộ secret. Bản nháp escalation gắn Q1/Q7; chưa gửi ai.
```

## VERIFY-05 — PayPal sandbox payment E2E

```text
Mục tiêu: tạo bằng chứng sandbox cho luồng payment PayPal theo ưu tiên ngày 21/10/2026. Chỉ dùng PayPal sandbox credentials/accounts, synthetic buyer/order và dữ liệu disposable. Không gọi live API, không dùng tiền thật, không đưa credentials/raw provider payload vào repo, terminal hoặc report. VNPAY hiện không có sandbox: không gọi VNPAY live; đánh dấu provider sandbox acceptance DEFERRED/NOT RUN cho tới khi sandbox được cấp.

1. Đọc PayPalAdapter, PaymentEndpoints, PaymentSettlementService, reconciliation worker, webhook config, tests hiện có, payment runbook và FIX-005/FIX-009. Xác nhận PayPal BaseUrl là sandbox, currency của order được PayPal chấp nhận và credentials/webhook ID cùng sandbox environment. Nếu điều kiện thực tế thiếu hoặc không thể xác minh, dừng sandbox calls và ghi BLOCKED/NOT RUN, không đổi sang live.
2. Chạy unit/integration suites liên quan qua scripts/test.ps1 theo quy tắc chung. Tách kết quả local doubles/PostgreSQL khỏi provider sandbox evidence. Đảm bảo sandbox flag/route không làm đổi production default hoặc bypass validation/auth.
3. Với số lượng hữu hạn giao dịch disposable, thực hiện bounded E2E: create approval order; approve qua sandbox buyer; capture; nhận verified webhook; verify order/payment/inventory/ticket/outbox invariant. Kiểm tra duplicate event, invalid signature và amount/reference mismatch không gây state change sai. Thực hiện cancel và một failure/timeout case nếu sandbox hỗ trợ. Refund chỉ được thực hiện trên capture sandbox tạo bởi chính run này, rồi xác minh provider status, local state và idempotent retry; không gửi refund live.
4. Chạy một late-success/expiry case trên fixture riêng nếu sandbox/webhook tooling cho phép; chứng minh không phát vé/bán lại ghế sai và exception/reconciliation được ghi. Không tạo load bằng cách lặp provider calls: stress/load run dùng stub/disposable provider; sandbox chỉ dành cho số E2E case đã giới hạn.
5. Ghi commit, thời gian, environment label, test order IDs/correlation IDs đã mask, lệnh/cwd, exit code, pass/fail/skip, state before/after và evidence location có quyền truy cập phù hợp. Không ghi secret, access token, buyer PII, raw webhook hay raw provider response. Sandbox pass không phải staging/production readiness.

Hoàn thành: PayPal cases có evidence sandbox; unit/integration evidence được phân biệt; VNPAY được ghi DEFERRED/NOT RUN do thiếu sandbox chứ không tính pass/skip; PD-002/003 và Q2 không bị tự sửa.
```

## Mẫu báo cáo vòng 2

```text
VERIFY-ID / ngày giờ UTC+07:
Baseline và candidate SHA / git status:
Phạm vi file, repo con, refs, DB/image/tool/feed versions:
Lệnh + cwd + exit code:
Pass / fail / skipped / not run:
Finding với file:dòng (history finding kèm commit):
Evidence đã redacted:
Giới hạn và blocker:
FIX-ID cần mở lại / owner decision còn thiếu:
```
