# Payment/PayPal — production hardening (2026-09-17)

## Trạng thái và baseline

- **PayPal sandbox flow: CLOSED** theo bàn giao của người dùng và evidence checkout/capture/verified webhook Docker local trong [report trước](2026-09-15-PAYMENT-001-005-temporary-close.md). Không chạy lại sandbox thật trong phiên hardening này; report trước chưa có refund E2E evidence của chính phiên đó.
- **Production readiness: GATED**, không production-ready. Local code/tests không thay thế staging evidence.
- Baseline: `develop` @ `2c3ff1e5b3f4a9a28457b60220276069bb3cb016`, ahead origin/develop 67. Có sẵn dirty submodule `poC/MapEditor`; không chạm, không stash/reset/pull/chuyển branch để tránh ảnh hưởng công việc khác. Thay đổi hardening chưa commit.
- Đã đối chiếu kế hoạch toàn project, báo cáo rà soát tổng hợp, ba tài liệu module-payment, report PAYMENT 2026-09-12/15, Payment provider/domain/persistence/endpoints/worker, tests hiện có và consumer registrations.

## Implementation — local evidence

- Query contract mang amount/currency tường minh; PayPal query kiểm tra response ID, một purchase unit/capture, trạng thái **capture** và tiền **capture**, không suy diễn từ order COMPLETED hay requested amount.
- Không làm tròn amount sai precision; từ chối amount thiếu/không hợp lệ. Refund query trả reference và money để xác minh trước transition.
- Shared settlement service dùng transaction Payment/Booking/Inventory + outbox, row locks và recheck; endpoint và reconciliation dùng cùng invariant.
- Metadata retry/backoff/manual-review bền vững trên attempt/exception; migration mới nêu bên dưới.
- Worker query aged Pending (default 300s), expired Pending và Unknown qua IPaymentProvider, query refund theo durable reference. Pending/Unknown provider outcome không tự Expired; sau timeout local giữ Unknown/retry. Claim ghi counter + schedule trước HTTP, concurrency token trên counter/status chống stale updates. Mỗi settlement có scope/UoW riêng; HTTP ngoài transaction.
- Capture timeout lưu Unknown + lịch reconciliation; late verified success khi order hết hạn tạo refund exception, không bán lại inventory. Refund duy nhất theo attempt/type, provider request key dựa exception ID; missing reference sau crash/manual review không bị blind resend.
- **355 passed / 0 failed / 0 skipped**, tăng 75 so với baseline 280. 20 adapter tests dùng HTTP stub; endpoint/worker tests dùng provider/settlement doubles; 16 PostgreSQL tests gọi settlement thật và kiểm tra unique constraints. PostgreSQL fixture dùng migrations thật. Không đánh đồng doubles với live PayPal hay real-inventory/outbox end-to-end.
- Giới hạn evidence: PostgreSQL tests dùng fake inventory/recording outbox; chưa chứng minh real inventory rows + outbox rollback hoặc multi-replica race end-to-end. Refund race hiện chứng minh unique constraint và replay, chưa chứng minh hai HTTP requests đồng thời chỉ một provider invocation trên staging. Đây vẫn là acceptance gate, không claim đủ concurrency coverage.

## Downstream — production gates bắt buộc

Đã tìm toàn bộ `IOutboxMessageConsumer` registrations và `payment.confirmed`/`payment.refunded` trong `production/`:

| Event | Producer | Consumer thực tế | Gate |
|---|---|---|---|
| `payment.confirmed` | Payment settlement | `PaymentConfirmedConsumer` (`ticketing:payment-confirmed`) — triển khai 2026-09-27 | Đã đóng ở mức **local evidence** (PostgreSQL thật); staging chưa |
| `payment.refunded` | Payment settlement | **Không có** | TICKETING-003: revoke/void vé chưa check-in, vé đã check-in operator review; Admission kiểm tra trạng thái DB |
| `payment.late_success_refund_pending` | Payment settlement | **Không có** | Consumer thông báo vận hành hoặc quy trình admin queue có SLA/alert |

> **Cập nhật 2026-09-27:** dòng `payment.confirmed` ở trên đã lỗi thời — `AddTicketingModule` không còn là placeholder, nay đăng ký consumer thật, `TicketingDbContext` + migration `tickets`, và `TicketIssuer` phát hành idempotent (khoá order, UNIQUE `(OrderItemId, Ordinal)`, id deterministic). `payment.refunded` và `payment.late_success_refund_pending` **vẫn không có consumer** ⇒ vé chưa thể bị thu hồi khi hoàn tiền. Chi tiết và ranh giới evidence: [báo cáo 2026-09-27](2026-09-27-ticketing-001-tickets-paypal-approval.md).

## Migration và rollback

- Migration mới: `20260916120000_AddPaymentReconciliationMetadata` cho `PaymentDbContext`.
- Thêm LastReconciledAt, NextReconciliationAt, ReconciliationAttempts, ReconciliationNote, RequiresManualReview trên attempts/exceptions và index truy vấn worker. Không xóa dữ liệu tài chính trong Up.
- Down xóa metadata retry: **không chạy Down trên dữ liệu tài chính đang mở**. Ưu tiên rollback binary giữ schema additive, dừng tạo mới nếu cần nhưng tiếp tục xử lý callback/reconciliation bằng phiên bản tương thích.
- Trước staging: review SQL, backup/restore kiểm chứng, migration empty DB và upgrade DB, N-1 compatibility, canary rollback. Snapshot/model parity phải được kiểm tra, không chỉ dùng EnsureCreated test.
- `dotnet ef database update` + `migrations list` đã PASS trên PostgreSQL local (5 migrations, không pending); `has-pending-model-changes` PASS (snapshot khớp model). Lần đầu thất bại connection refused; sau `docker compose -f production/docker-compose.yml up -d postgres` chạy được. Test DB riêng `ticketing_payment_test` được tạo và migrate bởi fixture. Container PostgreSQL được giữ chạy, không xóa volume.
- Chưa có staging upgrade/rollback drill/SQL review độc lập; local migration success không đóng go-live.

## Lệnh và evidence phiên này

| Lệnh | Kết quả |
|---|---|
| `pwd; git status --short --branch; git rev-parse HEAD` | Workspace đúng; baseline như trên |
| `dotnet build production/backend/src/Ticketing.Api/Ticketing.Api.csproj --nologo -v q -m:1 -nodeReuse:false` | PASS cuối: 0 warning, 0 error |
| `dotnet test production/tests/Ticketing.Api.Tests.csproj --nologo -v q -m:1 -nodeReuse:false --filter FullyQualifiedName~PayPalAdapterTests` | PASS 20/20 sau sửa raw-string test; lần đầu Testhost bị Win32 access denied dưới sandbox, lần sau policy full-access chạy được |
| `dotnet test production/tests/Ticketing.Api.Tests.csproj --nologo -v q -m:1 -nodeReuse:false` | PASS cuối: **355 passed, 0 failed, 0 skipped**. Tiến trình trung gian đã ghi lại các lần fail đã sửa (refund binding, fixture tiền tệ, DI worker ctor, null money spec, Unknown guard); chỉ kết quả cuối cùng là nghiệm thu phiên này |
| `docker ps --format "{{.Names}} {{.Ports}}"` | Ban đầu daemon unavailable; sau đó khởi động PostgreSQL bằng compose thành công |
| `docker compose -f production/docker-compose.yml build backend frontend` | PASS cuối; backend `sha256:d801f8f786c78bcf3590028fd422c7528bac5c7531d2e725822665ec12f1aa66`, frontend `sha256:8ab312697764accdd65edc1302cbcf1a934e96d4b3394da6680c73e685f96d51`; build không phải deploy/staging smoke |
| `git status --short --branch`; `git diff --check` | PASS; develop ahead 67, thay đổi chưa commit; chỉ cảnh báo CRLF, dirty MapEditor có từ baseline |

EF commands đã chạy: `dotnet ef migrations list`, `dotnet ef database update`, `dotnet ef migrations has-pending-model-changes`, đều với `--project production/backend/src/Modules/Ticketing.Payment/Ticketing.Payment.csproj --startup-project production/backend/src/Ticketing.Api/Ticketing.Api.csproj --context PaymentDbContext --no-build`.

Worker config section: `Payment:Reconciliation` (`Payment__Reconciliation__*` khi environment trực tiếp): Enabled=true, IntervalSeconds=60, BatchSize=20 (1..100), PendingTimeoutSeconds=300, ProviderTimeoutSeconds=15, MaxAttempts=5, BackoffBaseSeconds=60, BackoffMaxSeconds=3600. Compose hiện chưa map các biến này: dùng environment override file khi tuning/deploy. Không đổi `.env` hoặc thêm secret.

## Runbook staging và cổng đóng production

1. Dùng secret manager/environment injection cho PayPal live/staging credentials; không commit `.env`. `.env.example` không chứa secret thật.
2. `PayPal:BaseUrl`, client ID/secret, webhook ID phải cùng môi trường. Webhook public: `https://<staging-host>/api/payments/webhooks/paypal`; cấu hình URL này tại PayPal developer dashboard. Return/cancel URL chỉ điều khiển UX, không phải chứng cứ Paid.
3. **Ngrok chỉ cho sandbox local**, URL cũ trong report không dùng staging/production. Staging/production dùng hostname ổn định, HTTPS, ingress allowlist/forwarded headers tin cậy.
4. Deploy migration job đã review, artifact/image digest đúng commit. `Migrations:ApplyOnStartup=false` ở production; compose local bật không phải blueprint production.
5. Chạy webhook valid/invalid/mismatch/duplicate/late qua ingress; lưu correlation IDs, capture/refund IDs đã che, state before/after và outbox IDs. Chạy worker thật khi cố tình trì hoãn webhook và khi provider 429/timeout; restart/two-replica/crash claim cần evidence.
6. Pending/Unknown/refund thiếu reference phải được đối soát/manual review, **không gửi refund lại mù quáng**. Đối chiếu ledger PayPal trước bất kỳ retry/reset manual-review; không sửa Paid/Refunded thủ công.
7. Chứng minh downstream payment.confirmed → tickets và payment.refunded → revoke/void, duplicate/out-of-order và check-in/refund race. Đây là gate Phase 9, hiện chưa có implementation.
8. Lưu migration apply/rollback + backup restore, Docker image build, staging webhook và reconciliation thật, downstream refund behavior vào report superseding này trước khi đóng production readiness.

## Follow-up review P1 — checkout creation failure

- Sửa `CreatePayPalAttempt`: khi provider tạo checkout lỗi (network/OAuth HTTP error, timeout, cancellation, invalid response), chuyển attempt Pending sang Expired và ghi `checkout_creation_failed_no_approval_url`. Không xóa audit/request reference, không phát payment.confirmed và không ghi đè Paid/Refunded.
- Cleanup dùng token riêng có timeout 5s, không dùng request token đã hủy. Cùng idempotency key trả 409 `checkout_creation_failed` kèm `retryWithNewIdempotencyKey=true`; key mới được tạo checkout khi order còn payable.
- Timeout không chứng minh PayPal chưa tạo order: có thể có remote order mồ côi, nhưng chưa trả approval URL. Giữ synthetic request key phục vụ audit; không query nó như provider order thật sau compensation.
- Thêm 3 HTTP regression cases (network, timeout, OperationCanceledException) chứng minh Expired, không Paid/outbox, cùng key không gọi provider lại, key mới tạo được Pending với provider reference thật. Tests này dùng doubles; không giả nhận là staging concurrency evidence.
- Validation sau follow-up: API build PASS (0 warnings/errors), full suite **358 passed / 0 failed / 0 skipped**, `git diff --check` PASS (line-ending warnings). Lỗi compile thiếu Booking domain using trong test đã sửa trước lần pass cuối. Analyzer warning cũ xUnit2029 không thuộc thay đổi này.
- Không có migration mới. Docker image digests ở bảng trên thuộc bản hardening trước follow-up này; chưa rebuild Docker cho compensation checkout.
- Residual gate: process crash hoặc DB unavailable khiến cleanup không commit được, và DB failure sau khi PayPal trả order nhưng trước khi lưu reference, cần recovery bền vững riêng. Compensation này xử lý provider exception trong request đang chạy, không claim crash-atomicity xuyên PayPal/DB. Không đổi production readiness: vẫn GATED.
